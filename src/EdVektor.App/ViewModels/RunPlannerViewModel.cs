using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Market;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Economy › Market › Run planner: the orders you pinned on Station, Find commodity and Deals &amp; alerts, made into a
/// run. A pinned purchase gets the best buyer near it, a pinned sale gets a seller near it (or what is aboard), and
/// the stops follow the order of the pins (a station may come again). Worked out in the background from the price
/// book (your markets, the EDDN feed, Spansh's answers), so the run follows the latest prices. Choices are saved.
/// </summary>
public sealed class RunPlannerViewModel : ObservableObject
{
    private const string StateFile = "market-run.json";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly MarketService _market;
    private readonly Connections? _connections;
    private readonly DispatcherTimer _refresh;
    private string _searchLy;
    private string _cargo;
    private bool _cheapest;
    private bool _useHold;
    private bool _largePad;
    private bool _carriers;
    private PriceAge _age;
    private bool _isPlanning;
    private DateTimeOffset? _plannedAt;
    private int _run;
    private (string?, long?, DateTimeOffset?, long?) _lastKey;

    private readonly RouteService? _routes;
    private readonly Action? _showRoute;
    private bool _loop;

    public RunPlannerViewModel(MarketService market, Connections? connections = null, RouteService? routes = null, Action? showRoute = null)
    {
        _market = market;
        _connections = connections;
        _routes = routes;
        _showRoute = showRoute;
        var saved = SavedState.Load<Saved>(StateFile);
        _searchLy = saved?.SearchLy ?? "50";
        _cargo = saved?.Cargo ?? "";
        _cheapest = saved?.Cheapest ?? false;
        _useHold = saved?.UseHold ?? true;
        _largePad = saved?.LargePad ?? false;
        _carriers = saved?.Carriers ?? false;
        _age = saved?.Age ?? PriceAge.Week;
        _loop = saved?.Loop ?? false;
        Ages =
        [
            new("Any age", () => Age == PriceAge.Any, () => Age = PriceAge.Any),
            new("1 day", () => Age == PriceAge.Day, () => Age = PriceAge.Day),
            new("1 week", () => Age == PriceAge.Week, () => Age = PriceAge.Week),
            new("1 month", () => Age == PriceAge.Month, () => Age = PriceAge.Month),
        ];
        SellerModes =
        [
            new("Nearest seller", () => !Cheapest, () => Cheapest = false),
            new("Cheapest seller", () => Cheapest, () => Cheapest = true),
        ];
        ClearPinsCommand = new RelayCommand(() => _market.SetPins([]));
        PlanCommand = new RelayCommand(() => _ = PlanAsync());
        SendCommand = new RelayCommand(Send);
        Origins = HomeChoices.For(market);

        // New prices from the feed are worked in every minute, and the ages move on.
        _refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _refresh.Tick += (_, _) =>
        {
            if (FeedOn && !_isPlanning && _market.Pins.Count > 0) _ = PlanAsync();
            OnPropertyChanged(nameof(PlannedText));
        };
        _refresh.Start();
        if (_connections is not null) _connections.Changed += () => OnPropertyChanged(nameof(FeedOn));
        market.PinsChanged += () => _ = PlanAsync();
        market.HomeChanged += () => _ = PlanAsync();
        market.Changed += OnMarketChanged;
        OnMarketChanged();
    }

    private sealed record Saved(string SearchLy, string Cargo, bool Cheapest, bool UseHold, bool LargePad, bool Carriers, PriceAge Age, bool Loop = false);

    public RelayCommand SendCommand { get; }
    public bool CanSend => _routes is not null;

    /// <summary>Navigation repeats the run when the last stop is passed.</summary>
    public bool Loop { get => _loop; set { if (Set(ref _loop, value)) Changed(); } }

    /// <summary>Hands the run to Navigation › Current route, with what to buy and sell at each stop.</summary>
    private void Send()
    {
        var stops = TradeRouteFeed.Stops(Plan.Stops.Select(s => (s.Market,
            s.Sells.Select(a => TradeRouteFeed.Action(TradeKind.Sell, a.Symbol, a.Tonnes, s.Market, a.Price))
                .Concat(s.Buys.Select(a => TradeRouteFeed.Action(TradeKind.Buy, a.Symbol, a.Tonnes, s.Market, a.Price))))), _market.Prices);
        TradeRouteFeed.Send(_routes, _showRoute, "Market run planner", stops, _loop, _market.Trade);
    }

