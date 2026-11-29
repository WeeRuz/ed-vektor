using System.Collections.ObjectModel;
using System.Text.Json;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>An event type and how often it occurs, for the event filter.</summary>
public sealed record EventTypeCount(string? Name, int Count)
{
    public string Label => Name is null ? $"All events ({Count:#,0})" : $"{Name} ({Count:#,0})";
}

/// <summary>The Logbook's tabs.</summary>
public enum LogbookTab { Activity, AllEvents, CompanionFiles }

/// <summary>
/// The Logbook: the activity list (described events), every journal event with its full JSON, and the
/// companion files (Status.json, Market.json …) as the game last wrote them.
/// </summary>
public sealed class LogbookViewModel : ObservableObject
{
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    private const string StateFile = "logbook.json";

    /// <summary>What the page remembers between runs.</summary>
    private sealed record Saved(LogbookTab Tab, string? Filter, string? EventType, string? File, bool Json);

    private readonly JournalService _journal;
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);
    private readonly string? _savedEventType;
    private LogbookTab _tab;
    /// <summary>The event tab the rows are built for (stays put while the companion tab is open).</summary>
    private LogbookTab _eventsTab;
    private bool _rebuildingTypes;
    private CompanionFileState? _selectedFile;
    private bool _showJson;
    private string _filter = "";
    private EventTypeCount? _eventType;
    private JournalEntry? _selected;
    private string? _selectedJson;
    private bool _loaded;

    public LogbookViewModel(JournalService journal, CompanionFileService companions, Action openSettings)
    {
        _journal = journal;
        Companions = companions;
        var saved = SavedState.Load<Saved>(StateFile);
        _tab = saved?.Tab ?? LogbookTab.Activity;
        _eventsTab = _tab == LogbookTab.AllEvents ? LogbookTab.AllEvents : LogbookTab.Activity;
        _filter = saved?.Filter ?? "";
        _savedEventType = saved?.EventType;
        _showJson = saved?.Json ?? false;
        _selectedFile = companions.Files.FirstOrDefault(f => f.Name == saved?.File) ?? companions.Files[0];
        ShowCompanionCommand = new RelayCommand(() => Tab = LogbookTab.CompanionFiles);
        ShowReadableCommand = new RelayCommand(() => ShowJson = false);
        ShowJsonCommand = new RelayCommand(() => ShowJson = true);
        OpenSettingsCommand = new RelayCommand(openSettings);
        ShowActivityCommand = new RelayCommand(() => Tab = LogbookTab.Activity);
        ShowAllCommand = new RelayCommand(() => Tab = LogbookTab.AllEvents);
        ClearSelectionCommand = new RelayCommand(() => Selected = null);

        if (journal.State != JournalState.Loading) OnHistory(journal.Entries);
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        journal.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(JournalService.State))
            {
                if (journal.State == JournalState.Loading) Reset();
                RaiseSummary();
            }
        };
    }

    public JournalService Journal => _journal;

    private IReadOnlyList<JournalEntry> AllEntries => _journal.Entries;
    public RelayCommand OpenSettingsCommand { get; }
    public RelayCommand ShowActivityCommand { get; }
    public RelayCommand ShowAllCommand { get; }
    public RelayCommand ShowCompanionCommand { get; }
    public RelayCommand ShowReadableCommand { get; }
    public RelayCommand ShowJsonCommand { get; }
    public RelayCommand ClearSelectionCommand { get; }

    /// <summary>Rows shown in the list, newest first.</summary>
    public ObservableCollection<JournalEntry> Rows { get; private set; } = [];

    public ObservableCollection<EventTypeCount> EventTypes { get; } = [];

    public LogbookTab Tab
    {
        get => _tab;
        set
        {
            if (!Set(ref _tab, value)) return;
            OnPropertyChanged(nameof(ShowActivity));
            OnPropertyChanged(nameof(ShowAll));
            OnPropertyChanged(nameof(ShowEvents));
            OnPropertyChanged(nameof(ShowCompanion));
            // The event list only changes between Activity and Every event; the companion tab leaves it as it is.
            if (value != LogbookTab.CompanionFiles && value != _eventsTab)
            {
                _eventsTab = value;
                Rebuild();
            }
            Save();
        }
    }

    /// <summary>Every event (not only the activity list).</summary>
    public bool ShowAll => _tab == LogbookTab.AllEvents;
    public bool ShowActivity => _tab == LogbookTab.Activity;
    /// <summary>One of the two journal event tabs.</summary>
    public bool ShowEvents => _tab != LogbookTab.CompanionFiles;
    public bool ShowCompanion => _tab == LogbookTab.CompanionFiles;

    public string Filter
    {
        get => _filter;
        set
        {
            if (!Set(ref _filter, value ?? "")) return;
            Rebuild();
            Save();
        }
    }

    /// <summary>Event type filter for "Every event"; the first item (Name null) means all.</summary>
    public EventTypeCount? EventType
    {
        get => _eventType;
        set
        {
            // The list is refilled on every live batch; the combo box briefly clearing it is not a choice.
            if (_rebuildingTypes || !Set(ref _eventType, value)) return;
            Rebuild();
            Save();
        }
    }

    // ---- Companion files ----

    public CompanionFileService Companions { get; }
    public IReadOnlyList<CompanionFileState> CompanionFiles => Companions.Files;

    public CompanionFileState? SelectedFile
    {
        get => _selectedFile;
        set
        {
            if (value is null || !Set(ref _selectedFile, value)) return;
            Save();
        }
    }

    /// <summary>Raw JSON instead of the readable view.</summary>
    public bool ShowJson
    {
        get => _showJson;
        set
        {
            if (!Set(ref _showJson, value)) return;
            OnPropertyChanged(nameof(ShowReadable));
            Save();
        }
    }

    public bool ShowReadable => !ShowJson;

    private void Save() =>
        SavedState.Save(StateFile, new Saved(_tab, _filter, _eventType?.Name, _selectedFile?.Name, _showJson));

    public JournalEntry? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            SelectedJson = value is null ? null : FormatJson(value);
            OnPropertyChanged(nameof(HasSelection));
        }
    }

    public bool HasSelection => Selected is not null;

    public string? SelectedJson { get => _selectedJson; private set => Set(ref _selectedJson, value); }

    // ---- Summary and states ----

    public bool IsLoading => _journal.State == JournalState.Loading;
    public bool IsNotFound => _journal.State == JournalState.NotFound;
    public bool HasData => _loaded && !IsNotFound;
    public int EventCount => AllEntries.Count;
    public string RowCountText => $"{Rows.Count:#,0} {(Rows.Count == 1 ? "event" : "events")}";

    public string SummaryText => AllEntries.Count == 0
        ? $"{_journal.FileCount:#,0} journal files, no events"
        : $"{AllEntries.Count:#,0} events in {_journal.FileCount:#,0} journal files, "
          + $"{AllEntries[0].Timestamp.LocalDateTime:d MMM yyyy} to {AllEntries[^1].Timestamp.LocalDateTime:d MMM yyyy}";

    // ---- Journal events ----

    private void Reset()
    {
        _loaded = false;
        _counts.Clear();
        Selected = null;
        Rebuild();
    }

    /// <summary>The history has been read (the service already holds the entries).</summary>
    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        _counts.Clear();
        foreach (var e in entries) Count(e);
        _loaded = true;
        RebuildEventTypes();
        Rebuild();
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        foreach (var e in entries)
        {
            Count(e);
            if (Matches(e)) Rows.Insert(0, e);
        }
        RebuildEventTypes();
        RaiseSummary();
    }

    private void Count(JournalEntry e) => _counts[e.Event] = _counts.GetValueOrDefault(e.Event) + 1;

    private void RebuildEventTypes()
    {
        var keep = EventTypes.Count == 0 ? _savedEventType : _eventType?.Name;
        _rebuildingTypes = true;
        try
        {
            EventTypes.Clear();
            EventTypes.Add(new EventTypeCount(null, AllEntries.Count));
            foreach (var (name, count) in _counts.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
                EventTypes.Add(new EventTypeCount(name, count));
        }
        finally
        {
            _rebuildingTypes = false;
        }
        _eventType = EventTypes.FirstOrDefault(t => t.Name == keep) ?? EventTypes[0];
        OnPropertyChanged(nameof(EventType));
    }

    private bool Matches(JournalEntry e)
    {
        var all = _eventsTab == LogbookTab.AllEvents;
        if (!all && e.Activity is null) return false;
        if (all && _eventType?.Name is { } type && e.Event != type) return false;
        var f = Filter.Trim();
        if (f.Length == 0) return true;
        return e.Event.Contains(f, StringComparison.OrdinalIgnoreCase)
               || (e.Activity?.Contains(f, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private void Rebuild()
    {
        var rows = new List<JournalEntry>();
        for (var i = AllEntries.Count - 1; i >= 0; i--)
        {
            if (Matches(AllEntries[i])) rows.Add(AllEntries[i]);
        }
        Rows = new ObservableCollection<JournalEntry>(rows);
        Rows.CollectionChanged += (_, _) => OnPropertyChanged(nameof(RowCountText));
        OnPropertyChanged(nameof(Rows));
        if (Selected is not null && !Matches(Selected)) Selected = null;
        RaiseSummary();
    }

    private void RaiseSummary()
    {
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsNotFound));
        OnPropertyChanged(nameof(HasData));
        OnPropertyChanged(nameof(EventCount));
        OnPropertyChanged(nameof(RowCountText));
        OnPropertyChanged(nameof(SummaryText));
    }

    private static string FormatJson(JournalEntry e)
    {
        var line = JournalFiles.ReadLine(e);
        if (line is null) return "(Could not read the journal file.)";
        try
        {
            using var doc = JsonDocument.Parse(line);
            return JsonSerializer.Serialize(doc.RootElement, Pretty);
        }
        catch (JsonException)
        {
            return line;
        }
    }
}
