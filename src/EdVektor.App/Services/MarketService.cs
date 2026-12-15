using Avalonia.Threading;
using EdVektor.Journal;
using EdVektor.Services.Alerts;
using EdVektor.Services.Market;

namespace EdVektor.App.Services;

/// <summary>
/// Economy › Market: the market you last opened (Market.json), every market you have opened before (saved between
/// runs), the hold and your trades. The journal history, Market.json and Cargo.json are read in the background; new
/// lines are followed live. Lives on the UI thread; <see cref="Changed"/> is raised there.
/// </summary>
public sealed class MarketService : IDisposable
{
    private const string StateFile = "markets.json";
    private const string AlertsFile = "market-alerts.json";
    private const string PinsFile = "market-pins.json";
    private const string HomeFile = "market-home.json";

    /// <summary>Pins kept at most; their order is the order of the run.</summary>
    public const int MaxPins = 100;

    /// <summary>Fired alerts kept (newest first).</summary>
    public const int MaxHits = 100;

    /// <summary>Markets kept between runs (the newest look at each station).</summary>
    public const int MaxSaved = 100;

    private readonly JournalService _journal;
    private int _generation;
    private List<MarketSnapshot> _markets = [];
    private volatile Tuple<double, double, double>? _origin;
    private readonly List<AlertHit> _hits;

    public MarketService(JournalService journal, PriceBook? prices = null)
    {
        _journal = journal;
        Prices = prices ?? new PriceBook();
        Prices.MarketChanged += OnBookMarket;
        var alerts = SavedState.Load<SavedAlerts>(AlertsFile);
        _hits = alerts?.Hits ?? [];
        Alerts = new PriceAlerts(Prices, () => _origin is { } o ? (o.Item1, o.Item2, o.Item3) : null);
        Alerts.SetRules(alerts?.Rules ?? []);
        Alerts.Fired += hit => Dispatcher.UIThread.Post(() => OnAlert(hit));
        _pins = SavedState.Load<SavedPins>(PinsFile)?.Pins ?? [];
        var home = SavedState.Load<SavedHome>(HomeFile);
        Home = home?.Home;
        _fromHome = home?.FromHome ?? true;
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
    }

    /// <summary>
    /// A price alert was met (on the UI thread). The one place fired alerts go out: the Deals &amp; alerts page lists
    /// them, and voice and pop-ups are to listen here when they are built.
    /// </summary>
    public event Action<AlertHit>? AlertFired;

    /// <summary>The price alert rules; checked against every new price in the book.</summary>
    public PriceAlerts Alerts { get; }

    /// <summary>Alerts that fired, newest first (kept between runs).</summary>
    public IReadOnlyList<AlertHit> Hits => _hits;

    private readonly List<MarketPin> _pins;

    private sealed record SavedPins(List<MarketPin>? Pins);

    /// <summary>Orders pinned for the run planner, oldest first (kept between runs).</summary>
    public IReadOnlyList<MarketPin> Pins => _pins;

    /// <summary>A pin was added, removed or changed (on the UI thread).</summary>
    public event Action? PinsChanged;

    public bool IsPinned(long marketId, string symbol, bool sellHere) => _pins.Any(p => p.Same(marketId, symbol, sellHere));

    /// <summary>Pins the order, or takes the pin away when it is there. True when it is pinned afterwards.</summary>
    public bool TogglePin(MarketPin pin)
    {
        var had = _pins.FindIndex(p => p.Same(pin.MarketId, pin.Symbol, pin.SellHere));
        if (had >= 0) _pins.RemoveAt(had);
        else
        {
            if (_pins.Count >= MaxPins) _pins.RemoveAt(0);
            _pins.Add(pin);
        }
        SavePins();
        return had < 0;
    }

    public void RemovePinAt(int index)
    {
        if (index < 0 || index >= _pins.Count) return;
        _pins.RemoveAt(index);
        SavePins();
    }