    public IReadOnlyList<SegmentChoice> Ages { get; }
    public IReadOnlyList<SegmentChoice> SellerModes { get; }

    /// <summary>Plan from where you are or from the home station.</summary>
    public HomeChoices Origins { get; }
    public RelayCommand ClearPinsCommand { get; }
    public RelayCommand PlanCommand { get; }
    public ObservableCollection<PinRow> PinRows { get; } = [];
    public ObservableCollection<RunStopRow> Stops { get; } = [];
    public ObservableCollection<string> Notes { get; } = [];

    public string SearchLy { get => _searchLy; set { if (Set(ref _searchLy, value ?? "")) Changed(); } }
    public string Cargo { get => _cargo; set { if (Set(ref _cargo, value ?? "")) Changed(); } }
    public bool UseHold { get => _useHold; set { if (Set(ref _useHold, value)) Changed(); } }
    public bool LargePad { get => _largePad; set { if (Set(ref _largePad, value)) Changed(); } }
    public bool Carriers { get => _carriers; set { if (Set(ref _carriers, value)) Changed(); } }

    public bool Cheapest
    {
        get => _cheapest;
        set
        {
            if (!Set(ref _cheapest, value)) return;
            foreach (var m in SellerModes) m.Refresh();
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
    public bool HasPins => PinRows.Count > 0;
    public bool HasNoPins => PinRows.Count == 0;
    public bool HasStops => Stops.Count > 0;
    public bool HasNotes => Notes.Count > 0;
    public bool HasNoRun => _plannedAt is not null && !_isPlanning && PinRows.Count > 0 && Stops.Count == 0;
    public string PinsTitle => $"Orders in the planner, in run order ({PinRows.Count} of {MarketService.MaxPins})";
    public string CargoHint => _market.Trade.CargoCapacity is { } c and > 0 ? $"{c:#,0} (your ship)" : "Tonnes";
    public string TotalText { get; private set; } = "";
    public string PlannedText => _plannedAt is { } t
        ? $"worked out {Format.Ago(t)}" + (_market.UsesHome ? $" from {_market.Home!.Station}" : _market.Trade.System is { } s ? $" from {s}" : "")
        : "";

    /// <summary>The run as it stands, for "Send to Navigation".</summary>
    public RunPlan Plan { get; private set; } = RunPlan.Empty;

    private void Changed()
    {
        SaveState();
        _ = PlanAsync();
    }

    private void SaveState() => SavedState.Save(StateFile, new Saved(_searchLy, _cargo, _cheapest, _useHold, _largePad, _carriers, _age, _loop));

    private void OnMarketChanged()
    {
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(CargoHint));
        var key = (_market.Trade.System, _market.Trade.DockedMarketId, _market.Trade.HoldTime, _market.Trade.CargoCapacity);
        if (_market.IsReady && key != _lastKey)
        {
            _lastKey = key;
            _ = PlanAsync();
        }
    }

    private long CargoTonnes() =>
        long.TryParse(_cargo, NumberStyles.Integer, Inv, out var c) && c > 0 ? c : _market.Trade.CargoCapacity is { } s and > 0 ? s : 100;

    private RunQuery Query()
    {
        var ly = double.TryParse(_searchLy, NumberStyles.Float, Inv, out var d) && d > 0 ? d : 50;
        TimeSpan? age = _age switch { PriceAge.Day => TimeSpan.FromDays(1), PriceAge.Week => TimeSpan.FromDays(7), PriceAge.Month => TimeSpan.FromDays(31), _ => null };
        var hold = (_market.Trade.Hold ?? [])
            .Select(h => (h.Symbol, Math.Max(0, h.Count - h.Stolen - h.MissionCount)))
            .Where(h => h.Item2 > 0 && h.Symbol != "drones").ToList();
        // Which pin each order is, so a stop added after a stop of the run goes in the right place among the pins.
        _orderPins = [.. _market.Pins.Select((p, i) => (p, i)).Where(x => x.p.InPlan).Select(x => x.i)];
        return new RunQuery([.. _market.Pins.Where(p => p.InPlan).Select(p => new RunOrder(p.MarketId, p.Symbol, p.SellHere))],
            _market.PlanOrigin, CargoTonnes(), hold, ly, _cheapest, _useHold, _carriers, _largePad, age);
    }

    private int[] _orderPins = [];

    /// <summary>Works the run out from the pins and the latest prices, in the background.</summary>
    public async Task PlanAsync()
    {
        if (!_market.IsReady) return;
        var run = ++_run;
        RebuildPins();
        var q = Query();
        _isPlanning = true;
        OnPropertyChanged(nameof(IsPlanning));
        if (_connections is not null && !_connections.PricesLoaded.IsCompleted) await _connections.PricesLoaded;
        var book = _market.Prices;
        var hop = double.TryParse(_searchLy, NumberStyles.Float, Inv, out var d) && d > 0 ? d : 50;
        var loop = _loop;
        // A loop comes back to where it starts: the home station when the run works from it, else the station you are
        // docked at, else its first stop.
        var fromHome = _market.UsesHome;
        long? home = _market.UsesHome ? _market.Home!.MarketId : _market.Trade.DockedMarketId;
        var (plan, follow, ways) = await Task.Run(() =>
        {
            var p = book.PlanRun(q);
            var count = p.Stops.Count;
            HomeDeal? closing = null;
            // A loop ends where it began with a load that pays: the best way back (a load from the last stop, or one more
            // stop to buy one) is put in the run. Ending only near the start does not count.
            var target = home ?? (count > 0 ? p.Stops[0].Market.MarketId : 0);
            if (loop && count > (home is null ? 1 : 0) && p.Stops[^1].Market.MarketId != target && p.Stops[^1].Buys.Count == 0)
            {
                var fq = new FollowUpQuery(p.Stops[^1].Market.MarketId, target, q.Cargo, hop, q.LargePadOnly, q.IncludeCarriers, q.MaxAge,
                    Limit: 5, NearHomeLy: Math.Max(20, hop / 2));
                closing = book.FollowUps(fq).Home.FirstOrDefault(h => h.Way != HomeWay.NearHome)
                    // Nothing close: look twice as far before giving up.
                    ?? book.FollowUps(fq with { MaxHopLy = hop * 2 }).Home.FirstOrDefault(h => h.Way != HomeWay.NearHome);
                if (closing is not null) p = book.CloseLoop(p, closing);
                else p = p with { Notes = [.. p.Notes, $"No load found within {TradeRoutesViewModel.Ly(hop * 2)} that sells at {book.Get(target)?.Station ?? p.Stops[0].Market.Station}; the way back is empty."] };
            }
            // Follow-up deals where the hold leaves empty: a load from here to another market, added as the next stop.
            var f = p.Stops.Select((s, i) => i >= count || s.Buys.Count > 0 ? []
                : book.FollowUps(new FollowUpQuery(s.Market.MarketId, null, q.Cargo, hop, q.LargePadOnly, q.IncludeCarriers, q.MaxAge)).Onward).ToList();
            var w = p.Stops.Select((_, i) => closing is null || i < count ? ""
                : closing.Way == HomeWay.Via && i == count ? "WAY BACK"
                : "BACK AT START").ToList();
            return (p, f, w);
        });
        if (run != _run) return;
        _isPlanning = false;
        _plannedAt = DateTimeOffset.UtcNow;
        Plan = plan;
        Stops.Clear();
        for (var i = 0; i < plan.Stops.Count; i++) {
            var next = plan.Stops[i].Next;
            Stops.Add(new RunStopRow(plan.Stops[i], i + 1, follow[i], h => AddHop(h, next), ways[i], fromHome));
        }
        Notes.Clear();
        foreach (var n in plan.Notes) Notes.Add(n);
        TotalText = plan.Stops.Count == 0 ? "" :
            $"{plan.Stops.Count} {(plan.Stops.Count == 1 ? "stop" : "stops")} · {(plan.Profit >= 0 ? "+" : "−")}{Format.Credits(Math.Abs(plan.Profit))} · {plan.DistanceLy.ToString("0.#", Inv)} ly";
        foreach (var n in new[] { nameof(IsPlanning), nameof(PlannedText), nameof(HasStops), nameof(HasNotes), nameof(HasNoRun), nameof(TotalText), nameof(Plan) })
            OnPropertyChanged(n);
    }

    /// <summary>
    /// Pins a load: buy it at one market, sell it at the other, at the end of the run or, with
    /// <paramref name="next"/> (from <see cref="RunStop.Next"/>), right after that stop. A market may come again.
    /// </summary>
    public void AddHop(TradeHop h, int next = -1)
    {
        var now = DateTimeOffset.UtcNow;
        var pins = _market.Pins.ToList();
        var at = next >= 0 && next < _orderPins.Length ? _orderPins[next] : pins.Count;
        var buy = new MarketPin(h.From.MarketId, h.From.Station, h.From.System, h.From.IsFleetCarrier, h.Symbol, false, h.Buy, h.Tonnes, now);
        var sell = new MarketPin(h.To.MarketId, h.To.Station, h.To.System, h.To.IsFleetCarrier, h.Symbol, true, h.Sell, h.Tonnes, now);
        // The same order twice in a row is one.
        var add = new List<MarketPin>();
        if (!(at > 0 && pins[at - 1].Same(buy.MarketId, buy.Symbol, false))) add.Add(buy);
        add.Add(sell);
        if (pins.Count + add.Count > MarketService.MaxPins)
        {
            AppToast.Show($"The planner is full ({MarketService.MaxPins} orders). Remove some first");
            return;
        }
        pins.InsertRange(at, add);
        _market.SetPins(pins);
    }

    private void RebuildPins()
    {
        PinRows.Clear();
        for (var i = 0; i < _market.Pins.Count; i++) PinRows.Add(new PinRow(_market.Pins[i], _market, i));
        foreach (var n in new[] { nameof(HasPins), nameof(HasNoPins), nameof(PinsTitle) }) OnPropertyChanged(n);
    }
}

/// <summary>A pinned order on the list, with its price now.</summary>
public sealed class PinRow
{
    private readonly MarketService _market;

