using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using EdVektor.App.Navigation;
using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Market;
using EdVektor.Services.Spansh;

namespace EdVektor.App.ViewModels;

/// <summary>How old a price may be on Mining › Sell.</summary>
public enum MiningPriceAge { Any, Day, Week, Month }

/// <summary>
/// Economy › Mining and its tabs: Session (the live session and every earlier one), Hotspots (rings you scanned and
/// Spansh's), Surface (Rhino mining locations and a radar of their deposits) and Sell (the best buyers of what miners
/// mine). Everything you choose, and Spansh's last answer, is saved between runs.
/// </summary>
public sealed class MiningViewModel : ObservableObject, IPageTabs
{
    public const string SessionTab = "session";
    public const string HotspotsTab = "hotspots";
    public const string SurfaceTab = "surface";
    public const string SellTab = "sell";
    private const string StateFile = "mining.json";
    public const int MaxProspects = 25;
    public const int MaxSpanshAsks = 8;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>What ring hotspots exist for, as Spansh names them (for its search).</summary>
    public static readonly IReadOnlyList<string> HotspotCommodities =
    [
        "Platinum", "Painite", "Low Temperature Diamonds", "Void Opals", "Alexandrite", "Benitoite", "Bromellite",
        "Grandidierite", "Monazite", "Musgravite", "Rhodplumsite", "Serendibite", "Tritium", "Osmium", "Palladium",
        "Gold", "Silver", "Bertrandite", "Indite", "Gallite", "Samarium", "Praseodymium",
    ];

    /// <summary>What miners mine (commodity symbols), for Sell and the targets.</summary>
    public static readonly IReadOnlyList<string> MiningCommodities =
    [
        "platinum", "painite", "lowtemperaturediamond", "opal", "alexandrite", "benitoite", "bromellite", "grandidierite",
        "monazite", "musgravite", "rhodplumsite", "serendibite", "tritium", "osmium", "palladium", "gold", "silver",
        "bertrandite", "indite", "gallite", "samarium", "praseodymium", "coltan", "lepidolite", "uraninite",
        "methanolmonohydratecrystals", "lithiumhydroxide", "methaneclathrate", "cobalt", "rutile", "bauxite",
    ];

    private readonly MiningService _mining;
    private readonly MarketService? _market;
    private readonly Connections? _connections;
    private readonly SettingsStore? _settings;
    private readonly Func<PriceBook?> _prices;
    private PageTabViewModel _tab;
    private DateTimeOffset? _selected;
    private string _hotspotFilter;
    private string _spanshCommodity;
    private List<SavedHit> _spanshHits;
    private string? _spanshFrom;
    private DateTimeOffset? _spanshAt;
    private string _surfaceFilter;
    private string _maxDistance;
    private bool _largePad;
    private bool _carriers;
    private MiningPriceAge _age;
    private Dictionary<string, Offer?> _best = new(StringComparer.OrdinalIgnoreCase);
    private int _pricing;
    private CancellationTokenSource? _cancel;