    /// <summary>Moves a pin one place earlier (-1) or later (+1): the run follows the order of the pins.</summary>
    public void MovePin(int index, int by)
    {
        var to = index + by;
        if (index < 0 || index >= _pins.Count || to < 0 || to >= _pins.Count) return;
        (_pins[index], _pins[to]) = (_pins[to], _pins[index]);
        SavePins();
    }

    public void SetPins(IEnumerable<MarketPin> pins)
    {
        _pins.Clear();
        _pins.AddRange(pins.Take(MaxPins));
        SavePins();
    }

    private void SavePins()
    {
        SavedState.Save(PinsFile, new SavedPins([.. _pins]));
        Perf.Raise(PinsChanged, "Market PinsChanged");
    }

    private sealed record SavedHome(HomeStation? Home, bool FromHome = true);
    private bool _fromHome;

    /// <summary>Your home station: trade suggestions and the planner can work from it wherever you are (kept between runs).</summary>
    public HomeStation? Home { get; private set; }

    /// <summary>The home station or where you are: which the trade pages work from. Only counts when a home is set.</summary>
    public bool FromHome
    {
        get => _fromHome;
        set
        {
            if (_fromHome == value) return;
            _fromHome = value;
            SaveHome();
        }
    }

    /// <summary>True when the trade pages work from the home station now.</summary>
    public bool UsesHome => Home is not null && _fromHome;

    /// <summary>Where the trade pages work from: the home station's system when <see cref="UsesHome"/>, else where you are.</summary>
    public (double X, double Y, double Z)? PlanOrigin => UsesHome && Prices.PositionOf(Home!.System) is { } p ? p : Trade.Position;

    /// <summary>The home station was set, cleared or the choice to work from it changed (on the UI thread).</summary>
    public event Action? HomeChanged;

    public bool IsHome(long marketId) => Home?.MarketId == marketId;

    /// <summary>Makes the market the home station, or clears it with null.</summary>
    public void SetHome(HomeStation? home)
    {
        Home = home;
        if (home is not null) _fromHome = true;
        SaveHome();
    }

    private void SaveHome()
    {
        SavedState.Save(HomeFile, new SavedHome(Home, _fromHome));
        Perf.Raise(HomeChanged, "Market HomeChanged");
    }

    private sealed record SavedAlerts(List<PriceAlert>? Rules, List<AlertHit>? Hits);

    /// <summary>Replaces the alert rules and saves them.</summary>
    public void SetAlertRules(IEnumerable<PriceAlert> rules)
    {
        Alerts.SetRules(rules);
        SaveAlerts();
    }

    public void ClearHits()
    {
        _hits.Clear();
        SaveAlerts();
    }

    private void SaveAlerts() => SavedState.Save(AlertsFile, new SavedAlerts([.. Alerts.Rules], [.. _hits]));

    private void OnAlert(AlertHit hit)
    {
        _hits.Insert(0, hit);
        if (_hits.Count > MaxHits) _hits.RemoveRange(MaxHits, _hits.Count - MaxHits);
        SaveAlerts();
        AlertFired?.Invoke(hit);
    }

    private void KeepOrigin() => _origin = Trade.Position is { } p ? Tuple.Create(p.X, p.Y, p.Z) : null;

    /// <summary>The hold, a trade, a market or where you are docked changed (or the history was read).</summary>
    public event Action? Changed;

    /// <summary>False until the journal history has been read.</summary>
    public bool IsReady { get; private set; }

    public TradeTracker Trade { get; private set; } = new();

    /// <summary>Every market you have opened that the app has seen, newest first.</summary>
    public IReadOnlyList<MarketSnapshot> Markets => _markets;

    /// <summary>Every market seen: yours, the EDDN feed's and Spansh's.</summary>
    public PriceBook Prices { get; }

    /// <summary>
    /// The station you are docked at, from the feed or Spansh, when that is newer than your own look at it (or you have
    /// not opened its market). Null when not docked or nothing newer is known.
    /// </summary>
    public MarketSnapshot? DockedFromBook
    {
        get
        {
            if (Trade.DockedMarketId is not { } id || Prices.Get(id) is not { Source: not PriceSource.Own } m) return null;
            var own = _markets.FirstOrDefault(x => x.MarketId == id);
            return own is not null && own.Timestamp >= m.Updated ? null : ToSnapshot(m, Prices);
        }
    }

