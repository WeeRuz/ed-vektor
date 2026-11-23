using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using EdVektor.App.Services;
using EdVektor.Services.Market;

namespace EdVektor.App.ViewModels;

/// <summary>A name and a number on the Market data page.</summary>
public sealed record StatRow(string Label, string Value, string Tip = "");

/// <summary>Markets of one age, with a bar.</summary>
public sealed record AgeRow(string Label, string Value, double Fraction);

/// <summary>
/// System › Market data: what the price book behind Economy › Market holds (markets, prices, stations, their ages and
/// where they came from), the live EDDN feed this run, and tidying the book. Counted in the background.
/// </summary>
public sealed class MarketDataViewModel : ObservableObject
{
    private const string StateFile = "market-data.json";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly Connections _c;
    private readonly DispatcherTimer _timer;
    private PriceBookStats? _stats;
    private int _pruneAge;
    private bool _carriersOnly;
    private int _pruneCount;
    private string _pruneDone = "";
    private bool _busy;
    private int _tick;
    private string _schemaSig = "";

    private static readonly (string Label, TimeSpan? Age)[] PruneAges =
    [
        ("1 week", TimeSpan.FromDays(7)),
        ("1 month", TimeSpan.FromDays(31)),
        ("3 months", TimeSpan.FromDays(92)),
        ("Every age", null),
    ];

    public MarketDataViewModel(Connections connections, Action? openConnections = null)
    {
        _c = connections;
        var saved = SavedState.Load<Saved>(StateFile);
        _pruneAge = Math.Clamp(saved?.PruneAge ?? 1, 0, PruneAges.Length - 1);
        _carriersOnly = saved?.CarriersOnly ?? false;
        AgeChoices = [.. PruneAges.Select((a, i) => new SegmentChoice(a.Label, () => _pruneAge == i, () => PruneAge = i))];
        OpenConnectionsCommand = new RelayCommand(() => openConnections?.Invoke());
        PruneCommand = new RelayCommand(() => _ = PruneAsync());
        SaveCommand = new RelayCommand(() => _ = SaveAsync());
        _c.Changed += () => RefreshFeed();

        // The feed moves every few seconds; the book is counted again every half minute.
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _timer.Tick += (_, _) =>
        {
            RefreshFeed();
            if (++_tick % 6 == 0) _ = CountAsync();
        };
        _timer.Start();
        RefreshFeed();
        _ = CountAsync();
    }

    private sealed record Saved(int PruneAge, bool CarriersOnly);

    public RelayCommand OpenConnectionsCommand { get; }
    public RelayCommand PruneCommand { get; }
    public RelayCommand SaveCommand { get; }
    public IReadOnlyList<SegmentChoice> AgeChoices { get; }

    public ObservableCollection<StatRow> BookRows { get; } = [];
    public ObservableCollection<StatRow> SourceRows { get; } = [];
    public ObservableCollection<AgeRow> AgeRows { get; } = [];
    public ObservableCollection<StatRow> SchemaRows { get; } = [];

    public bool IsCounting => _stats is null;
    public bool IsCounted => _stats is not null;
    public string BookNote { get; private set; } = "";
    public string FileText { get; private set; } = "";

    // ---- Live feed ----

    public bool FeedOn => _c.Config.EddnListening;
    public bool FeedOff => !FeedOn;
    public bool FeedPaused => _c.Config.EddnReceive && !_c.Config.EddnListening;
    public bool FeedConnected => FeedOn && _c.FeedConnected;
    public string FeedState => !FeedOn ? (FeedPaused ? "Paused" : "Off") : _c.FeedConnected ? "Connected" : "Connecting";
    public string PerMinuteText { get; private set; } = "";
    public string FeedTotalsText { get; private set; } = "";
    public string FeedLastText { get; private set; } = "";
    public string FeedOffText => FeedPaused
        ? "The live feed is paused. Prices kept from before stay in the book, with their ages."
        : "The live feed is off. Switch on \"Receive the live feed\" in Connections to keep prices fresh.";
    public bool HasSchemas => SchemaRows.Count > 0;
    public bool HasFeedNumbers => FeedOn || _c.Feed.Total > 0;

    // ---- Tidy ----

    public int PruneAge
    {
        get => _pruneAge;
        set
        {
            if (!Set(ref _pruneAge, value)) return;
            foreach (var a in AgeChoices) a.Refresh();
            SaveState();
            UpdatePruneCount();
        }
    }

    public bool CarriersOnly
    {
        get => _carriersOnly;
        set
        {
            if (!Set(ref _carriersOnly, value)) return;
            SaveState();
            UpdatePruneCount();
        }
    }

    public bool CanPrune => _pruneCount > 0 && !_busy;
    public string PruneText => _pruneCount == 0
        ? "Nothing to remove with these choices."
        : $"{_pruneCount:#,0} {(_pruneCount == 1 ? "market" : "markets")} would be removed.";
    public string PruneButton => _pruneCount > 0 ? $"Remove {_pruneCount:#,0}" : "Remove";
    public string PruneDone { get => _pruneDone; private set => Set(ref _pruneDone, value); }

    private void SaveState() => SavedState.Save(StateFile, new Saved(_pruneAge, _carriersOnly));

    private PriceBookPrune Prune() =>
        new(PruneAges[_pruneAge].Age is { } a ? a : _carriersOnly ? null : TimeSpan.Zero, _carriersOnly);

