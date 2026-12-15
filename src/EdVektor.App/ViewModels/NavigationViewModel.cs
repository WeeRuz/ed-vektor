using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>
/// The Navigation page. Step 1: "Current route", the game's plotted route (or one handed over from elsewhere in the
/// app), with what EDSM and Spansh know about the next jumps and whether you have been there yourself.
/// </summary>
public sealed class NavigationViewModel : ObservableObject, IPageTabs
{
    public const string RouteTab = "route";
    public const string GalaxyTab = "galaxy";
    public const string NeutronTab = "neutron";
    public const string CarrierTab = "carrier";
    public const string RichesTab = "riches";
    public const string ColonisationTab = "colonisation";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly RouteService _routes;
    private readonly JournalService _journal;
    private readonly Action _openAccounts;

    private readonly SettingsStore? _settings;
    private PageTabViewModel _tab;

    private readonly RouteFactions _factions;

    public NavigationViewModel(RouteService routes, JournalService journal, Connections connections, Action openAccounts, SettingsStore? settings = null,
        RouteFactions? factions = null)
    {
        _factions = factions ?? new RouteFactions(null, null);
        // Reputation or bounties changed: colour the route's factions again.
        _factions.Changed += RefreshLookups;
        _settings = settings;
        Plotter = new GalaxyPlotterViewModel(routes, journal, connections, () => Select(Tabs![0]), openAccounts);
        Neutron = new NeutronRouterViewModel(routes, journal, connections, () => Select(Tabs![0]), openAccounts);
        Carrier = new CarrierPlotterViewModel(routes, journal, connections, () => Select(Tabs![0]), openAccounts);
        Riches = new RichesViewModel(routes, journal, connections, () => Select(Tabs![0]), openAccounts);
        Colonisation = new ColonisationPlotterViewModel(routes, connections, () => Select(Tabs![0]), openAccounts);
        Tabs =
        [
            new(RouteTab, "Current route", "The route you are flying: the game's, or one from a planner.", Select),
            new(GalaxyTab, "Galaxy plotter", "Plot a route with Spansh's galaxy plotter.", Select),
            new(NeutronTab, "Neutron router", "Waypoints along the neutron highway, from Spansh's neutron plotter.", Select),
            new(CarrierTab, "Carrier plotter", "Fleet carrier jumps and tritium, from Spansh's fleet carrier plotter.", Select),
            new(RichesTab, "Road to Riches", "Nearby systems with bodies worth scanning, from Spansh.", Select),
            new(ColonisationTab, "Colonisation plotter", "A chain of systems to claim, each in colonisation range of the last, to reach a system, from Spansh.", Select),
        ];
        var saved = settings?.Current.SectionPages.GetValueOrDefault(nameof(Navigation.SectionId.Navigation));
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;
        _routes = routes;
        _journal = journal;
        _openAccounts = openAccounts;
        BackToGameRouteCommand = new RelayCommand(routes.BackToGameRoute);
        OpenAccountsCommand = new RelayCommand(() => _openAccounts());
        routes.Changed += Rebuild;
        // The ETA counts from now: keep it moving between jumps.
        _etaTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _etaTimer.Tick += (_, _) => { OnPropertyChanged(nameof(EtaText)); OnPropertyChanged(nameof(EtaDetail)); };
        _etaTimer.Start();
        routes.CopyRequested += ShowCopied;
        routes.CopySettingsChanged += () => { OnPropertyChanged(nameof(CopyAfterJump)); OnPropertyChanged(nameof(CopyOnGalaxyMap)); };
        routes.LookupsChanged += RefreshLookups;
        journal.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(JournalService.State)) RaiseState();
        };
        Rebuild();
    }

    private readonly Avalonia.Threading.DispatcherTimer _etaTimer;

    public IReadOnlyList<PageTabViewModel> Tabs { get; }

    /// <summary>The Galaxy plotter tab.</summary>
    public GalaxyPlotterViewModel Plotter { get; }

    /// <summary>The Neutron router tab.</summary>
    public NeutronRouterViewModel Neutron { get; }

    /// <summary>The Carrier plotter tab.</summary>
    public CarrierPlotterViewModel Carrier { get; }

    /// <summary>The Road to Riches tab.</summary>
    public RichesViewModel Riches { get; }

    /// <summary>The Colonisation plotter tab.</summary>
    public ColonisationPlotterViewModel Colonisation { get; }

    public bool IsRouteTab => _tab.Key == RouteTab;
    public bool IsGalaxyTab => _tab.Key == GalaxyTab;
    public bool IsNeutronTab => _tab.Key == NeutronTab;
    public bool IsCarrierTab => _tab.Key == CarrierTab;
    public bool IsRichesTab => _tab.Key == RichesTab;
    public bool IsColonisationTab => _tab.Key == ColonisationTab;

    /// <summary>Shows the Current route tab (after another page fed a route).</summary>
    public void ShowRoute() => Select(Tabs[0]);

    /// <summary>Shows the Carrier plotter, filled in from <paramref name="carrier"/> (Economy › Fleet carrier).</summary>
    public void ShowCarrierPlotter(EdVektor.Journal.Carriers.FleetCarrier carrier)
    {
        Carrier.UseCarrier(carrier);
        Select(Tabs.First(t => t.Key == CarrierTab));
    }

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsRouteTab));
        OnPropertyChanged(nameof(IsGalaxyTab));
        OnPropertyChanged(nameof(IsNeutronTab));
        OnPropertyChanged(nameof(IsCarrierTab));
        OnPropertyChanged(nameof(IsRichesTab));
        OnPropertyChanged(nameof(IsColonisationTab));
        if (_settings is not null)
        {
            _settings.Current.SectionPages[nameof(Navigation.SectionId.Navigation)] = tab.Key;
            _settings.Save();
        }
    }

    public RelayCommand BackToGameRouteCommand { get; }
    public RelayCommand OpenAccountsCommand { get; }

    public ObservableCollection<RouteStopRow> Rows { get; } = [];

    public bool IsLoading => !_routes.IsReady && _journal.State != JournalState.NotFound;
    public bool IsNotFound => _journal.State == JournalState.NotFound;
    public bool HasRoute => _routes.IsReady && !_routes.Active.IsEmpty;
    public bool HasNoRoute => _routes.IsReady && _routes.Active.IsEmpty;

    /// <summary>"In-game route", or the planner that made the route shown.</summary>
    public string SourceText => _routes.Active.Source;
    public bool IsFedRoute => !_routes.IsGameRoute;

    /// <summary>"Back to game route" says what it goes back to.</summary>
    public string BackText => _routes.HasGameRoute ? "Back to game route" : "Back to game route (none plotted)";

    public string DestinationText => _routes.IsLoop ? (_routes.Ahead is [var next, ..] ? next.Stop.Name : "")
        : _routes.Active.Stops.Count > 0 ? _routes.Active.Stops[^1].Name : "";

    /// <summary>"Destination", or "Next stop" on a loop.</summary>
    public string DestinationLabel => _routes.IsLoop ? "Next stop" : "Destination";

    /// <summary>The route goes round: a stop you reach goes back on the end. Only for a route from a planner.</summary>
    public bool Loop
    {
        get => _routes.IsLoop;
        set => _routes.SetLoop(value);
    }

    /// <summary>Copy the next system to the clipboard after each jump. Kept between runs.</summary>
    public bool CopyAfterJump
    {
        get => _routes.CopyAfterJump;
        set => _routes.CopyAfterJump = value;
    }

    /// <summary>Copy the next system when the galaxy map opens. Kept between runs.</summary>
    public bool CopyOnGalaxyMap
    {
        get => _routes.CopyOnGalaxyMap;
        set => _routes.CopyOnGalaxyMap = value;
    }

    public string HereText => _routes.SystemName is { } s ? s : "Unknown";

    public string JumpsLeftText
    {
        get
        {
            var n = _routes.Remaining.Count;
            if (_routes.IsLoop) return n == 1 ? "Loop, 1 stop" : $"Loop, {n} stops";
            return n == 0 ? "Arrived" : n == 1 ? "1 jump" : $"{n} jumps";
        }
    }

    /// <summary>The jumps ahead added up.</summary>
    public string DistanceLeftText
    {
        get
        {
            var total = Rows.Where(r => r.IsAhead).Sum(r => r.JumpDistance ?? 0);
            return total > 0 ? Ly(total) : "–";
        }
    }

    // ---- Fuel and time ----

    /// <summary>
    /// Where to fill up next: the planner's refuel stop when it marked them (galaxy plotter), else the next scoopable
    /// star. "Here" when you are at it.
    /// </summary>
    public string NextRefuelText
    {
        get
        {
            if (_routes.IsLoop || _routes.Remaining.Count == 0) return "–";
            var stops = _routes.Active.Stops;
            var planned = stops.Any(s => s.Hints?.Refuel == true);
            bool Refuel(RouteStop s) => planned ? s.Hints?.Refuel == true : s.IsScoopable;
            if (_routes.CurrentIndex >= 0 && planned && Refuel(stops[_routes.CurrentIndex])) return "Here";
            var ahead = _routes.Remaining;
            for (var i = 0; i < ahead.Count; i++)
                if (Refuel(ahead[i])) return i == 0 ? "Next jump" : $"In {i + 1} jumps";
            return "None ahead";
        }
    }

    /// <summary>The system to fill up in, under <see cref="NextRefuelText"/>.</summary>
    public string NextRefuelSystem
    {
        get
        {
            if (_routes.IsLoop) return "";
            var planned = _routes.Active.Stops.Any(s => s.Hints?.Refuel == true);
            return _routes.Remaining.FirstOrDefault(s => planned ? s.Hints?.Refuel == true : s.IsScoopable)?.Name ?? "";
        }
    }

    /// <summary>
    /// Time to the destination at your own pace (the median time between your recent jumps). Counted from now: a
    /// stop longer than your usual jump pushes it back.
    /// </summary>
    public string EtaText
    {
        get
        {
            var left = _routes.Remaining.Count;
            if (_routes.IsLoop || left == 0) return "–";
            if (_routes.JumpPace is not { } pace) return "After a few jumps";
            return "≈ " + Duration(Eta(pace));
        }
    }

    /// <summary>The pace behind the ETA, and the clock time.</summary>
    public string EtaDetail
    {
        get
        {
            if (_routes.IsLoop || _routes.Remaining.Count == 0 || _routes.JumpPace is not { } pace) return "";
            return $"{pace.TotalSeconds:0} s per jump · arrive about {DateTimeOffset.Now.Add(Eta(pace)).ToString("HH:mm", Inv)}";
        }
    }

    private TimeSpan Eta(TimeSpan pace)
    {
        var left = _routes.Remaining.Count;
        var now = DateTimeOffset.UtcNow;
        var next = _routes.LastJump is { } last && last + pace > now ? last + pace - now : pace;
        return next + pace * (left - 1);
    }

    internal static string Duration(TimeSpan t) =>
        t.TotalMinutes < 1 ? "under a minute"
        : t.TotalHours < 1 ? $"{t.TotalMinutes:0} min"
        : $"{(int)t.TotalHours} h {t.Minutes} min";

    public string PlottedText => _routes.Active.Plotted is { } t
        ? "Plotted " + t.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv)
        : "";

    public string ScoopableText
    {
        get
        {
            var ahead = Rows.Where(r => r.IsAhead).ToList();
            if (ahead.Count == 0) return "";
            var scoop = ahead.Count(r => r.Stop.IsScoopable);
            return $"{scoop} of {ahead.Count} stars ahead are scoopable";
        }
    }

    /// <summary>What the lookups are doing, under the summary.</summary>
    public string LookupText
    {
        get
        {
            var lookup = _routes.Lookup;
            if (!lookup.EdsmOn && !lookup.SpanshOn) return "EDSM and Spansh lookups are off in Connections.";
            var window = Rows.Where(r => r.IsLookedUp).ToList();
            if (window.Count == 0) return "";
            var parts = new List<string>();
            if (lookup.EdsmOn) parts.Add($"EDSM {window.Count(r => r.Edsm is not null)}/{window.Count}");
            else parts.Add("EDSM off");
            if (lookup.SpanshOn) parts.Add($"Spansh {window.Count(r => r.Spansh is not null)}/{window.Count}");
            else parts.Add("Spansh off");
            var text = $"Next {window.Count} jumps checked: " + string.Join(" · ", parts);
            if (window.Count(r => r.IsUnknownToBoth) is var both and > 0)
                text += $" · {both} unknown to both";
            if (lookup.Waiting is { } wait) text += $" · paused {Math.Ceiling(wait.TotalSeconds):0} s (rate limit or no answer, see the status bar)";
            return text;
        }
    }

    public bool LookupsOff => !_routes.Lookup.EdsmOn && !_routes.Lookup.SpanshOn;

    private string _copiedText = "";
    private Avalonia.Threading.DispatcherTimer? _copiedTimer;

    /// <summary>"Copied Coests YM-Q d6-97" for a moment after a row was clicked.</summary>
    public string CopiedText { get => _copiedText; private set { if (Set(ref _copiedText, value)) OnPropertyChanged(nameof(HasCopied)); } }
    public bool HasCopied => CopiedText.Length > 0;

    public void ShowCopied(string name)
    {
        CopiedText = "Copied " + name;
        _copiedTimer?.Stop();
        _copiedTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _copiedTimer.Tick += (_, _) => { _copiedTimer.Stop(); CopiedText = ""; };
        _copiedTimer.Start();
    }

    private void Rebuild()
    {
        Rows.Clear();
        if (_routes.IsLoop)
        {
            // Round and round: every stop of the lap once. The one you are at stays on top (its trades are still to do);
            // when you jump on, it goes to the end.
            var ahead = _routes.Ahead;
            RouteStop? previous = _routes.CurrentIndex >= 0 ? _routes.Active.Stops[_routes.CurrentIndex] : null;
            if (previous is not null) Rows.Add(new RouteStopRow(previous, 0, null, true, false, false, false, _routes, _factions));
            for (var k = 0; k < ahead.Count; k++)
            {
                var stop = ahead[k].Stop;
                Rows.Add(new RouteStopRow(stop, k + 1, previous?.DistanceTo(stop), false, true, k == 0, k < RouteService.Lookahead, _routes, _factions));
                previous = stop;
            }
            RaiseState();
            return;
        }
        var stops = _routes.Active.Stops;
        var current = _routes.CurrentIndex;
        var aheadFrom = current >= 0 ? current + 1 : _routes.Active.IsGameRoute ? 1 : 0;
        for (var i = 0; i < stops.Count; i++)
        {
            // Where you are is shown above the list ("You are in").
            if (i == current) continue;
            // A plain A-to-B route: stops you have passed are not needed any more. (A loop keeps them, see above.)
            if (current >= 0 && i < current) continue;
            var jump = i > 0 ? stops[i - 1].DistanceTo(stops[i]) : null;
            var ahead = i >= aheadFrom;
            var lookedUp = ahead && i < aheadFrom + RouteService.Lookahead;
            Rows.Add(new RouteStopRow(stops[i], i, jump, i == current, ahead, i == aheadFrom, lookedUp, _routes, _factions));
        }
        RaiseState();
    }

    private void RefreshLookups()
    {
        foreach (var row in Rows) if (row.IsLookedUp) row.Refresh();
        OnPropertyChanged(nameof(LookupText));
        OnPropertyChanged(nameof(LookupsOff));
    }

    private void RaiseState()
    {
        foreach (var name in new[]
                 {
                     nameof(IsLoading), nameof(IsNotFound), nameof(HasRoute), nameof(HasNoRoute), nameof(SourceText), nameof(IsFedRoute),
                     nameof(BackText), nameof(DestinationText), nameof(DestinationLabel), nameof(Loop), nameof(HereText), nameof(JumpsLeftText), nameof(DistanceLeftText),
                     nameof(PlottedText), nameof(ScoopableText), nameof(NextRefuelText), nameof(NextRefuelSystem), nameof(EtaText), nameof(EtaDetail), nameof(LookupText), nameof(LookupsOff),
                 })
            OnPropertyChanged(name);
    }

    internal static string Ly(double d) => d.ToString(d >= 100 ? "#,0" : "0.0", Inv) + " ly";
}

