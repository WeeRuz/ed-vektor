using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Market;
using EdVektor.Services.Spansh;

namespace EdVektor.App.ViewModels;

/// <summary>Which trades the log shows.</summary>
public enum TradeLogFilter { All, Bought, Sold }

/// <summary>
/// Economy › Market › Cargo: the hold and what you paid for it, where to sell it best (every market the app has kept:
/// yours, the EDDN feed's and Spansh's, each with its age) and every purchase and sale with its profit. The plan is
/// made again in the background when the hold, where you are or the prices change. The choices are saved between runs.
/// </summary>
public sealed class CargoViewModel : ObservableObject
{
    private const string StateFile = "market-cargo.json";

    /// <summary>Commodities asked of Spansh at most per press (one question each).</summary>
    public const int MaxSpanshAsks = 8;

    /// <summary>Trades listed at most (the totals count them all).</summary>
    public const int MaxLogRows = 300;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly MarketService _market;
    private readonly Connections? _connections;
    private readonly DispatcherTimer _refresh;
    private string _maxDistance;
    private bool _largePad;
    private bool _carriers;
    private PriceAge _age;
    private TradeLogFilter _logFilter;
    private bool _isPlanning;
    private bool _isAsking;
    private string _status = "";
    private bool _statusIsProblem;
    private DateTimeOffset? _plannedAt;
    private int _plan;
    private CancellationTokenSource? _cancel;
    private Dictionary<string, Offer?> _bestBuyer = [];

    public CargoViewModel(MarketService market, Connections? connections = null)
    {
        _market = market;
        _connections = connections;
        var saved = SavedState.Load<Saved>(StateFile);
        _maxDistance = saved?.MaxDistance ?? "50";
        _largePad = saved?.LargePad ?? false;
        _carriers = saved?.Carriers ?? true;
        _age = saved?.Age ?? PriceAge.Week;
        _logFilter = saved?.LogFilter ?? TradeLogFilter.All;
        Ages =
        [
            new("Any age", () => Age == PriceAge.Any, () => Age = PriceAge.Any),
            new("1 day", () => Age == PriceAge.Day, () => Age = PriceAge.Day),
            new("1 week", () => Age == PriceAge.Week, () => Age = PriceAge.Week),
            new("1 month", () => Age == PriceAge.Month, () => Age = PriceAge.Month),
        ];
        LogFilters =
        [
            new("All", () => LogFilter == TradeLogFilter.All, () => LogFilter = TradeLogFilter.All),
            new("Bought", () => LogFilter == TradeLogFilter.Bought, () => LogFilter = TradeLogFilter.Bought),
            new("Sold", () => LogFilter == TradeLogFilter.Sold, () => LogFilter = TradeLogFilter.Sold),
        ];
        PlanCommand = new RelayCommand(() => _ = PlanAsync());
        AskSpanshCommand = new RelayCommand(() => _ = AskSpanshAsync());
        CancelCommand = new RelayCommand(() => _cancel?.Cancel());

        // New prices from the feed are looked through every half minute, and the ages move on.
        _refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _refresh.Tick += (_, _) =>
        {
            if (FeedOn && HasSellable && !_isAsking) _ = PlanAsync();
            else foreach (var s in Stops) s.Tick();
            OnPropertyChanged(nameof(PlannedText));
        };
        _refresh.Start();
        if (_connections is not null) _connections.Changed += () => { OnPropertyChanged(nameof(FeedOn)); OnPropertyChanged(nameof(SpanshOff)); };
        market.Changed += Rebuild;
        Rebuild();
    }

    private sealed record Saved(string MaxDistance, bool LargePad, bool Carriers, PriceAge Age, TradeLogFilter LogFilter);

    public IReadOnlyList<SegmentChoice> Ages { get; }
    public IReadOnlyList<SegmentChoice> LogFilters { get; }
    public RelayCommand PlanCommand { get; }
    public RelayCommand AskSpanshCommand { get; }
    public RelayCommand CancelCommand { get; }

    public ObservableCollection<CargoRow> HoldRows { get; } = [];
    public ObservableCollection<SaleStopRow> Stops { get; } = [];
    public ObservableCollection<TradeRow> LogRows { get; } = [];