    private void UpdatePruneCount()
    {
        _pruneCount = _c.PricesLoaded.IsCompleted ? _c.Prices.CountPrune(Prune()) : 0;
        foreach (var n in new[] { nameof(CanPrune), nameof(PruneText), nameof(PruneButton) }) OnPropertyChanged(n);
    }

    private async Task PruneAsync()
    {
        if (_busy) return;
        _busy = true;
        OnPropertyChanged(nameof(CanPrune));
        var p = Prune();
        var removed = await Task.Run(() => _c.Prices.Prune(p));
        await _c.SavePricesNowAsync();
        _busy = false;
        PruneDone = $"Removed {removed:#,0} {(removed == 1 ? "market" : "markets")}. Their stations' services and positions are kept.";
        await CountAsync();
    }

    private async Task SaveAsync()
    {
        await _c.SavePricesNowAsync();
        await CountAsync();
    }

    // ---- Counting ----

    private void RefreshFeed()
    {
        var f = _c.Feed;
        PerMinuteText = $"{f.PerMinute():#,0} msgs/min";
        FeedTotalsText = $"{f.Total:#,0} received this run · {f.Used:#,0} used by the price book · {_c.Prices.FeedMarkets:#,0} markets updated";
        FeedLastText = f.Last is { } t ? "last message " + Format.Ago(t) : "no messages yet this run";
        var schemas = f.Schemas();
        var sig = string.Join(",", schemas.Select(s => $"{s.Schema}:{s.Received}"));
        if (sig != _schemaSig)
        {
            _schemaSig = sig;
            SchemaRows.Clear();
            foreach (var s in schemas.Take(12))
                SchemaRows.Add(new StatRow(s.Schema, s.Received.ToString("#,0", Inv),
                    s.Used > 0 ? $"{s.Used:#,0} of them used by the price book" : "Not used by the price book (it is shared on to other apps)"));
        }
        foreach (var n in new[] { nameof(FeedOn), nameof(FeedOff), nameof(FeedPaused), nameof(FeedConnected), nameof(FeedState), nameof(PerMinuteText),
                     nameof(FeedTotalsText), nameof(FeedLastText), nameof(FeedOffText), nameof(HasSchemas), nameof(HasFeedNumbers) })
            OnPropertyChanged(n);
    }

    /// <summary>Counts the book in the background and shows it.</summary>
    public async Task CountAsync()
    {
        if (!_c.PricesLoaded.IsCompleted) await _c.PricesLoaded;
        var (stats, file, prune) = await Task.Run(() =>
        {
            var s = _c.Prices.Stats();
            var fi = _c.PricesFile;
            fi.Refresh();
            return (s, fi.Exists ? (fi.Length, (DateTimeOffset?)fi.LastWriteTimeUtc) : (0L, null), _c.Prices.CountPrune(Prune()));
        });
        _stats = stats;
        _pruneCount = prune;
        Show(stats, file);
        foreach (var n in new[] { nameof(IsCounting), nameof(IsCounted), nameof(BookNote), nameof(FileText), nameof(CanPrune), nameof(PruneText), nameof(PruneButton) })
            OnPropertyChanged(n);
    }

    private void Show(PriceBookStats s, (long Length, DateTimeOffset? Written) file)
    {
        string N(long n) => n.ToString("#,0", Inv);
        BookRows.Clear();
        BookRows.Add(new StatRow("Markets", $"{N(s.Markets)} of {N(PriceBook.MaxMarkets)}", "The oldest markets make room when the book is full; the ones you opened yourself go last."));
        BookRows.Add(new StatRow("Fleet carriers", N(s.Carriers)));
        BookRows.Add(new StatRow("Prices", N(s.Prices), "One price per commodity per market"));
        BookRows.Add(new StatRow("Commodities", N(s.Commodities)));
        BookRows.Add(new StatRow("Stations with services", N(s.Stations), "Services, economy and pads (Market › Services)"));
        BookRows.Add(new StatRow("Systems with positions", N(s.Systems), "Used to measure distances between markets"));
        BookRows.Add(new StatRow("Newest prices", s.Newest is { } n ? Format.Ago(n) : "none yet"));
        BookRows.Add(new StatRow("Oldest prices", s.Oldest is { } o ? Format.Ago(o) : "none yet"));

        SourceRows.Clear();
        SourceRows.Add(new StatRow("EDDN live feed", N(s.Eddn), "Markets other commanders shared while ED Vektor ran"));
        SourceRows.Add(new StatRow("Your own visits", N(s.Own), "Markets you opened in the game"));
        SourceRows.Add(new StatRow("Spansh", N(s.Spansh), "Answers to searches you made on the Market page"));

        AgeRows.Clear();
        string[] labels = ["Under an hour", "Under a day", "Under a week", "Under a month", "Older"];
        var max = Math.Max(1, s.Ages.Max());
        for (var i = 0; i < s.Ages.Count; i++) AgeRows.Add(new AgeRow(labels[i], N(s.Ages[i]), (double)s.Ages[i] / max));

        BookNote = s.Markets == 0 ? "The book is empty. It fills as you open markets, as the live feed runs, and from Spansh searches." : "";
        FileText = file.Written is { } w
            ? $"prices.bin · {file.Length / 1024.0 / 1024.0:0.0} MB on disk · saved {Format.Ago(w)}" + (_c.Prices.IsDirty ? " · newer changes not saved yet" : "")
            : "Not saved yet";
    }
}
