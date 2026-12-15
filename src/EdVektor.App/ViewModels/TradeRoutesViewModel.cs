using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Market;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Economy › Market › Trade suggestions (and the planner it feeds): where to buy a load and where to sell it, around you. Worked out in the background
/// from every market the app has kept (yours, the EDDN feed's while it is on, Spansh's answers), so it needs no
/// connection and gets better while the feed runs. Each trade says how old its prices are. The choices are saved.
/// </summary>
public sealed class TradeRoutesViewModel : ObservableObject
{
    private const string StateFile = "market-routes.json";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly MarketService _market;
    private readonly Connections? _connections;
    private readonly DispatcherTimer _refresh;
    private string _area;
    private string _maxHop;
    private string _cargo;
    private string _capital;
    private string _hops;
    private bool _largePad;
    private bool _carriers;
    private bool _mostProfit;
    private PriceAge _age;
    private bool _isPlanning;
    private DateTimeOffset? _plannedAt;
    private string? _plannedFrom;
    private int _plan;
    private int _markets;

    private readonly RouteService? _routes;
    private readonly Action? _showRoute;
    private IReadOnlyList<TradeHop> _route = [];

    public TradeRoutesViewModel(MarketService market, Connections? connections = null, RouteService? routes = null, Action? showRoute = null,
        RunPlannerViewModel? run = null)
    {
        Run = run ?? new RunPlannerViewModel(market, connections, routes, showRoute);
        _market = market;
        _connections = connections;
        _routes = routes;
        _showRoute = showRoute;
        var saved = SavedState.Load<Saved>(StateFile);
        _area = saved?.Area ?? "40";
        _maxHop = saved?.MaxHop ?? "20";
        _cargo = saved?.Cargo ?? "";
        _capital = saved?.Capital ?? "";
        _hops = saved?.Hops ?? "4";
        _largePad = saved?.LargePad ?? false;
        _carriers = saved?.Carriers ?? false;
        _mostProfit = saved?.MostProfit ?? false;
        _age = saved?.Age ?? PriceAge.Week;
        Ages =
        [
            new("Any age", () => Age == PriceAge.Any, () => Age = PriceAge.Any),
            new("1 day", () => Age == PriceAge.Day, () => Age = PriceAge.Day),
            new("1 week", () => Age == PriceAge.Week, () => Age = PriceAge.Week),
            new("1 month", () => Age == PriceAge.Month, () => Age = PriceAge.Month),
        ];
        Focuses =
        [
            new("Near me", () => !MostProfit, () => MostProfit = false),
            new("Most profit", () => MostProfit, () => MostProfit = true),
        ];
        Origins = HomeChoices.For(market);
        PlanCommand = new RelayCommand(() => _ = PlanAsync());
        SendRouteCommand = new RelayCommand(() => Send(_route, "Market trade route", loop: false));
        AddRouteCommand = new RelayCommand(() => { foreach (var h in _route) Run.AddHop(h); Added(); });
        FindLoadCommand = new RelayCommand(() =>
        {
            if (_route.Count == 0)
            {
                AppToast.Show(RouteNote.Length > 0 ? RouteNote : "No load found here. See Trade suggestions for why");
                return;
            }
            Run.AddHop(_route[0]);
            Added();
        });
        StartPlanCommand = new RelayCommand(() =>
        {
            if (_route.Count == 0) return;
            Run.AddHop(_route[0]);
            Added();
            OpenPlanner?.Invoke();
        });

        // New prices from the feed are worked in every minute, and the ages move on.
        _refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _refresh.Tick += (_, _) =>
        {
            if (FeedOn && !_isPlanning) _ = PlanAsync();
            OnPropertyChanged(nameof(PlannedText));
        };
        _refresh.Start();
        if (_connections is not null) _connections.Changed += () => OnPropertyChanged(nameof(FeedOn));
        market.Changed += OnMarketChanged;
        market.HomeChanged += () =>
        {
            OnPropertyChanged(nameof(FromTip));
            OnPropertyChanged(nameof(AroundText));
            OnPropertyChanged(nameof(HasNoPosition));
            _ = PlanAsync();
        };
        OnMarketChanged();
    }

    private sealed record Saved(string Area, string MaxHop, string Cargo, string Capital, string Hops, bool LargePad, bool Carriers, PriceAge Age,
        bool MostProfit = false);

    /// <summary>Tells you the trade went to the planner.</summary>
    private static void Added() => AppToast.Show("Route added to trade route planner");

    /// <summary>Adds the trade to the planner's run.</summary>
    private void Add(TradeHop h)
    {
        Run.AddHop(h);
        Added();
    }