    public string MaxDistance { get => _maxDistance; set { if (Set(ref _maxDistance, value ?? "")) { Save(); _ = PlanAsync(); } } }
    public bool LargePad { get => _largePad; set { if (Set(ref _largePad, value)) { Save(); _ = PlanAsync(); } } }
    public bool Carriers { get => _carriers; set { if (Set(ref _carriers, value)) { Save(); _ = PlanAsync(); } } }

    public PriceAge Age
    {
        get => _age;
        set
        {
            if (!Set(ref _age, value)) return;
            foreach (var a in Ages) a.Refresh();
            Save();
            _ = PlanAsync();
        }
    }

    public TradeLogFilter LogFilter
    {
        get => _logFilter;
        set
        {
            if (!Set(ref _logFilter, value)) return;
            foreach (var f in LogFilters) f.Refresh();
            Save();
            RebuildLog();
        }
    }

    public bool IsLoading => !_market.IsReady;
    public bool IsReady => _market.IsReady;

    // ---- The hold ----

    public bool HasHold => HoldRows.Count > 0;
    public bool HasNoHold => _market.IsReady && HoldRows.Count == 0;
    public string HoldNoneText => _market.Trade.Hold is null
        ? "The journal has not listed your hold yet. It does when you load the game or buy something."
        : "Your hold is empty.";
    public string HoldTitle { get; private set; } = "";
    public string HoldValueText { get; private set; } = "";
    public string HoldProfitText { get; private set; } = "";
    public bool HoldProfitGood { get; private set; }
    public bool HoldProfitBad { get; private set; }
    public bool HasHoldProfit => HoldProfitText.Length > 0;
    public string HoldTimeText => _market.Trade.HoldTime is { } t ? $"Listed {Format.Ago(t)}" : "";

    // ---- Trading so far ----

    public string ProfitTodayText { get; private set; } = "";
    public string ProfitWeekText { get; private set; } = "";
    public string ProfitAllText { get; private set; } = "";
    public string TradesText { get; private set; } = "";
    public string SoldText { get; private set; } = "";
    public string BestSaleText { get; private set; } = "";
    public bool HasBestSale => BestSaleText.Length > 0;
    public bool HasTrades => _market.Trade.Trades.Count > 0;
    public bool HasNoTrades => _market.IsReady && !HasTrades;

    // ---- Where to sell ----

    public bool HasSellable { get; private set; }
    public bool HasStops => Stops.Count > 0;
    public bool HasNoStops => HasSellable && _plannedAt is not null && Stops.Count == 0 && !_isPlanning;
    public bool IsBusy => _isPlanning || _isAsking;
    public bool IsAsking => _isAsking;
    public bool CanAskSpansh => HasSellable && !_isAsking && !SpanshOff && _connections is not null;
    public string SellNoneText => _market.Trade.Hold is { Count: > 0 }
        ? "Nothing in your hold can be sold on a market: mission cargo, stolen goods and limpets are left out."
        : "Nothing to sell.";
    public string PlannedText => _plannedAt is { } t ? $"Planned {Format.Ago(t)} from {_market.Trade.System ?? "an unknown system"}" : "";
    public string Status { get => _status; private set { if (Set(ref _status, value)) OnPropertyChanged(nameof(HasStatus)); } }
    public bool StatusIsProblem { get => _statusIsProblem; private set => Set(ref _statusIsProblem, value); }
    public bool HasStatus => _status.Length > 0;
    public bool SpanshOff => _connections is { Config.SpanshLookups: false };
    public bool FeedOn => _connections?.Config.EddnListening == true;

    // ---- Trade log ----

    public bool HasLogRows => LogRows.Count > 0;
    public bool HasNoLogRows => HasTrades && LogRows.Count == 0;
    public string LogCountText { get; private set; } = "";

    private void Save() => SavedState.Save(StateFile, new Saved(_maxDistance, _largePad, _carriers, _age, _logFilter));