    public MiningViewModel(MiningService mining, SettingsStore? settings = null, MarketService? market = null, Connections? connections = null)
    {
        _mining = mining;
        _settings = settings;
        _market = market;
        _connections = connections;
        _prices = () => _market?.Prices ?? _connections?.Prices;
        var saved = SavedState.Load<Saved>(StateFile);
        _selected = saved?.Selected;
        _hotspotFilter = saved?.HotspotFilter ?? "";
        _spanshCommodity = HotspotCommodities.Contains(saved?.SpanshCommodity ?? "") ? saved!.SpanshCommodity! : HotspotCommodities[0];
        _spanshHits = saved?.SpanshHits ?? [];
        _spanshFrom = saved?.SpanshFrom;
        _spanshAt = saved?.SpanshAt;
        _surfaceFilter = saved?.SurfaceFilter ?? "";
        _maxDistance = saved?.MaxDistance ?? "200";
        _largePad = saved?.LargePad ?? false;
        _carriers = saved?.Carriers ?? false;
        _age = saved?.Age ?? MiningPriceAge.Month;
        Tabs =
        [
            new(SessionTab, "Session", "Your mining session: prospector results, refined tonnes, tonnes an hour and cores, and every session before.", Select),
            new(HotspotsTab, "Hotspots", "Ring hotspots you scanned, and rings near you with hotspots on record at Spansh.", Select),
            new(SurfaceTab, "Surface", "Rhino surface mining: the planetary mining locations you worked, your notes, and a radar of the deposits.", Select),
            new(SellTab, "Sell", "Where to sell what miners mine: the best buyer of each commodity near you.", Select),
        ];
        var tab = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Mining));
        _tab = Tabs.FirstOrDefault(t => t.Key == tab) ?? Tabs[0];
        _tab.IsSelected = true;
        Ages =
        [
            new("Any age", () => Age == MiningPriceAge.Any, () => Age = MiningPriceAge.Any),
            new("1 month", () => Age == MiningPriceAge.Month, () => Age = MiningPriceAge.Month),
            new("1 week", () => Age == MiningPriceAge.Week, () => Age = MiningPriceAge.Week),
            new("1 day", () => Age == MiningPriceAge.Day, () => Age = MiningPriceAge.Day),
        ];
        TargetChoices = [.. MiningCommodities.Select(s => new CommodityChoice(s, CommodityCatalog.NameOf(s))).OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)];
        _newTarget = TargetChoices.FirstOrDefault(c => c.Symbol == "platinum") ?? TargetChoices[0];
        LiveCommand = new RelayCommand(() => SelectSession(null));
        AddTargetCommand = new RelayCommand(AddTarget);
        SearchSpanshCommand = new RelayCommand(() => _ = SearchSpanshAsync());
        AskSpanshCommand = new RelayCommand(() => _ = AskSpanshAsync());
        CancelCommand = new RelayCommand(() => _cancel?.Cancel());
        mining.Changed += Rebuild;
        mining.Moved += RebuildRadar;
        if (market is not null) market.Changed += () => { if (IsSellTab) _ = PriceAsync(); };
        RestoreSpansh();
        Rebuild();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        timer.Tick += (_, _) => { if (!IsLoading) RebuildSession(); };
        timer.Start();
    }

    private sealed record Saved(
        DateTimeOffset? Selected, string? HotspotFilter, string? SpanshCommodity, List<SavedHit>? SpanshHits, string? SpanshFrom,
        DateTimeOffset? SpanshAt, string? SurfaceFilter, string? MaxDistance, bool LargePad, bool Carriers, MiningPriceAge Age);

    /// <summary>A Spansh hit as saved.</summary>
    public sealed record SavedHit(string System, string Body, string Ring, string? RingType, List<string> Names, List<int> Counts,
        double? DistanceLy, double? ArrivalLs, string? Reserve);

    public IReadOnlyList<PageTabViewModel> Tabs { get; }
    public bool IsSessionTab => _tab.Key == SessionTab;
    public bool IsHotspotsTab => _tab.Key == HotspotsTab;
    public bool IsSurfaceTab => _tab.Key == SurfaceTab;
    public bool IsSellTab => _tab.Key == SellTab;

    public bool IsLoading => !_mining.IsReady;
    public bool IsReady => _mining.IsReady;

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsSessionTab));
        OnPropertyChanged(nameof(IsHotspotsTab));
        OnPropertyChanged(nameof(IsSurfaceTab));
        OnPropertyChanged(nameof(IsSellTab));
        if (IsSellTab) _ = PriceAsync();
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Mining)] = tab.Key;
        _settings.Save();
    }

    private void Save() => SavedState.Save(StateFile, new Saved(_selected, _hotspotFilter, _spanshCommodity, _spanshHits, _spanshFrom, _spanshAt,
        _surfaceFilter, _maxDistance, _largePad, _carriers, _age));

    private void Rebuild()
    {
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsReady));
        if (IsLoading) return;
        RebuildSession();
        RebuildTargets();
        RebuildHotspots();
        RebuildSurface();
        RebuildRadar();
        _ = PriceAsync();
    }

    // =====================================================================================
    // Session
    // =====================================================================================

    public RelayCommand LiveCommand { get; }

    /// <summary>The session shown at the top: the one picked in the list, else the live (or last) one.</summary>
    public MiningSession? Shown { get; private set; }

    public bool HasSession => !IsLoading && Shown is not null;
    public bool HasNoSession => !IsLoading && Shown is null;
    public bool IsShownLive { get; private set; }
    public bool IsPickedEarlier => _selected is not null && Shown is not null && !IsShownLive;

    public string SessionTitle { get; private set; } = "";
    public string SessionWhere { get; private set; } = "";
    public string RefinedText { get; private set; } = "";
    public string PerHourText { get; private set; } = "";
    public string DurationText { get; private set; } = "";
    public string DurationDetail { get; private set; } = "";
    public string ProspectedText { get; private set; } = "";
    public string ContentText { get; private set; } = "";
    public string CoresText { get; private set; } = "";
    public string LimpetsText { get; private set; } = "";
    public string LimpetsDetail { get; private set; } = "";
    public string ValueText { get; private set; } = "";
    public string ValueDetail { get; private set; } = "";
    public string HighShare { get; private set; } = "";

    public ObservableCollection<RefinedRow> RefinedRows { get; } = [];
    public bool HasRefined => RefinedRows.Count > 0;
    public ObservableCollection<ProspectRow> ProspectRows { get; } = [];
    public bool HasProspects => ProspectRows.Count > 0;
    public string ProspectsTitle { get; private set; } = "";
    public ObservableCollection<string> Motherlodes { get; } = [];
    public bool HasMotherlodes => Motherlodes.Count > 0;
    public ObservableCollection<BestRow> BestRows { get; } = [];
    public bool HasBest => BestRows.Count > 0;

    public ObservableCollection<SessionRow> Sessions { get; } = [];
    public bool HasSessions => Sessions.Count > 0;
    public string SessionsTitle { get; private set; } = "";
    public string TotalsText { get; private set; } = "";

    public string NoSessionText =>
        "No mining in your journal yet. Fire a prospector limpet at an asteroid, or refine with the Rhino on a planet, and a session starts here: " +
        "what each asteroid holds, tonnes refined and tonnes an hour, motherlodes and limpets used.";

    internal void SelectSession(MiningSession? s)
    {
        _selected = s is null || s == LiveOrLast() && _mining.Tracker.IsLive(DateTimeOffset.UtcNow) ? null : s.Start;
        Save();
        RebuildSession();
    }

    private MiningSession? LiveOrLast() => _mining.Tracker.AllSessions().FirstOrDefault();

    private void RebuildSession()
    {
        var now = DateTimeOffset.UtcNow;
        var t = _mining.Tracker;
        var all = t.AllSessions().ToList();
        Shown = _selected is { } pick ? all.FirstOrDefault(s => s.Start == pick) ?? all.FirstOrDefault() : all.FirstOrDefault();
        IsShownLive = Shown is not null && Shown == t.Session && t.IsLive(now);
        RefinedRows.Clear();
        ProspectRows.Clear();
        Motherlodes.Clear();
        BestRows.Clear();
        if (Shown is { } s)
        {
            SessionTitle = IsShownLive ? "Live session" : "Session of " + s.Start.ToLocalTime().ToString("d MMM yyyy, HH:mm", Inv);
            SessionWhere = string.Join("  ·  ", new[] { s.Body is { Length: > 0 } b && !b.Equals(s.System, StringComparison.OrdinalIgnoreCase) ? b : null,
                s.System.Length > 0 && !(s.Body ?? "").StartsWith(s.System, StringComparison.OrdinalIgnoreCase) ? s.System : null,
                s.OnSurface ? "Rhino surface mining" : null }.Where(x => x is { Length: > 0 }));
            if (SessionWhere.Length == 0) SessionWhere = s.System;
            RefinedText = $"{s.TotalRefined:#,0} t";
            PerHourText = $"{s.TonsPerHour.ToString("0.0", Inv)} t";
            DurationText = Duration(s.Duration);
            DurationDetail = IsShownLive ? "since " + s.Start.ToLocalTime().ToString("HH:mm", Inv) + ", last " + Format.Ago(s.LastActivity, now)
                : s.Start.ToLocalTime().ToString("HH:mm", Inv) + "–" + s.LastActivity.ToLocalTime().ToString("HH:mm", Inv);
            ProspectedText = s.Prospected.ToString("#,0", Inv);
            ContentText = $"{s.Count(ProspectContent.High)} / {s.Count(ProspectContent.Medium)} / {s.Count(ProspectContent.Low)}";
            HighShare = s.Prospected == 0 ? "no asteroids prospected" : $"{100.0 * s.Count(ProspectContent.High) / s.Prospected:0}% high content";
            CoresText = s.Cracked.ToString("#,0", Inv);
            LimpetsText = s.LimpetsUsed.ToString("#,0", Inv);
            LimpetsDetail = string.Join(" · ", s.Limpets.OrderByDescending(l => l.Value).Select(l => $"{l.Value} {LimpetName(l.Key)}"));
            if (LimpetsDetail.Length == 0) LimpetsDetail = "none launched";
            long value = 0;
            var priced = 0;
            foreach (var (symbol, tonnes) in s.Refined.OrderByDescending(r => r.Value).ThenBy(r => s.NameOf(r.Key), StringComparer.OrdinalIgnoreCase))
            {
                var best = _best.GetValueOrDefault(symbol);
                if (best is not null) { value += best.Row.Sell * (long)tonnes; priced++; }
                RefinedRows.Add(new RefinedRow(s.NameOf(symbol), tonnes, s.TotalRefined, best));
            }
            ValueText = priced == 0 ? "—" : "≈ " + Format.CreditsShort(value);
            ValueDetail = priced == 0 ? "no buyer known nearby (see Sell)" : priced < s.Refined.Count ? "at the best price known, some unpriced" : "at the best price known (Sell)";
            var targets = _mining.Targets;
            foreach (var p in Enumerable.Reverse(s.Prospects).Take(MaxProspects)) ProspectRows.Add(new ProspectRow(p, t.Meets(p), targets));
            ProspectsTitle = s.Prospected > MaxProspects ? $"Prospected asteroids · newest {MaxProspects} of {s.Prospected:#,0}" : "Prospected asteroids";
            foreach (var (m, n) in s.Motherlodes.OrderByDescending(m => m.Value)) Motherlodes.Add($"{n}× {m}");
            foreach (var (m, pct) in s.Best.OrderByDescending(b => b.Value).Take(8)) BestRows.Add(new BestRow(m, pct));
        }
        Sessions.Clear();
        foreach (var x in all) Sessions.Add(new SessionRow(x, this, x == Shown, x == t.Session && t.IsLive(now)));
        SessionsTitle = all.Count == 1 ? "1 session" : $"{all.Count:#,0} sessions";
        TotalsText = all.Count == 0 ? "" :
            $"{all.Sum(x => x.TotalRefined):#,0} t refined in all · {all.Sum(x => x.Prospected):#,0} asteroids prospected · {all.Sum(x => x.Cracked):#,0} cores cracked";
        foreach (var name in new[]
                 {
                     nameof(Shown), nameof(HasSession), nameof(HasNoSession), nameof(IsShownLive), nameof(IsPickedEarlier), nameof(SessionTitle),
                     nameof(SessionWhere), nameof(RefinedText), nameof(PerHourText), nameof(DurationText), nameof(DurationDetail), nameof(ProspectedText),
                     nameof(ContentText), nameof(HighShare), nameof(CoresText), nameof(LimpetsText), nameof(LimpetsDetail), nameof(ValueText),
                     nameof(ValueDetail), nameof(HasRefined), nameof(HasProspects), nameof(ProspectsTitle), nameof(HasMotherlodes), nameof(HasBest),
                     nameof(HasSessions), nameof(SessionsTitle), nameof(TotalsText),
                 })
            OnPropertyChanged(name);
    }

    internal static string Duration(TimeSpan d) =>
        d.TotalHours >= 1 ? $"{(int)d.TotalHours} h {d.Minutes:00} min" : $"{Math.Max(1, (int)Math.Round(d.TotalMinutes))} min";

    internal static string LimpetName(string kind) => kind switch
    {
        "Collection" => "collector",
        "Prospector" => "prospector",
        "FuelTransfer" => "fuel",
        "Hatchbreaker" => "hatch breaker",
        _ => kind.ToLowerInvariant(),
    };

    // ---- Targets ------------------------------------------------------------------------------

    public IReadOnlyList<CommodityChoice> TargetChoices { get; }
    public ObservableCollection<TargetRow> TargetRows { get; } = [];
    public bool HasTargets => TargetRows.Count > 0;
    public RelayCommand AddTargetCommand { get; }

    private CommodityChoice _newTarget;
    public CommodityChoice NewTarget { get => _newTarget; set => Set(ref _newTarget, value); }

    private string _newPercent = "25";
    public string NewPercent { get => _newPercent; set => Set(ref _newPercent, value); }

    private void AddTarget()
    {
        if (!double.TryParse(_newPercent.Replace(',', '.').Trim().TrimEnd('%'), NumberStyles.Float, Inv, out var pct)) return;
        pct = Math.Clamp(pct, 1, 100);
        var list = _mining.Targets.Where(t => !t.Symbol.Equals(_newTarget.Symbol, StringComparison.OrdinalIgnoreCase)).ToList();
        list.Add(new ProspectTarget(_newTarget.Symbol, pct));
        _mining.SetTargets(list);
        RebuildTargets();
        RebuildSession();
    }

    internal void RemoveTarget(ProspectTarget t)
    {
        _mining.SetTargets(_mining.Targets.Where(x => x != t));
        RebuildTargets();
        RebuildSession();
    }

    private void RebuildTargets()
    {
        TargetRows.Clear();
        foreach (var t in _mining.Targets.OrderBy(t => CommodityCatalog.NameOf(t.Symbol), StringComparer.OrdinalIgnoreCase))
            TargetRows.Add(new TargetRow(t, this));
        OnPropertyChanged(nameof(HasTargets));
    }

    // =====================================================================================
    // Hotspots
    // =====================================================================================

    public ObservableCollection<HotspotRow> HotspotRows { get; } = [];
    public ObservableCollection<SegmentChoice> HotspotFilters { get; } = [];
    public bool HasHotspots => HotspotRows.Count > 0;
    public bool HasNoHotspots => !IsLoading && _mining.Tracker.Hotspots.Count == 0;
    public bool HasHotspotFilters => HotspotFilters.Count > 2;
    public string HotspotsTitle { get; private set; } = "";

    private void RebuildHotspots()
    {
        var t = _mining.Tracker;
        var here = t.Position;
        var names = t.Hotspots.SelectMany(h => h.Signals.Select(s => s.Name)).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        if (_hotspotFilter.Length > 0 && !names.Contains(_hotspotFilter, StringComparer.OrdinalIgnoreCase)) _hotspotFilter = "";
        HotspotFilters.Clear();
        HotspotFilters.Add(new SegmentChoice("All", () => _hotspotFilter.Length == 0, () => SetHotspotFilter("")) { Count = t.Hotspots.Count });
        foreach (var n in names)
            HotspotFilters.Add(new SegmentChoice(n, () => _hotspotFilter.Equals(n, StringComparison.OrdinalIgnoreCase), () => SetHotspotFilter(n))
            {
                Count = t.Hotspots.Count(h => h.Signals.Any(s => s.Name.Equals(n, StringComparison.OrdinalIgnoreCase))),
            });
        HotspotRows.Clear();
        var rows = t.Hotspots
            .Where(h => _hotspotFilter.Length == 0 || h.Signals.Any(s => s.Name.Equals(_hotspotFilter, StringComparison.OrdinalIgnoreCase)))
            .Select(h => new HotspotRow(h, here is { } o && t.Positions.TryGetValue(h.System, out var p) ? PriceBook.Distance(o, p) : null, _hotspotFilter))
            .OrderBy(r => r.DistanceLy ?? double.MaxValue)
            .ThenByDescending(r => r.Hotspots.Time);
        foreach (var r in rows) HotspotRows.Add(r);
        HotspotsTitle = t.Hotspots.Count == 1 ? "1 ring with hotspots" : $"{t.Hotspots.Count:#,0} rings with hotspots";
        OnPropertyChanged(nameof(HasHotspots));
        OnPropertyChanged(nameof(HasNoHotspots));
        OnPropertyChanged(nameof(HasHotspotFilters));
        OnPropertyChanged(nameof(HotspotsTitle));
    }

    private void SetHotspotFilter(string name)
    {
        _hotspotFilter = name;
        Save();
        RebuildHotspots();
    }

    // ---- Spansh ---------------------------------------------------------------------------------

    public IReadOnlyList<string> SpanshCommodities => HotspotCommodities;

    public string SpanshCommodity
    {
        get => _spanshCommodity;
        set
        {
            if (value is null || !Set(ref _spanshCommodity, value)) return;
            Save();
        }
    }

    public RelayCommand SearchSpanshCommand { get; }
    public RelayCommand CancelCommand { get; }
    public ObservableCollection<SpanshHotspotRow> SpanshRows { get; } = [];
    public bool HasSpanshRows => SpanshRows.Count > 0;
    public string SpanshTitle { get; private set; } = "";

    private bool _isSearching;
    public bool IsSearching { get => _isSearching; private set { if (Set(ref _isSearching, value)) OnPropertyChanged(nameof(CanSearchSpansh)); } }
    public bool SpanshOff => _connections is { Config.SpanshLookups: false };
    public bool CanSearchSpansh => _connections is not null && !SpanshOff && !IsSearching;

    private string _spanshStatus = "";
    public string SpanshStatus { get => _spanshStatus; private set { if (Set(ref _spanshStatus, value)) OnPropertyChanged(nameof(HasSpanshStatus)); } }
    public bool HasSpanshStatus => SpanshStatus.Length > 0;
    private bool _spanshProblem;
    public bool SpanshProblem { get => _spanshProblem; private set => Set(ref _spanshProblem, value); }

    public async Task SearchSpanshAsync()
    {
        if (_connections is null || SpanshOff || IsSearching) return;
        var from = _mining.Tracker.System;
        if (from.Length == 0)
        {
            SpanshStatus = "Where you are is not known yet, so Spansh was not asked.";
            SpanshProblem = true;
            return;
        }
        _cancel?.Cancel();
        _cancel = new CancellationTokenSource();
        IsSearching = true;
        SpanshProblem = false;
        var commodity = _spanshCommodity;
        SpanshStatus = $"Asking Spansh for rings with {commodity} hotspots near {from}…";
        try
        {
            var hits = await _connections.Plotter.FindHotspotsAsync(commodity, from, 1, _cancel.Token);
            _spanshHits = [.. hits.Select(h => new SavedHit(h.System, h.Body, h.Ring, h.RingType, [.. h.Signals.Select(s => s.Name)],
                [.. h.Signals.Select(s => s.Count)], h.DistanceLy, h.ArrivalLs, h.Reserve))];
            _spanshFrom = from;
            _spanshAt = DateTimeOffset.UtcNow;
            Save();
            RestoreSpansh();
            SpanshStatus = hits.Count == 0 ? $"Spansh knows no ring with {commodity} hotspots near {from}." : "";
        }
        catch (PlotException ex)
        {
            SpanshStatus = ex.UnknownSystem ? PlotException.UnknownSystemText : $"Spansh did not answer ({ex.Message}). The last answer stays.";
            SpanshProblem = true;
        }
        catch (OperationCanceledException)
        {
            SpanshStatus = "Stopped.";
        }
        IsSearching = false;
    }

    private void RestoreSpansh()
    {
        SpanshRows.Clear();
        var commodity = _spanshHits.Count > 0 ? _spanshCommodity : "";
        foreach (var h in _spanshHits) SpanshRows.Add(new SpanshHotspotRow(h, commodity));
        SpanshTitle = _spanshFrom is null ? "" :
            $"{_spanshHits.Count:#,0} {(_spanshHits.Count == 1 ? "ring" : "rings")} near {_spanshFrom}" + (_spanshAt is { } at ? " · " + Format.Ago(at) : "");
        OnPropertyChanged(nameof(HasSpanshRows));
        OnPropertyChanged(nameof(SpanshTitle));
    }

    // =====================================================================================
    // Surface
    // =====================================================================================

    public ObservableCollection<SiteRow> SiteRows { get; } = [];
    public ObservableCollection<SegmentChoice> SurfaceFilters { get; } = [];
    public bool HasSites => SiteRows.Count > 0;
    public bool HasNoSites => !IsLoading && _mining.Tracker.Sites.Count == 0;
    public bool HasSurfaceFilters => SurfaceFilters.Count > 2;

    private void RebuildSurface()
    {
        var t = _mining.Tracker;
        var commodities = t.Sites.Values.SelectMany(s => s.Refined.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
        if (_surfaceFilter.Length > 0 && !commodities.Contains(_surfaceFilter, StringComparer.OrdinalIgnoreCase)) _surfaceFilter = "";
        SurfaceFilters.Clear();
        SurfaceFilters.Add(new SegmentChoice("All", () => _surfaceFilter.Length == 0, () => SetSurfaceFilter("")));
        foreach (var c in commodities)
            SurfaceFilters.Add(new SegmentChoice(c, () => _surfaceFilter.Equals(c, StringComparison.OrdinalIgnoreCase), () => SetSurfaceFilter(c)));
        SiteRows.Clear();
        foreach (var s in t.Sites.Values.Where(s => _surfaceFilter.Length == 0 || s.Refined.ContainsKey(_surfaceFilter)).OrderByDescending(s => s.Last))
        {
            var total = t.MiningLocations(s.Key.SystemAddress, s.Key.BodyId);
            var worked = t.Sites.Keys.Count(k => k.SystemAddress == s.Key.SystemAddress && k.BodyId == s.Key.BodyId && k.Location is not null);
            var deposits = t.Deposits.Count(d => d.SystemAddress == s.Key.SystemAddress && d.BodyId == s.Key.BodyId && d.Location == s.Key.Location);
            SiteRows.Add(new SiteRow(s, total, worked, deposits, _mining));
        }
        OnPropertyChanged(nameof(HasSites));
        OnPropertyChanged(nameof(HasNoSites));
        OnPropertyChanged(nameof(HasSurfaceFilters));
    }

    private void SetSurfaceFilter(string c)
    {
        _surfaceFilter = c;
        Save();
        RebuildSurface();
    }

    // ---- Radar ----------------------------------------------------------------------------------

    private IReadOnlyList<Controls.MiningRadarMark> _radarMarks = [];
    public IReadOnlyList<Controls.MiningRadarMark> RadarMarks { get => _radarMarks; private set => Set(ref _radarMarks, value); }
    public ObservableCollection<RadarRow> RadarRows { get; } = [];
    public bool HasRadar => RadarMarks.Count > 0;
    public string RadarTitle { get; private set; } = "";

    private void RebuildRadar()
    {
        var marks = new List<Controls.MiningRadarMark>();
        var t = _mining.Tracker;
        if (!IsLoading && _mining.Here is { PlanetRadius: > 0 } me && t.SystemAddress is { } address && t.HereBodyId is { } bodyId)
        {
            var r = me.PlanetRadius!.Value;
            var heading = me.Heading ?? 0;
            void Add(Controls.MiningRadarKind kind, double lat, double lon, string tag, string label)
            {
                var dist = MiningTracker.Distance(me.Latitude, me.Longitude, lat, lon, r);
                var bearing = MiningTracker.Bearing(me.Latitude, me.Longitude, lat, lon);
                var a = (bearing - heading) * Math.PI / 180;
                marks.Add(new Controls.MiningRadarMark(kind, dist * Math.Sin(a), dist * Math.Cos(a), dist, bearing, tag, label));
            }
            static string At(int? n) => n is { } i ? $" (mining location {i})" : "";
            foreach (var d in t.Deposits.Where(d => d.SystemAddress == address && d.BodyId == bodyId))
                Add(Controls.MiningRadarKind.Deposit, d.Lat, d.Lon, d.Commodities.FirstOrDefault() ?? "", $"{string.Join(", ", d.Commodities)} deposit{At(d.Location)}");
            if (t.ShipAt is { } ship && t.HereSite is { } site && site.SystemAddress == address && site.BodyId == bodyId)
                Add(Controls.MiningRadarKind.Ship, ship.Lat, ship.Lon, "Ship", "Your ship");
            foreach (var s in t.Sites.Values.Where(s => s.Key.SystemAddress == address && s.Key.BodyId == bodyId && s.Landings.Count > 0))
            {
                var last = s.Landings[^1];
                if (t.ShipAt == last) continue;
                Add(Controls.MiningRadarKind.Landing, last.Lat, last.Lon, "Landed", $"Where your ship landed last time{At(s.Key.Location)}");
            }
        }
        RadarMarks = marks;
        RadarRows.Clear();
        foreach (var m in marks.OrderBy(m => m.DistanceM).Take(8)) RadarRows.Add(new RadarRow(m));
        RadarTitle = _mining.Tracker.HereBody is { Length: > 0 } body ? "Surface radar · " + body : "Surface radar";
        OnPropertyChanged(nameof(HasRadar));
        OnPropertyChanged(nameof(RadarTitle));
    }

    // =====================================================================================
    // Sell
    // =====================================================================================

    public IReadOnlyList<SegmentChoice> Ages { get; }
    public ObservableCollection<PriceRowViewModel> PriceRows { get; } = [];
    public bool HasPriceRows => PriceRows.Count > 0;
    public RelayCommand AskSpanshCommand { get; }
    public string HoldValueText { get; private set; } = "";
    public bool HasHoldValue => HoldValueText.Length > 0;

    private bool _isPricing;
    public bool IsPricing { get => _isPricing; private set => Set(ref _isPricing, value); }

    private bool _isAsking;
    public bool IsAsking { get => _isAsking; private set { if (Set(ref _isAsking, value)) OnPropertyChanged(nameof(CanAskSpansh)); } }
    public bool CanAskSpansh => _connections is not null && !SpanshOff && !IsAsking;

    private string _sellStatus = "";
    public string SellStatus { get => _sellStatus; private set { if (Set(ref _sellStatus, value)) OnPropertyChanged(nameof(HasSellStatus)); } }
    public bool HasSellStatus => SellStatus.Length > 0;
    private bool _sellProblem;
    public bool SellProblem { get => _sellProblem; private set => Set(ref _sellProblem, value); }

    public string MaxDistance
    {
        get => _maxDistance;
        set
        {
            if (!Set(ref _maxDistance, value ?? "")) return;
            Save();
            _ = PriceAsync();
        }
    }

    public bool LargePad
    {
        get => _largePad;
        set
        {
            if (!Set(ref _largePad, value)) return;
            Save();
            _ = PriceAsync();
        }
    }

    public bool Carriers
    {
        get => _carriers;
        set
        {
            if (!Set(ref _carriers, value)) return;
            Save();
            _ = PriceAsync();
        }
    }

    public MiningPriceAge Age
    {
        get => _age;
        set
        {
            if (!Set(ref _age, value)) return;
            foreach (var a in Ages) a.Refresh();
            Save();
            _ = PriceAsync();
        }
    }

    /// <summary>The hold, by commodity symbol (limpets, mission cargo and stolen goods left out).</summary>
    private Dictionary<string, long> Hold() =>
        (_market?.Trade.Hold ?? []).Where(h => !h.Symbol.Equals("drones", StringComparison.OrdinalIgnoreCase))
            .Select(h => (Commodity.Symbol(h.Symbol), h.Count - h.MissionCount - h.Stolen))
            .Where(h => h.Item2 > 0)
            .GroupBy(h => h.Item1, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(h => h.Item2), StringComparer.OrdinalIgnoreCase);

    /// <summary>The commodities Sell shows: what miners mine, what you refined, and what is in the hold of those.</summary>
    private List<string> SellSymbols()
    {
        var mined = _mining.Tracker.AllSessions().SelectMany(s => s.Refined.Keys);
        var hold = Hold().Keys.Where(k => MiningCommodities.Contains(k, StringComparer.OrdinalIgnoreCase) || mined.Contains(k, StringComparer.OrdinalIgnoreCase));
        return [.. MiningCommodities.Concat(mined).Concat(hold).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private OfferQuery Query(string symbol)
    {
        var max = double.TryParse(_maxDistance, NumberStyles.Float, Inv, out var d) && d > 0 ? d : 0;
        TimeSpan? age = _age switch
        {
            MiningPriceAge.Day => TimeSpan.FromDays(1),
            MiningPriceAge.Week => TimeSpan.FromDays(7),
            MiningPriceAge.Month => TimeSpan.FromDays(31),
            _ => null,
        };
        return new OfferQuery(symbol, false, _market?.Trade.Position ?? _mining.Tracker.Position, max, 1, _largePad, _carriers, age);
    }

    /// <summary>Finds the best buyer of each commodity in the kept prices, in the background.</summary>
    public async Task PriceAsync()
    {
        if (IsLoading || _prices() is not { } book) return;
        var run = ++_pricing;
        IsPricing = true;
        if (_connections is not null && !_connections.PricesLoaded.IsCompleted) await _connections.PricesLoaded;
        var symbols = SellSymbols();
        var queries = symbols.Select(Query).ToList();
        var best = await Task.Run(() =>
        {
            var d = new Dictionary<string, Offer?>(StringComparer.OrdinalIgnoreCase);
            foreach (var q in queries) d[q.Symbol] = book.Find(q).FirstOrDefault();
            return d;
        });
        if (run != _pricing) return;
        _best = best;
        IsPricing = false;
        var hold = Hold();
        PriceRows.Clear();
        long holdValue = 0;
        foreach (var r in symbols.Select(s => new PriceRowViewModel(s, best.GetValueOrDefault(s), hold.GetValueOrDefault(s)))
                     .OrderByDescending(r => r.InHold > 0)
                     .ThenByDescending(r => r.Price))
        {
            PriceRows.Add(r);
            holdValue += r.HoldValue;
        }
        var minedInHold = PriceRows.Where(r => r.InHold > 0).Sum(r => r.InHold);
        HoldValueText = minedInHold == 0 ? "" : $"{minedInHold:#,0} t of mined commodities aboard · ≈ {Format.Credits(holdValue)} at each one's best buyer";
        OnPropertyChanged(nameof(HasPriceRows));
        OnPropertyChanged(nameof(HoldValueText));
        OnPropertyChanged(nameof(HasHoldValue));
        RebuildSession();
    }

    /// <summary>Asks Spansh for the best buyers: what is in the hold first, then the most valuable mined commodities.</summary>
    public async Task AskSpanshAsync()
    {
        if (_connections is null || SpanshOff || IsAsking) return;
        var from = _market?.Trade.System ?? _mining.Tracker.System;
        if (string.IsNullOrEmpty(from))
        {
            SellStatus = "Where you are is not known yet, so Spansh was not asked.";
            SellProblem = true;
            return;
        }
        var asks = PriceRows.OrderByDescending(r => r.InHold > 0).ThenByDescending(r => r.Price).Take(MaxSpanshAsks).Select(r => r.Symbol).ToList();
        _cancel?.Cancel();
        _cancel = new CancellationTokenSource();
        IsAsking = true;
        SellProblem = false;
        int answered = 0, failed = 0;
        string? problem = null;
        try
        {
            for (var i = 0; i < asks.Count; i++)
            {
                SellStatus = $"Asking Spansh about {CommodityCatalog.NameOf(asks[i])} ({i + 1} of {asks.Count})…";
                try { answered += await _connections.Stations.SearchAsync(Query(asks[i]), from, nearestFirst: false, _cancel.Token); }
                catch (PlotException ex)
                {
                    failed++;
                    problem = ex.Message;
                }
            }
            SellStatus = failed == asks.Count
                ? $"Spansh did not answer ({problem}). The prices are the ones the app has kept."
                : $"Spansh answered with {answered:#,0} {(answered == 1 ? "market" : "markets")}" + (failed > 0 ? $"; {failed} went unanswered" : "") + ".";
            SellProblem = failed > 0;
        }
        catch (OperationCanceledException)
        {
            SellStatus = "Stopped.";
        }
        IsAsking = false;
        await PriceAsync();
    }
}

// =========================================================================================
// Rows
// =========================================================================================

public sealed record CommodityChoice(string Symbol, string Name)
{
    public override string ToString() => Name;
}

public sealed class RefinedRow(string name, int tonnes, int total, Offer? best)
{
    public string Name { get; } = name;
    public string TonnesText { get; } = $"{tonnes:#,0} t";
    public double Share { get; } = total == 0 ? 0 : (double)tonnes / total;
    public string PriceText { get; } = best is null ? "—" : best.Row.Sell.ToString("#,0", CultureInfo.InvariantCulture);
    public string ValueText { get; } = best is null ? "—" : Format.CreditsShort(best.Row.Sell * (long)tonnes);
    public string PriceTip { get; } = best is null ? "No buyer known within the limits on Sell"
        : $"{best.Market.Station} · {best.Market.System} · prices {Format.Ago(best.Market.Updated)}";
}

public sealed class ProspectRow
{
    public ProspectRow(Prospect p, bool wanted, IReadOnlyList<ProspectTarget> targets)
    {
        TimeText = p.Time.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
        ContentText = p.Content switch { ProspectContent.High => "HIGH", ProspectContent.Medium => "MED", _ => "LOW" };
        IsHigh = p.Content == ProspectContent.High;
        IsMedium = p.Content == ProspectContent.Medium;
        IsLow = p.Content == ProspectContent.Low;
        Motherlode = p.Motherlode ?? "";
        IsWanted = wanted;
        MaterialsText = p.Materials.Count == 0 ? "nothing of value"
            : string.Join("  ·  ", p.Materials.Take(4).Select(m => $"{m.Name} {m.Percent.ToString("0.#", CultureInfo.InvariantCulture)}%"));
        MaterialsTip = string.Join("\n", p.Materials.Select(m =>
            $"{m.Name}: {m.Percent.ToString("0.0", CultureInfo.InvariantCulture)}%" +
            (targets.FirstOrDefault(t => t.Symbol.Equals(m.Symbol, StringComparison.OrdinalIgnoreCase)) is { } t
                ? $"  (target {t.MinPercent.ToString("0", CultureInfo.InvariantCulture)}%)" : "")));
        RemainingText = p.Remaining >= 99.95 ? "untouched" : $"{p.Remaining.ToString("0", CultureInfo.InvariantCulture)}% left";
        IsDepleted = p.Remaining < 99.95;
    }

    public string TimeText { get; }
    public string ContentText { get; }
    public bool IsHigh { get; }
    public bool IsMedium { get; }
    public bool IsLow { get; }
    public string Motherlode { get; }
    public bool HasMotherlode => Motherlode.Length > 0;
    public bool IsWanted { get; }
    public string MaterialsText { get; }
    public string MaterialsTip { get; }
    public string RemainingText { get; }
    public bool IsDepleted { get; }
}

public sealed record BestRow(string Name, double Percent)
{
    public string PercentText => Percent.ToString("0.0", CultureInfo.InvariantCulture) + "%";
    public double Share => Percent / 100;
}

public sealed class SessionRow(MiningSession s, MiningViewModel owner, bool isShown, bool isLive)
{
    public string DateText { get; } = s.Start.ToLocalTime().ToString("d MMM yyyy  HH:mm", CultureInfo.InvariantCulture);
    public string Where { get; } = s.Body ?? s.System;
    public string System { get; } = s.System;
    public string DurationText { get; } = MiningViewModel.Duration(s.Duration);
    public string RefinedText { get; } = $"{s.TotalRefined:#,0} t";
    public string PerHourText { get; } = s.TonsPerHour.ToString("0.0", CultureInfo.InvariantCulture);
    public string ProspectedText { get; } = s.Prospected.ToString("#,0", CultureInfo.InvariantCulture);
    public string CoresText { get; } = s.Cracked.ToString("#,0", CultureInfo.InvariantCulture);
    public string TopText { get; } = s.Refined.Count == 0 ? "—"
        : string.Join(", ", s.Refined.OrderByDescending(r => r.Value).Take(3).Select(r => $"{s.NameOf(r.Key)} {r.Value}"));
    public bool IsShown { get; } = isShown;
    public bool IsLive { get; } = isLive;
    public bool IsSurface { get; } = s.OnSurface;
    public RelayCommand ShowCommand { get; } = new(() => owner.SelectSession(s));
}

public sealed class TargetRow(ProspectTarget t, MiningViewModel owner)
{
    public string Name { get; } = CommodityCatalog.NameOf(t.Symbol);
    public string PercentText { get; } = "≥ " + t.MinPercent.ToString("0.#", CultureInfo.InvariantCulture) + "%";
    public RelayCommand RemoveCommand { get; } = new(() => owner.RemoveTarget(t));
}

public sealed class HotspotRow(RingHotspots h, double? distanceLy, string filter)
{
    public RingHotspots Hotspots { get; } = h;
    public double? DistanceLy { get; } = distanceLy;
    public string Ring { get; } = h.Ring;
    public string RingShort { get; } = h.System.Length > 0 && h.Ring.StartsWith(h.System, StringComparison.OrdinalIgnoreCase) && h.Ring.Length > h.System.Length
        ? h.Ring[h.System.Length..].Trim() : h.Ring;
    public string System { get; } = h.System;
    public string TypeText { get; } = h.RingClass ?? "—";
    public string ReserveText { get; } = h.Reserve ?? "—";
    public bool IsPristine { get; } = h.Reserve is "Pristine" or "Major";
    public string SignalsText { get; } = string.Join("  ·  ", h.Signals.Select(s => s.Count > 1 ? $"{s.Name} ×{s.Count}" : s.Name));
    public bool IsOverlap { get; } = filter.Length > 0 && h.Signals.Any(s => s.Name.Equals(filter, StringComparison.OrdinalIgnoreCase) && s.Count > 1);
    public string DistanceText { get; } = distanceLy is { } d ? d.ToString(d < 100 ? "0.0" : "#,0", CultureInfo.InvariantCulture) + " ly" : "—";
    public string ArrivalText { get; } = h.DistanceLs is { } ls ? ls.ToString("#,0", CultureInfo.InvariantCulture) + " ls" : "—";
    public string ScannedText { get; } = Format.Ago(h.Time);
}

public sealed class SpanshHotspotRow(MiningViewModel.SavedHit h, string commodity)
{
    public string System { get; } = h.System;
    public string Ring { get; } = h.Ring;
    public string RingShort { get; } = h.Ring.StartsWith(h.System, StringComparison.OrdinalIgnoreCase) && h.Ring.Length > h.System.Length
        ? h.Ring[h.System.Length..].Trim() : h.Ring;
    public string TypeText { get; } = h.RingType ?? "—";
    public string CountText { get; } = h.Names.Zip(h.Counts).Where(x => HotspotHit.Same(x.First, commodity)).Select(x => "×" + x.Second).FirstOrDefault() ?? "";
    public bool IsOverlap { get; } = h.Names.Zip(h.Counts).Any(x => HotspotHit.Same(x.First, commodity) && x.Second > 1);
    public string OthersText { get; } = string.Join("  ·  ", h.Names.Zip(h.Counts).Where(x => !HotspotHit.Same(x.First, commodity))
        .Select(x => x.Second > 1 ? $"{x.First} ×{x.Second}" : x.First));
    public string DistanceText { get; } = h.DistanceLy is { } d ? d.ToString(d < 100 ? "0.0" : "#,0", CultureInfo.InvariantCulture) + " ly" : "—";
    public string ArrivalText { get; } = h.ArrivalLs is { } ls ? ls.ToString("#,0", CultureInfo.InvariantCulture) + " ls" : "—";
}

public sealed class SiteRow
{
    private readonly MiningService _mining;
    private readonly SiteKey _key;
    private string _note;

    public SiteRow(SurfaceSite s, int locations, int worked, int deposits, MiningService mining)
    {
        _mining = mining;
        _key = s.Key;
        _note = mining.Note(s.Key);
        var shortBody = s.ShortBody;
        var body = shortBody == s.Body ? shortBody : "Body " + shortBody;
        Title = s.Key.Location is { } n ? $"{body} · Mining location {n}" : $"{body} · location not named";
        IsUnnamed = s.Key.Location is null;
        System = s.System;
        Visits = (s.Visits == 1 ? "1 visit" : $"{s.Visits} visits") + " · last " + Format.Ago(s.Last) + (deposits > 0 ? $" · {deposits} {(deposits == 1 ? "deposit" : "deposits")} on the radar" : "");
        RefinedText = string.Join("  ·  ", s.Refined.OrderByDescending(r => r.Value).ThenBy(r => r.Key, StringComparer.OrdinalIgnoreCase).Select(r => $"{r.Key} {r.Value} t"));
        LocationsText = locations == 0 ? "" : $"{locations} mining {(locations == 1 ? "location" : "locations")} on this body; you have worked {worked}";
    }

    public string Title { get; }
    public bool IsUnnamed { get; }
    public string System { get; }
    public string Visits { get; }
    public string RefinedText { get; }
    public string LocationsText { get; }
    public bool HasLocations => LocationsText.Length > 0;

    public string Note
    {
        get => _note;
        set
        {
            _note = value ?? "";
            _mining.SetNote(_key, _note);
        }
    }
}

public sealed class RadarRow(Controls.MiningRadarMark m)
{
    public string Label { get; } = m.Label;
    public bool IsDeposit { get; } = m.Kind == Controls.MiningRadarKind.Deposit;
    public bool IsShip { get; } = m.Kind == Controls.MiningRadarKind.Ship;
    public bool IsLanding { get; } = m.Kind == Controls.MiningRadarKind.Landing;
    public string DistanceText { get; } = Controls.MiningRadar.DistanceText(m.DistanceM);
    public string BearingText { get; } = "bearing " + ((int)Math.Round(m.Bearing) % 360).ToString("000", CultureInfo.InvariantCulture) + "°";
}

public sealed class PriceRowViewModel(string symbol, Offer? best, long inHold)
{
    public string Symbol { get; } = symbol;
    public string Name { get; } = CommodityCatalog.NameOf(symbol);
    public long InHold { get; } = inHold;
    public string InHoldText { get; } = inHold > 0 ? $"{inHold:#,0} t" : "";
    public long Price { get; } = best?.Row.Sell ?? 0;
    public bool HasBuyer { get; } = best is not null;
    public string PriceText { get; } = best is null ? "—" : best.Row.Sell.ToString("#,0", CultureInfo.InvariantCulture);
    public string MeanText { get; } = best is { Row.Mean: > 0 } b ? b.Row.Mean.ToString("#,0", CultureInfo.InvariantCulture) : "—";
    public string Station { get; } = best?.Market.Station ?? "";
    public string System { get; } = best?.Market.System ?? "";
    public bool IsCarrier { get; } = best?.Market.IsFleetCarrier == true;
    public string PadText { get; } = best?.Market.Pad?.ToString() ?? "";
    public string DistanceText { get; } = best?.DistanceLy is { } d ? d.ToString(d < 100 ? "0.0" : "#,0", CultureInfo.InvariantCulture) + " ly" : best is null ? "" : "?";
    public string DemandText { get; } = best is null ? "" : best.Row.Demand.ToString("#,0", CultureInfo.InvariantCulture);
    public string AgeText { get; } = best is null ? "" : Format.Ago(best.Market.Updated);
    public bool IsOld { get; } = best is not null && DateTimeOffset.UtcNow - best.Market.Updated > TimeSpan.FromDays(1);
    public bool IsStale { get; } = best is not null && DateTimeOffset.UtcNow - best.Market.Updated > TimeSpan.FromDays(7);
    public long HoldValue { get; } = best is null ? 0 : Math.Min(inHold, best.Row.Demand) * best.Row.Sell;
    public string HoldValueText => InHold > 0 && HasBuyer ? "≈ " + Format.CreditsShort(HoldValue) : "";
    public string SourceText { get; } = best?.Market.Source switch { PriceSource.Own => "You", PriceSource.Eddn => "EDDN", PriceSource.Spansh => "Spansh", _ => "" };
}
