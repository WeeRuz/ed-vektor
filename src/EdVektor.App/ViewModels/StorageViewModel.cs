using System.Collections.ObjectModel;
using Avalonia.Threading;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>
/// System › Storage: what ED Vektor keeps on disk, how big each part is, and a Remove button for the parts the app can
/// fetch or build again (the downloaded voices, caches). Your settings, saved pages, the unsent EDDN queue and the price
/// book are shown but not removable here. The game's journals are only measured: a third-party app never deletes them.
/// Sizes are counted in the background.
/// </summary>
public sealed class StorageViewModel : ObservableObject
{
    private readonly Connections _c;
    private readonly JournalService _journal;
    private readonly EdVektor.Voice.VoiceService _voice;
    private readonly DispatcherTimer _timer;
    private string _totalText = "Counting…";
    private bool _counting;

    public StorageViewModel(Connections connections, JournalService journal, EdVektor.Voice.VoiceService voice,
        Action? openMarketData = null, Action? openVoice = null)
    {
        _c = connections;
        _journal = journal;
        _voice = voice;
        var data = SavedState.Folder;

        Removable =
        [
            new StorageRowViewModel(this, "Voices (Piper and Kokoro)",
                "The downloaded voices from Settings › Voice. Removed, the Windows voice speaks until you download one again there.",
                () => SizeOf(voice.Installer.Root),
                async () => await voice.RemoveAllAsync(),
                openVoice is null ? null : ("Voice settings", openVoice)),
            new StorageRowViewModel(this, "System lookups",
                "EDSM and Spansh answers for the systems on your route, kept a day so they are not asked twice. Removed, they are asked again as you fly.",
                () => SizeOf(Path.Combine(data, "system-lookups.json")),
                () => { connections.Lookup.ClearCache(); return Task.CompletedTask; }),
            new StorageRowViewModel(this, "Galactic Exploration Catalog",
                "EDAstro's points of interest for the galaxy map. Removed, they are fetched from EDAstro again the next time the map starts.",
                () => SizeOf(Path.Combine(data, "gec-pois.json")),
                () => Delete(Path.Combine(data, "gec-pois.json"))),
            new StorageRowViewModel(this, "Galaxy map picture",
                "The painted galaxy behind the map. Removed, it is painted again (a few seconds) the next time the app starts.",
                () => SizeOf(Path.Combine(data, "cache")),
                () => DeleteFolder(Path.Combine(data, "cache"))),
        ];

        Kept =
        [
            new StorageRowViewModel(this, "Price book",
                "Every market price from EDDN, your own docking and Spansh. Tidy it by age in System › Market data.",
                () => SizeOf(Path.Combine(data, "prices.bin")), null,
                openMarketData is null ? null : ("Market data", openMarketData)),
            new StorageRowViewModel(this, "EDDN queue and EDSM sync",
                "Scans not yet sent to EDDN, and how far EDSM has been sent your journal. Kept so nothing is lost or sent twice.",
                () => SizeOf(Path.Combine(data, "eddn-queue.json")) + SizeOf(Path.Combine(data, "edsm-sync.json")), null),
            new StorageRowViewModel(this, "Settings and saved pages",
                "Your settings, keys, routes, planner forms and what every page was showing, so you can go on where you left off.",
                () => SettingsAndPages(data), null),
        ];

        Journals = new StorageRowViewModel(this, "Elite Dangerous journals",
            "The game's own journal. ED Vektor only reads it: it never changes, moves or deletes the journal files.",
            () => JournalSize(_journal.Folder), null);

        RefreshCommand = new RelayCommand(() => _ = CountAsync());
        voice.Removed += (_, _) => Dispatcher.UIThread.Post(() => _ = CountAsync());

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _timer.Tick += (_, _) => _ = CountAsync();
        _timer.Start();
        _ = CountAsync();
    }

    public IReadOnlyList<StorageRowViewModel> Removable { get; }
    public IReadOnlyList<StorageRowViewModel> Kept { get; }
    public StorageRowViewModel Journals { get; }
    public RelayCommand RefreshCommand { get; }

    public string DataFolder => SavedState.Folder;
    public string VoiceFolder => _voice.Installer.Root;
    public string JournalFolder => _journal.Folder;

    /// <summary>All that ED Vektor itself keeps (not the journals).</summary>
    public string TotalText { get => _totalText; private set => Set(ref _totalText, value); }