    /// <summary>The hold's commodities that can be sold on a market: not for a mission, not stolen, not limpets.</summary>
    internal static List<(string Symbol, long Tonnes)> Sellable(IReadOnlyList<CargoItem>? hold) =>
        hold is null ? [] :
        [.. hold.Where(i => i.Symbol != "drones")
            .Select(i => (i.Symbol, Tonnes: i.Count - i.Stolen - i.MissionCount))
            .Where(i => i.Tonnes > 0)];

    private void Rebuild()
    {
        var trade = _market.Trade;
        HasSellable = Sellable(trade.Hold).Count > 0;
        RebuildHold();
        RebuildSummary();
        RebuildLog();
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(HasSellable));
        OnPropertyChanged(nameof(CanAskSpansh));
        OnPropertyChanged(nameof(SellNoneText));
        OnPropertyChanged(nameof(HoldNoneText));
        OnPropertyChanged(nameof(HoldTimeText));
        if (_market.IsReady) _ = PlanAsync();
    }

    private void RebuildHold()
    {
        var trade = _market.Trade;
        HoldRows.Clear();
        foreach (var c in (trade.Hold ?? []).OrderByDescending(c => c.Count).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
            HoldRows.Add(new CargoRow(c, trade.AvgPaid(c.Symbol), _bestBuyer.GetValueOrDefault(c.Symbol)));
        var tonnes = HoldRows.Sum(r => r.Count);
        HoldTitle = trade.CargoCapacity is { } cap and > 0 ? $"{tonnes:#,0} / {cap:#,0} t" : $"{tonnes:#,0} t";
        var value = HoldRows.Sum(r => r.Value);
        HoldValueText = value > 0 ? $"Worth up to {Format.Credits(value)} at the best buyers" : "";
        var profits = HoldRows.Where(r => r.Profit is not null).ToList();
        if (profits.Count > 0)
        {
            var p = profits.Sum(r => r.Profit!.Value);
            HoldProfitText = (p >= 0 ? "Profit if sold there: +" : "Loss if sold there: −") + Format.Credits(Math.Abs(p));
            HoldProfitGood = p > 0;
            HoldProfitBad = p < 0;
        }
        else
        {
            HoldProfitText = "";
            HoldProfitGood = HoldProfitBad = false;
        }
        OnPropertyChanged(nameof(HasHold));
        OnPropertyChanged(nameof(HasNoHold));
        OnPropertyChanged(nameof(HoldTitle));
        OnPropertyChanged(nameof(HoldValueText));
        OnPropertyChanged(nameof(HoldProfitText));
        OnPropertyChanged(nameof(HoldProfitGood));
        OnPropertyChanged(nameof(HoldProfitBad));
        OnPropertyChanged(nameof(HasHoldProfit));
    }

    private void RebuildSummary()
    {
        var trades = _market.Trade.Trades;
        var now = DateTimeOffset.Now;
        var today = new DateTimeOffset(now.Date, now.Offset);
        var sales = trades.Where(t => t.Kind == TradeKind.Sell).ToList();
        ProfitTodayText = Signed(sales.Where(t => t.Timestamp >= today).Sum(t => t.Profit));
        ProfitWeekText = Signed(sales.Where(t => t.Timestamp >= now.AddDays(-7)).Sum(t => t.Profit));
        ProfitAllText = Signed(sales.Sum(t => t.Profit));
        var bought = trades.Count - sales.Count;
        TradesText = $"{bought:#,0} {(bought == 1 ? "purchase" : "purchases")} · {sales.Count:#,0} {(sales.Count == 1 ? "sale" : "sales")}";
        SoldText = sales.Count > 0 ? $"{sales.Sum(t => t.Count):#,0} t sold for {Format.Credits(sales.Sum(t => t.Total))}" : "";
        BestSaleText = sales.MaxBy(t => t.Profit) is { Profit: > 0 } best
            ? $"Best sale: {best.Count:#,0} t {best.Name} for +{Format.Credits(best.Profit)}" + (best.Station is { } s ? $" at {s}" : "")
            : "";
        foreach (var n in new[] { nameof(ProfitTodayText), nameof(ProfitWeekText), nameof(ProfitAllText), nameof(TradesText), nameof(SoldText),
                     nameof(BestSaleText), nameof(HasBestSale), nameof(HasTrades), nameof(HasNoTrades) })
            OnPropertyChanged(n);
    }

    private void RebuildLog()
    {
        var trades = _market.Trade.Trades;
        IEnumerable<Trade> shown = _logFilter switch
        {
            TradeLogFilter.Bought => trades.Where(t => t.Kind == TradeKind.Buy),
            TradeLogFilter.Sold => trades.Where(t => t.Kind == TradeKind.Sell),
            _ => trades,
        };
        var list = shown.Reverse().ToList();
        LogRows.Clear();
        foreach (var t in list.Take(MaxLogRows)) LogRows.Add(new TradeRow(t));
        LogCountText = list.Count > MaxLogRows ? $"Newest {MaxLogRows:#,0} of {list.Count:#,0}" : $"{list.Count:#,0} {(list.Count == 1 ? "trade" : "trades")}";
        OnPropertyChanged(nameof(HasLogRows));
        OnPropertyChanged(nameof(HasNoLogRows));
        OnPropertyChanged(nameof(LogCountText));
    }

    private SaleQuery Query()
    {
        var max = double.TryParse(_maxDistance, NumberStyles.Float, Inv, out var d) && d > 0 ? d : 0;
        TimeSpan? age = _age switch { PriceAge.Day => TimeSpan.FromDays(1), PriceAge.Week => TimeSpan.FromDays(7), PriceAge.Month => TimeSpan.FromDays(31), _ => null };
        return new SaleQuery(Sellable(_market.Trade.Hold), _market.Trade.Position, max, _largePad, _carriers, age);
    }

    /// <summary>Plans the sale from the kept prices, in the background.</summary>
    public async Task PlanAsync()
    {
        if (!_market.IsReady) return;
        var run = ++_plan;
        var q = Query();
        if (q.Hold.Count == 0)
        {
            Stops.Clear();
            _bestBuyer = [];
            _plannedAt = null;
            PlanChanged();
            return;
        }
        _isPlanning = true;
        OnPropertyChanged(nameof(IsBusy));
        if (_connections is not null && !_connections.PricesLoaded.IsCompleted) await _connections.PricesLoaded;
        var book = _market.Prices;
        var plan = await Task.Run(() => book.PlanSale(q));
        if (run != _plan) return;
        _isPlanning = false;
        var paid = q.Hold.ToDictionary(h => h.Symbol, h => _market.Trade.AvgPaid(h.Symbol));
        Stops.Clear();
        foreach (var s in plan.Stops) Stops.Add(new SaleStopRow(s, q.Hold.Count, paid));
        _bestBuyer = plan.Items.ToDictionary(i => i.Symbol, i => i.Buyers.FirstOrDefault());
        _plannedAt = DateTimeOffset.UtcNow;
        RebuildHold();
        PlanChanged();
    }

    private void PlanChanged()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(HasStops));
        OnPropertyChanged(nameof(HasNoStops));
        OnPropertyChanged(nameof(PlannedText));
    }

    /// <summary>Asks Spansh for the best buyers of each commodity in the hold, then plans again with what it knew.</summary>
    public async Task AskSpanshAsync()
    {
        if (_connections is null || SpanshOff || _isAsking) return;
        var q = Query();
        if (_market.Trade.System is not { } from)
        {
            Status = "Where you are is not known yet, so Spansh was not asked.";
            StatusIsProblem = true;
            return;
        }
        var asks = q.Hold.OrderByDescending(h => h.Tonnes).Take(MaxSpanshAsks).ToList();
        _cancel?.Cancel();
        _cancel = new CancellationTokenSource();
        SetAsking(true);
        StatusIsProblem = false;
        var answered = 0;
        var failed = 0;
        string? problem = null;
        try
        {
            for (var i = 0; i < asks.Count; i++)
            {
                Status = $"Asking Spansh about {CommodityCatalog.NameOf(asks[i].Symbol)} ({i + 1} of {asks.Count})…";
                try
                {
                    answered += await _connections.Stations.SearchAsync(
                        new OfferQuery(asks[i].Symbol, false, q.Origin, q.MaxDistanceLy, 1, q.LargePadOnly, q.IncludeCarriers, q.MaxAge),
                        from, nearestFirst: false, _cancel.Token);
                }
                catch (PlotException ex)
                {
                    failed++;
                    problem = ex.Message;
                }
            }
            Status = failed == asks.Count
                ? $"Spansh did not answer ({problem}). The plan uses the prices the app has kept."
                : $"Spansh answered with {answered:#,0} {(answered == 1 ? "market" : "markets")}"
                  + (failed > 0 ? $"; {failed} {(failed == 1 ? "question" : "questions")} went unanswered" : "")
                  + ". Newer prices from the feed are kept where there are any.";
            StatusIsProblem = failed > 0;
        }
        catch (OperationCanceledException)
        {
            Status = "Stopped. The plan uses the prices the app has kept.";
        }
        SetAsking(false);
        await PlanAsync();
    }

    private void SetAsking(bool on)
    {
        _isAsking = on;
        OnPropertyChanged(nameof(IsAsking));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanAskSpansh));
    }

    private static string Signed(long v) => v == 0 ? "0 CR" : (v > 0 ? "+" : "−") + Format.Credits(Math.Abs(v));
}