    public IReadOnlyList<SegmentChoice> Ages { get; }
    public IReadOnlyList<SegmentChoice> Focuses { get; }
    public HomeChoices Origins { get; }
    public RelayCommand PlanCommand { get; }
    public RelayCommand SendRouteCommand { get; }
    public RelayCommand AddRouteCommand { get; }

    /// <summary>
    /// Starts a run with the route's first load (a commodity and where to sell it) and opens the planner, which works
    /// out the follow-up deals from there.
    /// </summary>
    public RelayCommand StartPlanCommand { get; }

    /// <summary>Trade route planner's quick start: the best load from where you work from goes in the planner.</summary>
    public RelayCommand FindLoadCommand { get; }

    /// <summary>Opens Market › Trade route planner (set by the page).</summary>
    public Action? OpenPlanner { get; set; }

    /// <summary>Your own run, at the top of the tab; the suggestions below can be added to it.</summary>
    public RunPlannerViewModel Run { get; }
    public bool CanSend => _routes is not null;

    /// <summary>
    /// Hands hops to Navigation › Current route: where each load is bought, then where it is sold (and the next one
    /// bought). A round trip is sent as a loop.
    /// </summary>
    private void Send(IReadOnlyList<TradeHop> hops, string source, bool loop)
    {
        if (hops.Count == 0) return;
        var visits = new List<(StoredMarket, IEnumerable<TradeAction>)>
        {
            (hops[0].From, [TradeRouteFeed.Action(TradeKind.Buy, hops[0].Symbol, hops[0].Tonnes, hops[0].From, hops[0].Buy)]),
        };
        for (var i = 0; i < hops.Count; i++)
        {
            var h = hops[i];
            var actions = new List<TradeAction> { TradeRouteFeed.Action(TradeKind.Sell, h.Symbol, h.Tonnes, h.To, h.Sell) };
            if (i + 1 < hops.Count && hops[i + 1].From.MarketId == h.To.MarketId)
                actions.Add(TradeRouteFeed.Action(TradeKind.Buy, hops[i + 1].Symbol, hops[i + 1].Tonnes, h.To, hops[i + 1].Buy));
            else if (i + 1 < hops.Count)
            {
                visits.Add((h.To, actions));
                visits.Add((hops[i + 1].From, [TradeRouteFeed.Action(TradeKind.Buy, hops[i + 1].Symbol, hops[i + 1].Tonnes, hops[i + 1].From, hops[i + 1].Buy)]));
                continue;
            }
            visits.Add((h.To, actions));
        }
        // A round trip ends where it began: the first stop sells the load back and buys the next one, so the loop
        // starts over there (Navigation drops the repeated stop).
        if (loop && hops[^1].To.MarketId == hops[0].From.MarketId && visits.Count > 1)
        {
            var last = visits[^1];
            visits[0] = (visits[0].Item1, last.Item2.Concat(visits[0].Item2).ToList());
            visits.RemoveAt(visits.Count - 1);
        }
        TradeRouteFeed.Send(_routes, _showRoute, source, TradeRouteFeed.Stops(visits, _market.Prices), loop, _market.Trade);
    }
    public ObservableCollection<TradeHopRow> Route { get; } = [];
    public ObservableCollection<TradeLoopRow> Loops { get; } = [];
    public ObservableCollection<TradeHopRow> Best { get; } = [];

    public string Area { get => _area; set { if (Set(ref _area, value ?? "")) Changed(); } }
    public string MaxHop { get => _maxHop; set { if (Set(ref _maxHop, value ?? "")) Changed(); } }
    public string Cargo { get => _cargo; set { if (Set(ref _cargo, value ?? "")) Changed(); } }
    public string Capital { get => _capital; set { if (Set(ref _capital, value ?? "")) Changed(); } }
    public string Hops { get => _hops; set { if (Set(ref _hops, value ?? "")) Changed(); } }
    public bool LargePad { get => _largePad; set { if (Set(ref _largePad, value)) Changed(); } }
    public bool Carriers { get => _carriers; set { if (Set(ref _carriers, value)) Changed(); } }

    /// <summary>Most profit per load first; otherwise close trades first (credits for the time it takes).</summary>
    public bool MostProfit
    {
        get => _mostProfit;
        set
        {
            if (!Set(ref _mostProfit, value)) return;
            foreach (var f in Focuses) f.Refresh();
            Changed();
        }
    }

    public PriceAge Age
    {
        get => _age;
        set
        {
            if (!Set(ref _age, value)) return;
            foreach (var a in Ages) a.Refresh();
            Changed();
        }
    }