    /// <summary>Counts every part again, off the UI thread.</summary>
    internal async Task CountAsync()
    {
        if (_counting) return;
        _counting = true;
        try
        {
            var rows = Removable.Concat(Kept).Append(Journals).ToList();
            var sizes = await Task.Run(() => rows.Select(r => r.Measure()).ToList());
            for (var i = 0; i < rows.Count; i++) rows[i].Size = sizes[i];
            TotalText = Format.Bytes(Removable.Concat(Kept).Sum(r => r.Size ?? 0));
            OnPropertyChanged(nameof(JournalFolder));
        }
        finally { _counting = false; }
    }

    // ---- Measuring ----

    internal static long SizeOf(string path)
    {
        try
        {
            if (File.Exists(path)) return new FileInfo(path).Length;
            if (Directory.Exists(path))
                return new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return 0;
    }

    /// <summary>The app's own .json files in its data folder, less the ones listed on their own rows.</summary>
    internal static long SettingsAndPages(string folder)
    {
        string[] own = ["system-lookups.json", "gec-pois.json", "eddn-queue.json", "edsm-sync.json"];
        try
        {
            if (!Directory.Exists(folder)) return 0;
            return new DirectoryInfo(folder).EnumerateFiles("*.json")
                .Where(f => !own.Contains(f.Name, StringComparer.OrdinalIgnoreCase))
                .Sum(f => f.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>The journal files and the game's companion files (Status.json, Market.json...). Read only.</summary>
    internal static long JournalSize(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return 0;
            var dir = new DirectoryInfo(folder);
            return dir.EnumerateFiles("Journal*.log").Sum(f => f.Length) + dir.EnumerateFiles("*.json").Sum(f => f.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static Task Delete(string file)
    {
        if (File.Exists(file)) File.Delete(file);
        return Task.CompletedTask;
    }

    private static Task DeleteFolder(string folder)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }
}

/// <summary>One part of what is on disk. Remove asks once more before it deletes.</summary>
public sealed class StorageRowViewModel : ObservableObject
{
    private readonly StorageViewModel _owner;
    private readonly Func<long> _measure;
    private readonly Func<Task>? _remove;
    private long? _size;
    private bool _confirming;
    private bool _removing;
    private string? _error;
    private DispatcherTimer? _confirmTimer;

    public StorageRowViewModel(StorageViewModel owner, string title, string description, Func<long> measure,
        Func<Task>? remove, (string Label, Action Open)? link = null)
    {
        _owner = owner;
        Title = title;
        Description = description;
        _measure = measure;
        _remove = remove;
        LinkLabel = link?.Label;
        OpenLinkCommand = new RelayCommand(() => link?.Open());
        RemoveCommand = new RelayCommand(() => _ = RemoveAsync());
        CancelCommand = new RelayCommand(() => Confirming = false);
    }

    public string Title { get; }
    public string Description { get; }
    public string? LinkLabel { get; }
    public bool HasLink => LinkLabel is not null;
    public RelayCommand OpenLinkCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand CancelCommand { get; }

    internal long Measure() => _measure();

    public long? Size
    {
        get => _size;
        set
        {
            if (!Set(ref _size, value)) return;
            OnPropertyChanged(nameof(SizeText));
            OnPropertyChanged(nameof(CanRemove));
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    public string SizeText => _size is { } s ? (s == 0 ? "—" : Format.Bytes(s)) : "…";
    public bool IsRemovable => _remove is not null;
    public bool CanRemove => _remove is not null && _size > 0 && !_removing;
    public bool IsEmpty => _remove is not null && _size == 0;

    /// <summary>The Remove button was pressed once: "Remove for good?" shows for a few seconds.</summary>
    public bool Confirming
    {
        get => _confirming;
        private set { if (Set(ref _confirming, value)) OnPropertyChanged(nameof(NotConfirming)); }
    }

    public bool NotConfirming => !_confirming;

    public string? Error { get => _error; private set { if (Set(ref _error, value)) OnPropertyChanged(nameof(HasError)); } }
    public bool HasError => _error is not null;

    private async Task RemoveAsync()
    {
        if (_remove is null || _removing) return;
        if (!Confirming)
        {
            Confirming = true;
            _confirmTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            _confirmTimer.Tick -= OnConfirmTimeout;
            _confirmTimer.Tick += OnConfirmTimeout;
            _confirmTimer.Stop();
            _confirmTimer.Start();
            return;
        }
        _confirmTimer?.Stop();
        Confirming = false;
        _removing = true;
        Error = null;
        OnPropertyChanged(nameof(CanRemove));
        try { await _remove(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = $"Could not remove it all: {ex.Message}";
        }
        finally
        {
            _removing = false;
            await _owner.CountAsync();
            OnPropertyChanged(nameof(CanRemove));
        }
    }

    private void OnConfirmTimeout(object? sender, EventArgs e)
    {
        _confirmTimer?.Stop();
        Confirming = false;
    }
}