    /// <summary>A market from the book in the shape the pages show.</summary>
    public static MarketSnapshot ToSnapshot(StoredMarket m, PriceBook book) =>
        new(m.MarketId, m.Station, m.StationType ?? "", m.System, m.Updated, [.. m.Rows.Select(r =>
        {
            var symbol = book.SymbolOf(r.Commodity);
            var info = CommodityCatalog.BySymbol(symbol);
            return new MarketItem(symbol, info?.Name ?? CommodityCatalog.NameOf(symbol), info?.Category ?? "", r.Buy, r.Sell, r.Mean,
                r.Stock, r.Demand, r.StockBracket, r.DemandBracket, r.Stock > 0, r.Demand > 0, info?.Rare ?? false);
        })]);

    /// <summary>A newer look at the station you are docked at arrived (any thread).</summary>
    private void OnBookMarket(StoredMarket m)
    {
        if (m.Source == PriceSource.Own || m.MarketId != Trade.DockedMarketId) return;
        Dispatcher.UIThread.Post(() => Perf.Raise(Changed, "Market (price book)"));
    }

    /// <summary>The market you opened last.</summary>
    public MarketSnapshot? Latest => _markets.Count > 0 ? _markets[0] : null;

    private sealed record Saved(List<MarketSnapshot>? Markets);

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        IsReady = false;
        Perf.Raise(Changed, "Market");
        var folder = _journal.Folder;
        Task.Run(() =>
        {
            var tracker = new TradeTracker();
            JournalReplay.History(entries, TradeTracker.Events, tracker.Observe);
            if (CargoFile.Read(folder) is { } cargo) tracker.ApplyCargoFile(cargo.Items, cargo.Timestamp);
            var markets = SavedState.Load<Saved>(StateFile)?.Markets ?? [];
            var merged = Merge(markets, MarketFile.Read(folder), out var added);
            if (added) SavedState.Save(StateFile, new Saved(merged));
            // Your own markets and every system you have been to go into the price book too (for Find commodity).
            Prices.PutSystems(tracker.Positions);
            foreach (var m in merged) Prices.Put(m);
            // Every station you have docked at: services, economy and pads (for Services).
            foreach (var s in tracker.Stations.Values) Prices.PutStation(StationInfo.From(s, PriceSource.Own));
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                Trade = tracker;
                KeepOrigin();
                _markets = merged;
                IsReady = true;
                Perf.Raise(Changed, "Market");
            });
        });
    }

    private AlertService? _alerts;

    /// <summary>Lets the market warn when cargo is illegal where you are (System › Alerts › Market).</summary>
    public void UseAlerts(AlertService alerts) => _alerts = alerts;

    /// <summary>Warns when something aboard is banned in the system you are in, as far as the stations' lists say.</summary>
    private void CheckIllegalCargo()
    {
        if (_alerts is null || Trade.System is not { } system || Trade.Hold is not { Count: > 0 } hold) return;
        var aboard = hold.Select(h => (h.Symbol, (long)h.Count)).ToList();
        if (MarketAlerts.IllegalCargo(system, aboard, Prices.ProhibitedIn(system), _alerts.Settings.Wants, DateTimeOffset.Now) is { } alert)
            _alerts.Fire(alert);
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (!IsReady) return;
        // Arriving, docking or loading cargo: check the hold against what the system bans.
        if (entries.Any(e => e.Event is "FSDJump" or "CarrierJump" or "Location" or "Docked" or "MarketBuy" or "CollectCargo" or "MissionAccepted"))
            _checkIllegal = true;
        var changed = JournalReplay.Live(entries, TradeTracker.Events, Trade.Observe);
        if (changed && Trade.System is { } system && Trade.Position is { } pos) Prices.PutSystem(system, pos);
        if (changed) KeepOrigin();
        if (changed && Trade.DockedMarketId is { } docked && Trade.Stations.TryGetValue(docked, out var station))
            Prices.PutStation(StationInfo.From(station, PriceSource.Own));
        if (entries.Any(e => e.Event == "Market")) ReadMarketSoon(entries.Last(e => e.Event == "Market").Timestamp);
        if (entries.Any(e => e.Event == "Cargo")) ReadCargoSoon();
        if (changed) Perf.Raise(Changed, "Market");
        if (_checkIllegal && !entries.Any(e => e.Event == "Cargo"))
        {
            _checkIllegal = false;
            CheckIllegalCargo();
        }
    }

    private bool _checkIllegal;

    /// <summary>The game writes Market.json around the Market event: read it in the background, and again shortly if it is older.</summary>
    private void ReadMarketSoon(DateTimeOffset eventTime)
    {
        var folder = _journal.Folder;
        var generation = _generation;
        var markets = _markets;
        Task.Run(async () =>
        {
            MarketSnapshot? market = null;
            for (var attempt = 0; attempt < 5; attempt++)
            {
                market = MarketFile.Read(folder);
                if (market is not null && market.Timestamp >= eventTime.AddSeconds(-2)) break;
                await Task.Delay(400);
            }
            var merged = Merge(markets, market, out var added);
            if (!added) return;
            SavedState.Save(StateFile, new Saved(merged));
            Prices.Put(market!);
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                _markets = Merge(_markets, market, out _);
                Perf.Raise(Changed, "Market");
            });
        });
    }

    /// <summary>A Cargo event without the inventory means Cargo.json has it.</summary>
    private void ReadCargoSoon()
    {
        var folder = _journal.Folder;
        var generation = _generation;
        Task.Run(async () =>
        {
            await Task.Delay(250);
            if (CargoFile.Read(folder) is not { } cargo) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation || !IsReady) return;
                if (Trade.ApplyCargoFile(cargo.Items, cargo.Timestamp)) Perf.Raise(Changed, "Market");
                if (_checkIllegal)
                {
                    _checkIllegal = false;
                    CheckIllegalCargo();
                }
            });
        });
    }

    /// <summary><paramref name="markets"/> with <paramref name="market"/> first (replacing the same station's older look).</summary>
    internal static List<MarketSnapshot> Merge(IReadOnlyList<MarketSnapshot> markets, MarketSnapshot? market, out bool added)
    {
        added = false;
        var list = markets.ToList();
        if (market is null || market.Items.Count == 0) return list;
        var old = list.FirstOrDefault(m => m.MarketId == market.MarketId);
        if (old is not null && old.Timestamp >= market.Timestamp) return list;
        if (old is not null) list.Remove(old);
        list.Insert(0, market);
        list.Sort((a, b) => b.Timestamp.CompareTo(a.Timestamp));
        if (list.Count > MaxSaved) list.RemoveRange(MaxSaved, list.Count - MaxSaved);
        added = true;
        return list;
    }

    public void Dispose()
    {
        _journal.HistoryLoaded -= OnHistory;
        _journal.LiveEntries -= OnLive;
        Prices.MarketChanged -= OnBookMarket;
        Alerts.Dispose();
    }
}

/// <summary>
/// An order pinned for the run planner: buy <see cref="Symbol"/> at the station, or sell it there. Price and quantity
/// are what they were when pinned; the planner uses the book's latest.
/// </summary>
/// <param name="SellHere">True: the station buys it (you sell there). False: the station sells it (you buy there).</param>
public sealed record MarketPin(
    long MarketId, string Station, string System, bool IsCarrier, string Symbol, bool SellHere, long Price, long Quantity,
    DateTimeOffset Pinned, bool InPlan = true)
{
    public bool Same(long marketId, string symbol, bool sellHere) =>
        MarketId == marketId && SellHere == sellHere && string.Equals(Symbol, symbol, StringComparison.OrdinalIgnoreCase);
}

/// <summary>The station you trade from (Market › Station and Trade route planner).</summary>
public sealed record HomeStation(long MarketId, string Station, string System);