    public bool IsLoading => !_market.IsReady;
    public bool IsReady => _market.IsReady;
    public bool IsPlanning => _isPlanning;
    public bool FeedOn => _connections?.Config.EddnListening == true;

    /// <summary>The hold size from the ship, shown when the field is left empty.</summary>
    public string CargoHint => _market.Trade.CargoCapacity is { } c and > 0 ? $"{c:#,0} (your ship)" : "Tonnes";

    public string PlannedText => _plannedAt is { } t
        ? $"{_markets:#,0} {(_markets == 1 ? "market" : "markets")} in the area · worked out {Format.Ago(t)}" + (_plannedFrom is { } f ? $" from {f}" : "")
        : "";

    public bool HasNoPosition => _market.IsReady && _market.PlanOrigin is null;

    /// <summary>The distance column's title; its tip says from where.</summary>
    public string FromHeader => "Distance";
    public string FromTip => _market.UsesHome ? "From your home station to where the trade starts" : "From you to where the trade starts";
    public string AroundText => _market.UsesHome ? $"Trades around your home station, {_market.Home!.Station}, from every price the app has kept."
        : "Trades around you from every price the app has kept.";
    public bool HasNoCargo => _market.IsReady && CargoTonnes() <= 0;
    public bool HasRoute => Route.Count > 0;
    public bool HasLoops => Loops.Count > 0;
    public bool HasBest => Best.Count > 0;
    public bool HasNothing => _plannedAt is not null && !_isPlanning && Best.Count == 0 && !HasNoCargo;

    /// <summary>What stops the search when it finds nothing: too few markets, old prices, filters or the hop.</summary>
    public string WhyNothing { get; private set; } = "";

    private string Why(TradePlan plan, TradeQuery q)
    {
        var area = q.AreaLy > 0 ? $"within {Ly(q.AreaLy)}" : "the app knows of";
        var parts = new List<string>
        {
            plan.Markets switch
            {
                0 => $"No market {area} has prices the app can use.",
                1 => $"Only one market {area} has prices the app can use: a trade needs two.",
                _ => $"{plan.Markets:#,0} markets {area} have prices, but nothing bought at one sells at a profit at another"
                     + (q.MaxHopLy > 0 ? $" within a {Ly(q.MaxHopLy)} hop." : "."),
            },
        };
        if (plan.TooOld > 0) parts.Add($"{plan.TooOld:#,0} more {(plan.TooOld == 1 ? "has" : "have")} prices older than the age you allow: try a longer age or Any age.");
        if (plan.Filtered > 0) parts.Add($"{plan.Filtered:#,0} {(plan.Filtered == 1 ? "is" : "are")} left out by Large pad only or Fleet carriers.");
        if (plan.Markets + plan.TooOld < 5)
            parts.Add(FeedOn ? "The EDDN feed is on: give it a while, or open markets in the game." : "Turn on the EDDN feed (Systems › Connections) to learn far more markets, or open markets in the game.");
        if (q.MaxHopLy > 0 && plan.Markets >= 2) parts.Add("A longer hop or a larger area may help.");
        return string.Join(" ", parts);
    }
    public string RouteTitle { get; private set; } = "";
    public string RouteTotalText { get; private set; } = "";
    public string RouteNote { get; private set; } = "";
    public bool HasNoLoopHere { get; private set; }
    public string NoLoopHereText { get; private set; } = "";
    public bool HasRouteNote => RouteNote.Length > 0;

    private void Changed()
    {
        SavedState.Save(StateFile, new Saved(_area, _maxHop, _cargo, _capital, _hops, _largePad, _carriers, _age, _mostProfit));
        OnPropertyChanged(nameof(HasNoCargo));
        _ = PlanAsync();
    }

