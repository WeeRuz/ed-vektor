using System.Collections.ObjectModel;
using System.Text.Json;
using EdHelper.App.Services;
using EdHelper.Journal;

namespace EdHelper.App.ViewModels;

/// <summary>An event type and how often it occurs, for the event filter.</summary>
public sealed record EventTypeCount(string? Name, int Count)
{
    public string Label => Name is null ? $"All events ({Count:#,0})" : $"{Name} ({Count:#,0})";
}

/// <summary>
/// The Logbook: the activity list (described events) and every journal event with its full JSON.
/// </summary>
public sealed class LogbookViewModel : ObservableObject
{
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    private readonly JournalService _journal;
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);
    private bool _showAll;
    private string _filter = "";
    private EventTypeCount? _eventType;
    private JournalEntry? _selected;
    private string? _selectedJson;
    private bool _loaded;

    public LogbookViewModel(JournalService journal, Action openSettings)
    {
        _journal = journal;
        OpenSettingsCommand = new RelayCommand(openSettings);
        ShowActivityCommand = new RelayCommand(() => ShowAll = false);
        ShowAllCommand = new RelayCommand(() => ShowAll = true);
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
    public RelayCommand ClearSelectionCommand { get; }

    /// <summary>Rows shown in the list, newest first.</summary>
    public ObservableCollection<JournalEntry> Rows { get; private set; } = [];

    public ObservableCollection<EventTypeCount> EventTypes { get; } = [];

    /// <summary>False: activity list. True: every event.</summary>
    public bool ShowAll
    {
        get => _showAll;
        set
        {
            if (!Set(ref _showAll, value)) return;
            OnPropertyChanged(nameof(ShowActivity));
            Rebuild();
        }
    }

    public bool ShowActivity => !ShowAll;

    public string Filter
    {
        get => _filter;
        set { if (Set(ref _filter, value ?? "")) Rebuild(); }
    }

    /// <summary>Event type filter for "Every event"; the first item (Name null) means all.</summary>
    public EventTypeCount? EventType
    {
        get => _eventType;
        set { if (Set(ref _eventType, value)) Rebuild(); }
    }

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
        var keep = _eventType?.Name;
        EventTypes.Clear();
        EventTypes.Add(new EventTypeCount(null, AllEntries.Count));
        foreach (var (name, count) in _counts.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            EventTypes.Add(new EventTypeCount(name, count));
        _eventType = EventTypes.FirstOrDefault(t => t.Name == keep) ?? EventTypes[0];
        OnPropertyChanged(nameof(EventType));
    }

    private bool Matches(JournalEntry e)
    {
        if (!ShowAll && e.Activity is null) return false;
        if (ShowAll && _eventType?.Name is { } type && e.Event != type) return false;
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