/// <summary>One commodity in the hold.</summary>
public sealed class CargoRow
{
    public CargoRow(CargoItem cargo, long? paid, Offer? best)
    {
        Name = cargo.Name;
        Count = cargo.Count;
        CountText = cargo.Count.ToString("#,0", CultureInfo.InvariantCulture) + " t";
        PaidText = paid is { } p and > 0 ? Format.Credits(p) : "—";
        PaidTip = paid is > 0 ? "What you paid per tonne on average" : "Not bought (mined, found or from a mission), so it counts as free";
        var sellable = cargo.Symbol == "drones" ? 0 : cargo.Count - cargo.Stolen - cargo.MissionCount;
        if (best is not null && sellable > 0)
        {
            var tonnes = Math.Min(sellable, best.Row.Demand);
            Value = tonnes * best.Row.Sell;
            BestText = Format.Credits(best.Row.Sell);
            WhereText = best.Market.Station;
            WhereTip = $"{best.Market.Station}, {best.Market.System}"
                + (best.DistanceLy is { } d ? $" · {d.ToString(d < 100 ? "0.0" : "#,0", CultureInfo.InvariantCulture)} ly" : "")
                + $" · demand {best.Row.Demand:#,0} t · prices {Format.Ago(best.Market.Updated)}";
            if (paid is { } pp and > 0)
            {
                Profit = (best.Row.Sell - pp) * tonnes;
                ProfitText = (Profit >= 0 ? "+" : "−") + Format.Credits(Math.Abs(Profit.Value));
            }
        }
        else
        {
            BestText = sellable > 0 ? "No buyer known" : "";
        }
        var notes = new List<string>();
        if (cargo.Symbol == "drones") notes.Add("limpets");
        if (cargo.MissionCount > 0) notes.Add($"{cargo.MissionCount:#,0} t for a mission");
        if (cargo.Stolen > 0) notes.Add($"{cargo.Stolen:#,0} t stolen");
        Note = string.Join(" · ", notes);
    }

    public string Name { get; }
    public long Count { get; }
    public long Value { get; }
    public long? Profit { get; }
    public string CountText { get; }
    public string PaidText { get; }
    public string PaidTip { get; }
    public string BestText { get; }
    public string WhereText { get; } = "";
    public string WhereTip { get; } = "";
    public string ProfitText { get; } = "";
    public bool IsGain => Profit > 0;
    public bool IsLoss => Profit < 0;
    public string Note { get; }
    public bool HasNote => Note.Length > 0;
}

/// <summary>A station on the sale plan.</summary>
public sealed class SaleStopRow : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly DateTimeOffset _updated;