    public PinRow(MarketPin pin, MarketService market, int index)
    {
        _market = market;
        Pin = pin;
        Commodity = CommodityCatalog.NameOf(pin.Symbol);
        WhatText = pin.SellHere ? "SELL" : "BUY";
        var m = market.Prices.Get(pin.MarketId);
        var row = m is not null && market.Prices.Known(pin.Symbol) is { } i ? m.Row(i) : null;
        var price = row is { } r ? (pin.SellHere ? r.Sell : r.Buy) : 0;
        var quantity = row is { } q ? (pin.SellHere ? q.Demand : q.Stock) : 0;
        PriceText = price > 0 ? Format.Credits(price) : "gone";
        IsGone = price <= 0 || quantity <= 0;
        QuantityText = quantity > 0 ? $"{quantity:#,0} t" : "";
        PriceTip = $"When pinned: {Format.Credits(pin.Price)}, {pin.Quantity:#,0} t" + (m is null ? "" : $"\nNow: {TradeRoutesViewModel.AgeTip(m)}");
        Updated = m?.Updated;
        AgeText = Updated is { } u && u != DateTimeOffset.MinValue ? Format.Ago(u) : "";
        _index = index;
        RemoveCommand = new RelayCommand(() => _market.RemovePinAt(_index));
        UpCommand = new RelayCommand(() => _market.MovePin(_index, -1));
        DownCommand = new RelayCommand(() => _market.MovePin(_index, 1));
        CanUp = index > 0;
        CanDown = index < market.Pins.Count - 1;
    }