/// <summary>One system on the route, as a row of the list.</summary>
public sealed class RouteStopRow(RouteStop stop, int index, double? jump, bool isHere, bool isAhead, bool isNext, bool isLookedUp, RouteService routes, RouteFactions? factions = null)
    : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public RouteStop Stop { get; } = stop;
    public string Name => Stop.Name;

    /// <summary>0 for the origin, then the jump number.</summary>
    public string NumberText => index == 0 ? "◦" : index.ToString(Inv);

    public double? JumpDistance { get; } = jump;
    public string JumpText => JumpDistance is { } d ? NavigationViewModel.Ly(d) : "";

    public bool IsHere { get; } = isHere;
    public bool IsAhead { get; } = isAhead;
    public bool IsNext { get; } = isNext;
    public bool IsBehind => !IsAhead && !IsHere;

    /// <summary>One of the next jumps that are looked up on EDSM and Spansh.</summary>
    public bool IsLookedUp { get; } = isLookedUp;

    // ---- Trade ----

    /// <summary>What to buy here (trade routes), over all stations of the system.</summary>
    public string BuyText => TradeText(TradeKind.Buy);
    public string SellText => TradeText(TradeKind.Sell);
    public bool HasBuy => BuyText.Length > 0;
    public bool HasSell => SellText.Length > 0;
    public bool HasTrade => HasBuy || HasSell;

    /// <summary>The trade at each station, in the order they are visited: one line per station.</summary>
    public IReadOnlyList<TradeStationRow> TradeStations => _tradeStations ??= TradeStationRow.Of(Stop.Trade);
    private IReadOnlyList<TradeStationRow>? _tradeStations;
    public string TradeTip => Stop.Trade is not { Count: > 0 } t ? "" : string.Join("\n", t.Select(a =>
        $"{(a.Kind == TradeKind.Buy ? "Buy" : "Sell")} {(a.Amount is { } n ? n.ToString("#,0", Inv) + " t " : "")}{a.Commodity}" +
        (a.Station is { Length: > 0 } st ? $" at {st}" : "") + (a.Price is { } p ? $", {p.ToString("#,0", Inv)} cr/t" : "")));

    private string TradeText(TradeKind kind)
    {
        if (Stop.Trade is not { Count: > 0 } t) return "";
        var items = t.Where(a => a.Kind == kind).ToList();
        if (items.Count == 0) return "";
        return (kind == TradeKind.Buy ? "BUY " : "SELL ") + string.Join(", ", items.Select(a =>
            (a.Amount is { } n ? n.ToString("#,0", Inv) + " t " : "") + a.Commodity));
    }

    // ---- Star ----

    public string StarText => Stop.StarClass is not null ? StarName(Stop.StarClass) : Stop.IsNeutron ? "Neutron star" : "";
    /// <summary>The planner says: scoop here.</summary>
    public bool IsRefuel => Stop.Hints?.Refuel == true;
    /// <summary>The planner says: FSD injection for the next jump.</summary>
    public bool IsInject => Stop.Hints?.Inject == true;
    public bool IsScoopable => Stop.IsScoopable && !IsRefuel;
    /// <summary>Neutron stars and white dwarfs supercharge the FSD.</summary>
    public bool IsBoost => Stop.IsNeutron || Stop.IsWhiteDwarf;

    // ---- EDSM ----

    public EdVektor.Services.Systems.EdsmSystem? Edsm => IsLookedUp ? routes.Lookup.Edsm(Stop) : null;
    public EdVektor.Services.Systems.SpanshSystem? Spansh => IsLookedUp && Stop.SystemAddress is not null ? routes.Lookup.Spansh(Stop) : null;
    private bool Asking => IsLookedUp && routes.Lookup.IsAsking(Stop);

    public string EdsmText => !IsLookedUp ? "" : !routes.Lookup.EdsmOn ? "off"
        : Edsm switch
        {
            null when routes.Lookup.EdsmGaveUp(Stop) => "No answer",
            null => Asking ? "checking…" : "waiting",
            { Known: false } => "Not on EDSM",
            { Bodies: 0 } => "No bodies",
            { Bodies: var n, BodyCount: { } total } when total > n => $"{n} of {total} bodies",
            { Bodies: 1 } => "1 body",
            { Bodies: var n } => $"{n} bodies",
        };

    /// <summary>EDSM has never heard of it: possibly undiscovered.</summary>
    public bool IsUnknownToEdsm => Edsm is { Known: false };
    public bool IsKnownToEdsm => Edsm is { Known: true };
    public bool IsEdsmPending => IsLookedUp && routes.Lookup.EdsmOn && Edsm is null;

    /// <summary>EDSM lacks bodies: not on EDSM, no bodies, or fewer than the system has. Worth scanning.</summary>
    public bool IsEdsmMissingBodies => EdVektor.Services.Systems.BodyKnowledge.EdsmLacks(Edsm, EdVektor.Services.Systems.BodyKnowledge.MostBodies(null, 0, Edsm, Spansh));

    public string DiscovererText => Edsm switch
    {
        { Known: false } when IsUnknownToBoth => "Unknown to EDSM and Spansh",
        { Known: false } => "Nobody on record",
        { Discoverer: { } who } when IsYou => "You (CMDR " + who + ")",
        { Discoverer: { } who } => "CMDR " + who,
        { Known: true, Bodies: > 0 } => "No discoverer on record",
        { Known: true } => "No bodies on record",
        _ => "",
    };

    public string DiscoveredDateText => Edsm?.Discovered is { } d ? d.ToString("yyyy-MM-dd", Inv) : "";

    /// <summary>Another commander is on record as the discoverer.</summary>
    public bool IsOtherPlayer => Edsm?.Discoverer is not null && !IsYou;

    public bool IsYou => Edsm?.Discoverer is { } who && routes.Commander is { } me && string.Equals(who, me, StringComparison.OrdinalIgnoreCase);

    // ---- Spansh ----

    public string SpanshText => !IsLookedUp ? "" : !routes.Lookup.SpanshOn ? "off" : Stop.SystemAddress is null ? "no id"
        : Spansh switch
        {
            null when routes.Lookup.SpanshGaveUp(Stop) => "No answer",
            null => Asking ? "checking…" : "waiting",
            { Known: false } => "Not on Spansh",
            { BodyCount: 1 } => "1 body",
            { BodyCount: { } n } => $"{n} bodies",
            _ => "Known",
        };

    public bool IsUnknownToSpansh => Spansh is { Known: false };

    /// <summary>
    /// Spansh lacks bodies: not on Spansh, no bodies, or fewer than EDSM says the system has. Worth scanning.
    /// </summary>
    public bool IsSpanshMissingBodies => EdVektor.Services.Systems.BodyKnowledge.SpanshLacks(Spansh, EdVektor.Services.Systems.BodyKnowledge.MostBodies(null, 0, Edsm, Spansh));

    /// <summary>Neither database has the system: nobody has uploaded it, maybe nobody has been there.</summary>
    public bool IsUnknownToBoth => IsUnknownToEdsm && IsUnknownToSpansh;
    public bool IsSpanshPending => IsLookedUp && routes.Lookup.SpanshOn && Spansh is null;

    // ---- Factions ----

    /// <summary>The system's factions coloured by how they stand with you (from Spansh's answer); empty until it answered.</summary>
    public IReadOnlyList<FactionChip> Factions => factions?.For(Spansh) ?? [];
    public bool HasFactions => Factions.Count > 0;
    public string FactionsTip => string.Join("\n", Factions.Select(f => f.Tip));

    // ---- You ----

    private SystemVisit? Visit => routes.Visit(Stop);
    public bool IsVisited => Visit is not null;

    public string VisitText => Visit switch
    {
        null => "New to you",
        { Count: 1, Last: var l } => "Once · " + l.ToLocalTime().ToString("yyyy-MM-dd", Inv),
        { Count: var n, Last: var l } => $"{n}× · last " + l.ToLocalTime().ToString("yyyy-MM-dd", Inv),
    };

    public void Refresh()
    {
        foreach (var name in new[]
                 {
                     nameof(Edsm), nameof(Spansh), nameof(EdsmText), nameof(IsUnknownToEdsm), nameof(IsKnownToEdsm), nameof(IsEdsmPending),
                     nameof(DiscovererText), nameof(DiscoveredDateText), nameof(IsYou), nameof(SpanshText), nameof(IsUnknownToSpansh),
                     nameof(IsSpanshPending), nameof(IsUnknownToBoth),
                     nameof(IsEdsmMissingBodies), nameof(IsSpanshMissingBodies), nameof(IsOtherPlayer),
                     nameof(Factions), nameof(HasFactions), nameof(FactionsTip),
                 })
            OnPropertyChanged(name);
    }

    /// <summary>The journal's star class in words.</summary>
    internal static string StarName(string? c) => c switch
    {
        null or "" => "",
        "N" => "Neutron star",
        "H" => "Black hole",
        "SupermassiveBlackHole" => "Supermassive black hole",
        "TTS" => "T Tauri",
        "AeBe" => "Herbig Ae/Be",
        "MS" or "S" => c + " type",
        "C" or "CN" or "CJ" or "CH" or "CHd" or "CS" => "Carbon star",
        "L" or "T" or "Y" => c + " brown dwarf",
        _ when c[0] == 'D' => "White dwarf (" + c + ")",
        _ when c[0] == 'W' => "Wolf-Rayet (" + c + ")",
        _ when c.Contains('_') => c[0] + " " + Giant(c),
        _ => c + " star",
    };

    private static string Giant(string c) => c.Contains("SuperGiant") ? "supergiant" : "giant";
}

/// <summary>One station of a trade stop: where to dock, and what to sell and buy there.</summary>
public sealed class TradeStationRow(string station, IReadOnlyList<TradeAction> actions)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public string Station { get; } = station;
    public bool HasStation => Station.Length > 0;
    public string SellText { get; } = Text(actions, TradeKind.Sell);
    public string BuyText { get; } = Text(actions, TradeKind.Buy);
    public bool HasSell => SellText.Length > 0;
    public bool HasBuy => BuyText.Length > 0;

    /// <summary>Consecutive actions at the same station make one row; a station visited again later gets another.</summary>
    public static IReadOnlyList<TradeStationRow> Of(IReadOnlyList<TradeAction>? trade)
    {
        var rows = new List<TradeStationRow>();
        if (trade is not { Count: > 0 }) return rows;
        var at = 0;
        for (var i = 1; i <= trade.Count; i++)
        {
            if (i < trade.Count && string.Equals(trade[i].Station ?? "", trade[at].Station ?? "", StringComparison.OrdinalIgnoreCase)) continue;
            rows.Add(new TradeStationRow(trade[at].Station ?? "", [.. trade.Skip(at).Take(i - at)]));
            at = i;
        }
        return rows;
    }

    private static string Text(IReadOnlyList<TradeAction> actions, TradeKind kind)
    {
        var items = actions.Where(a => a.Kind == kind).ToList();
        return items.Count == 0 ? "" : (kind == TradeKind.Buy ? "BUY " : "SELL ") + string.Join(", ", items.Select(a =>
            (a.Amount is { } n ? n.ToString("#,0", Inv) + " t " : "") + a.Commodity));
    }
}