    public SaleStopRow(SaleStop s, int items, IReadOnlyDictionary<string, long?> paid)
    {
        var m = s.Market;
        _updated = m.Updated;
        Station = m.Station;
        System = m.System;
        IsCarrier = m.IsFleetCarrier;
        TypeText = StationMarketViewModel.TypeName(m.StationType ?? "");
        DistanceText = s.DistanceLy is { } d ? d.ToString(d < 100 ? "0.0" : "#,0", Inv) + " ly" : "?";
        DistanceTip = s.DistanceLy is null ? "The system's position is not known yet" : "";
        ArrivalText = m.DistanceLs is { } ls ? ls.ToString("#,0", Inv) + " ls" : "";
        PadText = m.Pad?.ToString() ?? "";
        TotalText = Format.Credits(s.Total);
        TakesText = $"{s.Lines.Count}/{items} · {s.Tonnes:#,0} t";
        LinesTip = string.Join("\n", s.Lines.Select(l =>
            $"{CommodityCatalog.NameOf(l.Symbol)}: {l.Tonnes:#,0} t × {Format.Credits(l.Price)}"));
        var withCost = s.Lines.Where(l => paid.GetValueOrDefault(l.Symbol) is > 0).ToList();
        if (withCost.Count > 0)
        {
            var p = withCost.Sum(l => (l.Price - paid[l.Symbol]!.Value) * l.Tonnes);
            Profit = p;
            ProfitText = (p >= 0 ? "+" : "−") + Format.Credits(Math.Abs(p));
        }
        Source = m.Source;
    }