    private void OnMarketChanged()
    {
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(CargoHint));
        OnPropertyChanged(nameof(HasNoPosition));
        OnPropertyChanged(nameof(HasNoCargo));
        // Only a move or a new ship changes the answer; prices come in on the timer.
        var key = (_market.Trade.System, _market.Trade.DockedMarketId, _market.Trade.CargoCapacity);
        if (_market.IsReady && key != _lastKey)
        {
            _lastKey = key;
            _ = PlanAsync();
        }
    }

    private (string?, long?, long?) _lastKey;

    private long CargoTonnes() =>
        long.TryParse(_cargo, NumberStyles.Integer, Inv, out var c) && c > 0 ? c : _market.Trade.CargoCapacity ?? 0;

    private TradeQuery Query()
    {
        static double Ly(string s) => double.TryParse(s, NumberStyles.Float, Inv, out var d) && d > 0 ? d : 0;
        var capital = long.TryParse(_capital.Replace(",", "").Replace(" ", ""), NumberStyles.Integer, Inv, out var k) && k > 0 ? k : 0;
        var hops = int.TryParse(_hops, NumberStyles.Integer, Inv, out var h) ? Math.Clamp(h, 1, 10) : 4;
        TimeSpan? age = _age switch { PriceAge.Day => TimeSpan.FromDays(1), PriceAge.Week => TimeSpan.FromDays(7), PriceAge.Month => TimeSpan.FromDays(31), _ => null };
        // From home the route starts at the home station; from here at the station you are docked at (or the nearest).
        var start = _market.UsesHome ? _market.Home!.MarketId : _market.Trade.DockedMarketId;
        return new TradeQuery(_market.PlanOrigin, Ly(_area), Ly(_maxHop), CargoTonnes(), capital, _largePad, _carriers, age,
            start, hops, NearFirst: !_mostProfit);
    }

    /// <summary>Works the trades out from the kept prices, in the background.</summary>
    public async Task PlanAsync()
    {
        if (!_market.IsReady) return;
        var run = ++_plan;
        var q = Query();
        _isPlanning = true;
        OnPropertyChanged(nameof(IsPlanning));
        if (_connections is not null && !_connections.PricesLoaded.IsCompleted) await _connections.PricesLoaded;
        var book = _market.Prices;
        var plan = q.Origin is null ? new TradePlan([], [], [], 0) : await Task.Run(() => book.PlanTrades(q));
        if (run != _plan) return;
        using var busy = Perf.Activity("Market Trade suggestions: show results");
        _isPlanning = false;
        _markets = plan.Markets;
        WhyNothing = plan.Best.Count == 0 ? Why(plan, q) : "";
        _plannedAt = DateTimeOffset.UtcNow;
        _plannedFrom = _market.UsesHome ? _market.Home!.Station : _market.Trade.System;

        _route = plan.Route;
        Route.Clear();
        for (var i = 0; i < plan.Route.Count; i++)
        {
            var h = plan.Route[i];
            Route.Add(new TradeHopRow(h, i + 1) { AddCommand = new RelayCommand(() => Add(h)) });
        }
        var startId = q.StartMarket;
        var startName = startId is { } sid ? _market.Prices.Get(sid)?.Station ?? (_market.UsesHome ? _market.Home!.Station : _market.Trade.DockedStation) : null;
        RouteTitle = startName is not null ? $"Suggested full route from {startName}"
            : plan.Route.Count > 0 ? $"Suggested full route from {plan.Route[0].From.Station} (nearest market)"
            : "Suggested full route from here";
        // Docked (or home): say so when no round trip begins at that station.
        HasNoLoopHere = startId is { } here && !plan.Loops.Any(l => l.Out.From.MarketId == here || l.Back.From.MarketId == here);
        NoLoopHereText = _market.UsesHome ? "No good round trips from your home station found" : "No good round trips from current station found";
        // Docked (or home) the route must start at that station: say why there is none.
        RouteNote = plan.Route.Count > 0 || startId is null || q.Origin is null ? ""
            : _market.Prices.Get(startId.Value) is null ? $"No prices for {startName} yet. Open its commodity market in the game to get a route from there."
            : $"Nothing bought at {startName} sells at a profit within reach. Try a longer hop or older prices.";
        RouteTotalText = plan.Route.Count > 0
            ? $"{plan.Route.Count} {(plan.Route.Count == 1 ? "stop" : "stops")} · +{Format.Credits(plan.Route.Sum(h => h.Profit))} · {plan.Route.Sum(h => h.HopLy).ToString("0.#", Inv)} ly"
            : "";
        Loops.Clear();
        foreach (var l in plan.Loops)
            Loops.Add(new TradeLoopRow(l)
            {
                SendCommand = new RelayCommand(() => Send([l.Out, l.Back], $"Market round trip {l.Out.From.Station} – {l.Out.To.Station}", loop: true)),
                AddCommand = new RelayCommand(() => { Run.AddHop(l.Out); Run.AddHop(l.Back); Added(); }),
            });
        Best.Clear();
        foreach (var t in plan.Best) Best.Add(new TradeHopRow(t, 0) { AddCommand = new RelayCommand(() => Add(t)) });

        foreach (var n in new[] { nameof(IsPlanning), nameof(PlannedText), nameof(HasRoute), nameof(HasLoops), nameof(HasBest), nameof(HasNothing), nameof(WhyNothing),
                     nameof(RouteTitle), nameof(RouteTotalText), nameof(RouteNote), nameof(HasRouteNote), nameof(HasNoLoopHere), nameof(NoLoopHereText) })
            OnPropertyChanged(n);
    }

    internal static string Ly(double? d) => d is { } v ? v.ToString(v < 100 ? "0.0" : "#,0", Inv) + " ly" : "?";

    internal static string AgeTip(StoredMarket m) => (m.Source switch
    {
        PriceSource.Own => "Your own look at the market",
        PriceSource.Eddn => "From the EDDN feed",
        _ => "From Spansh",
    }) + (m.Updated == DateTimeOffset.MinValue ? "" : ", " + m.Updated.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv));
}