    public MarketPin Pin { get; }
    public string Commodity { get; }
    public string Station => Pin.Station;
    public string System => Pin.System;
    public bool IsCarrier => Pin.IsCarrier;
    public bool IsSell => Pin.SellHere;
    public string WhatText { get; }
    public string PriceText { get; }
    public string PriceTip { get; }
    public string QuantityText { get; }
    public bool IsGone { get; }
    public DateTimeOffset? Updated { get; }
    public string AgeText { get; }
    public bool IsOld => Updated is { } u && DateTimeOffset.UtcNow - u > TimeSpan.FromDays(1);
    public RelayCommand RemoveCommand { get; }
    /// <summary>Earlier or later in the run (the run follows the order of the pins).</summary>
    public RelayCommand UpCommand { get; }
    public RelayCommand DownCommand { get; }
    public bool CanUp { get; }
    public bool CanDown { get; }
    private readonly int _index;

    /// <summary>In the run, or kept aside.</summary>
    public bool InPlan
    {
        get => Pin.InPlan;
        set
        {
            if (value == Pin.InPlan) return;
            _market.SetPins(_market.Pins.Select((p, i) => i == _index ? p with { InPlan = value } : p).ToList());
        }
    }
}

/// <summary>A stop on the run.</summary>
public sealed class RunStopRow
{
    public RunStopRow(RunStop s, int number, IReadOnlyList<TradeHop>? follow = null, Action<TradeHop>? add = null, string way = "", bool fromHome = false)
    {
        WayText = way;
        FollowUps = [.. (follow ?? []).Select(h => new FollowUpRow(h, add))];
        Stop = s;
        NumberText = number.ToString(CultureInfo.InvariantCulture);
        Station = s.Market.Station;
        System = s.Market.System;
        IsCarrier = s.Market.IsFleetCarrier;
        LegText = s.LegLy is { } ly ? $"{TradeRoutesViewModel.Ly(ly)} {(number == 1 ? fromHome ? "from home" : "from you" : "from the last stop")}" : "distance not known";
        PadText = s.Market.Pad is { } p ? $"{p} pad" : "pad not known";
        Updated = s.Market.Updated;
        AgeText = Updated == DateTimeOffset.MinValue ? "prices of unknown age" : "prices " + Format.Ago(Updated);
        AgeTip = TradeRoutesViewModel.AgeTip(s.Market);
        Lines = [.. s.Sells.Select(a => new RunLineRow(a, false)), .. s.Buys.Select(a => new RunLineRow(a, true))];
    }