    public string Station { get; }
    public string System { get; }
    public bool IsCarrier { get; }
    public string TypeText { get; }
    public string DistanceText { get; }
    public string DistanceTip { get; }
    public string ArrivalText { get; }
    public string PadText { get; }
    public string TotalText { get; }
    public string TakesText { get; }
    public string LinesTip { get; }
    public long? Profit { get; }
    public string ProfitText { get; } = "";
    public bool IsGain => Profit > 0;
    public bool IsLoss => Profit < 0;
    public PriceSource Source { get; }
    public string SourceText => Source switch { PriceSource.Own => "You", PriceSource.Eddn => "EDDN", _ => "Spansh" };
    public string AgeText => _updated == DateTimeOffset.MinValue ? "unknown" : Format.Ago(_updated);
    public string AgeTip => (Source switch
    {
        PriceSource.Own => "Your own look at the market",
        PriceSource.Eddn => "From the EDDN feed",
        _ => "From Spansh",
    }) + (_updated == DateTimeOffset.MinValue ? "" : ", " + _updated.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv));
    public bool IsOld => DateTimeOffset.UtcNow - _updated > TimeSpan.FromDays(1);
    public bool IsStale => DateTimeOffset.UtcNow - _updated > TimeSpan.FromDays(7);

    public void Tick()
    {
        OnPropertyChanged(nameof(AgeText));
        OnPropertyChanged(nameof(IsOld));
        OnPropertyChanged(nameof(IsStale));
    }
}

/// <summary>One purchase or sale on the log.</summary>
public sealed class TradeRow(Trade t)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public string TimeText { get; } = t.Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv);
    public string AgoText { get; } = Format.Ago(t.Timestamp);
    public bool IsSale { get; } = t.Kind == TradeKind.Sell;
    public string KindText { get; } = t.Kind == TradeKind.Sell ? (t.BlackMarket ? "SOLD · BLACK" : "SOLD") : "BOUGHT";
    public string Name { get; } = t.Name;
    public string CountText { get; } = t.Count.ToString("#,0", Inv) + " t";
    public string PriceText { get; } = Format.Credits(t.Price);
    public string TotalText { get; } = (t.Kind == TradeKind.Sell ? "+" : "−") + Format.Credits(t.Total);
    public string ProfitText { get; } = t.Kind != TradeKind.Sell ? "" : (t.Profit >= 0 ? "+" : "−") + Format.Credits(Math.Abs(t.Profit));
    public string ProfitTip { get; } = t.Kind != TradeKind.Sell ? ""
        : t.AvgPaid > 0 ? $"You paid {Format.Credits(t.AvgPaid)} per tonne on average" : "Not bought (mined, found or from a mission): the whole sale is profit";
    public bool IsGain { get; } = t.Kind == TradeKind.Sell && t.Profit > 0;
    public bool IsLoss { get; } = t.Kind == TradeKind.Sell && t.Profit < 0;
    public string WhereText { get; } = string.Join(" · ", new[] { t.Station, t.System }.Where(s => s is { Length: > 0 }));
}