/// <summary>A trade: buy here, sell there.</summary>
public sealed class TradeHopRow
{
    public TradeHopRow(TradeHop t, int step)
    {
        StepText = step > 0 ? step.ToString(CultureInfo.InvariantCulture) : "";
        From = t.From.Station;
        FromSystem = t.From.System;
        To = t.To.Station;
        ToSystem = t.To.System;
        FromCarrier = t.From.IsFleetCarrier;
        ToCarrier = t.To.IsFleetCarrier;
        FromPad = t.From.Pad?.ToString() ?? "?";
        ToPad = t.To.Pad?.ToString() ?? "?";
        Commodity = CommodityCatalog.NameOf(t.Symbol);
        TonnesText = t.Tonnes.ToString("#,0", CultureInfo.InvariantCulture) + " t";
        BuyText = Format.Credits(t.Buy);
        SellText = Format.Credits(t.Sell);
        PerTonneText = "+" + Format.Credits(t.ProfitPerTonne);
        ProfitText = "+" + Format.Credits(t.Profit);
        PerMinuteText = "+" + Format.Credits((long)PriceBook.PerMinute(t));
        HopText = TradeRoutesViewModel.Ly(t.HopLy);
        FromYouText = TradeRoutesViewModel.Ly(t.FromLy);
        var older = t.From.Updated <= t.To.Updated ? t.From : t.To;
        Updated = older.Updated;
        AgeText = Updated == DateTimeOffset.MinValue ? "unknown" : Format.Ago(Updated);
        AgeTip = $"Buying: {TradeRoutesViewModel.AgeTip(t.From)}\nSelling: {TradeRoutesViewModel.AgeTip(t.To)}";
        Tip = $"Buy {t.Tonnes:#,0} t {Commodity} at {From} ({FromSystem}) for {BuyText} each,\nsell at {To} ({ToSystem}) for {SellText} each.";
    }

    public string StepText { get; }
    public RelayCommand? AddCommand { get; init; }
    public string From { get; }
    public string FromSystem { get; }
    public string To { get; }
    public string ToSystem { get; }
    public bool FromCarrier { get; }
    public bool ToCarrier { get; }
    public string FromPad { get; }
    public string ToPad { get; }
    public string Commodity { get; }
    public string TonnesText { get; }
    public string BuyText { get; }
    public string SellText { get; }
    public string PerTonneText { get; }
    /// <summary>Credits a minute, getting to the seller included: what "Near me" ranks by.</summary>
    public string PerMinuteText { get; }
    public string ProfitText { get; }
    public string HopText { get; }
    public string FromYouText { get; }
    public DateTimeOffset Updated { get; }
    public string AgeText { get; }
    public string AgeTip { get; }
    public string Tip { get; }
    public bool IsOld => DateTimeOffset.UtcNow - Updated > TimeSpan.FromDays(1);
    public bool IsStale => DateTimeOffset.UtcNow - Updated > TimeSpan.FromDays(7);
}

/// <summary>A round trip: a load there, another back.</summary>
public sealed class TradeLoopRow(TradeLoop l)
{
    public TradeHopRow Out { get; } = new(l.Out, 0);
    public RelayCommand? SendCommand { get; init; }
    public RelayCommand? AddCommand { get; init; }
    public TradeHopRow Back { get; } = new(l.Back, 0);
    public string ProfitText { get; } = "+" + Format.Credits(l.Profit);
    public string PerMinuteText { get; } = "+" + Format.Credits((long)(l.Profit / (PriceBook.TradeMinutes(l.Out.HopLy, l.Out.FromLy) + PriceBook.TradeMinutes(l.Back.HopLy))));
    public string FromSystem => Out.FromSystem;
    public string AgeText => Out.Updated <= Back.Updated ? Out.AgeText : Back.AgeText;
    public bool IsOld => Out.IsOld || Back.IsOld;
    public bool IsStale => Out.IsStale || Back.IsStale;
    public string AgeTip => Out.AgeTip + "\n" + Back.AgeTip.Replace("Buying", "Buying back").Replace("Selling", "Selling back");
}