    public RunStop Stop { get; }
    public string NumberText { get; }
    public string Station { get; }
    public string System { get; }
    public bool IsCarrier { get; }
    public string LegText { get; }
    public string PadText { get; }
    public DateTimeOffset Updated { get; }
    public string AgeText { get; }
    public string AgeTip { get; }
    public bool IsOld => DateTimeOffset.UtcNow - Updated > TimeSpan.FromDays(1);
    public bool IsStale => DateTimeOffset.UtcNow - Updated > TimeSpan.FromDays(7);
    public IReadOnlyList<RunLineRow> Lines { get; }
    public IReadOnlyList<FollowUpRow> FollowUps { get; }
    public bool HasFollowUps => FollowUps.Count > 0;
    /// <summary>WAY BACK or BACK AT START on the stops the planner added to bring a loop back; empty otherwise.</summary>
    public string WayText { get; }
    public bool IsWayHome => WayText.Length > 0;
}

/// <summary>
/// A follow-up deal at a stop: a load bought here that a market further on pays more for. Adding it adds that market
/// as a stop. Shown as the load and what it earns, then "Buy here, sell at X · 20.4 ly away".
/// </summary>
public sealed class FollowUpRow(TradeHop h, Action<TradeHop>? add)
{
    public string LoadText { get; } = $"{h.Tonnes:#,0} t";
    public string Commodity { get; } = CommodityCatalog.NameOf(h.Symbol);
    public string ProfitText { get; } = "+" + Format.Credits(h.Profit);
    public string Station { get; } = h.To.Station;
    public string System { get; } = h.To.System;
    public string Tail { get; } = $" · {TradeRoutesViewModel.Ly(h.HopLy)} away";
    public string Tip { get; } = $"Buy {h.Tonnes:#,0} t {CommodityCatalog.NameOf(h.Symbol)} here for {Format.Credits(h.Buy)} each,\nsell at {h.To.Station} ({h.To.System}) for {Format.Credits(h.Sell)} each.\n{TradeRoutesViewModel.AgeTip(h.To)}";
    public RelayCommand AddCommand { get; } = new(() => add?.Invoke(h));
}

/// <summary>Buy or sell one commodity at a stop.</summary>
public sealed class RunLineRow(RunAction a, bool buy)
{
    public bool IsBuy { get; } = buy;
    public bool IsSell => !IsBuy;
    public string WhatText { get; } = buy ? "BUY" : "SELL";
    public string Commodity { get; } = CommodityCatalog.NameOf(a.Symbol);
    public string TonnesText { get; } = $"{a.Tonnes:#,0} t";
    public string PriceText { get; } = "at " + Format.Credits(a.Price);
    public string TotalText { get; } = (buy ? "−" : "+") + Format.Credits(a.Total);
    public bool IsFound => !a.Pinned;
    public string FoundTip { get; } = a.Pinned ? "Your pinned order" : "Found by the planner (not pinned)";
}
