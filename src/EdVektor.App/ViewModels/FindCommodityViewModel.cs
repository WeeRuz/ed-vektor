using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Market;
using EdVektor.Services.Spansh;

namespace EdVektor.App.ViewModels;

/// <summary>How old prices may be.</summary>
public enum PriceAge { Any, Day, Week, Month }

/// <summary>
/// Economy › Market › Find commodity: where to buy or sell a commodity near you. Answers come from every market the
/// app has seen (your own, the EDDN feed while it is on, earlier Spansh answers, all kept on disk) and from Spansh,
/// asked each search. Every row says how old its prices are. The question and the last answer are saved between runs.
/// </summary>
public sealed class FindCommodityViewModel : ObservableObject
{
    private const string StateFile = "market-find.json";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly MarketService _market;
    private readonly Connections? _connections;
    private readonly Action? _openConnections;
    private readonly DispatcherTimer _refresh;
    private string _commodity;
    private bool _buying;
    private string _maxDistance;
    private string _minQuantity;
    private bool _largePad;
    private bool _carriers;
    private PriceAge _age;
    private bool _nearestFirst;
    private bool _isRunning;
    private string _status = "";
    private bool _statusIsProblem;
    private DateTimeOffset? _searchedAt;
    private string? _searchedFrom;
    private CancellationTokenSource? _cancel;
    private int _run;

    public FindCommodityViewModel(MarketService market, Connections? connections = null, Action? openConnections = null)
    {
        _market = market;
        _connections = connections;
        _openConnections = openConnections;
        var saved = SavedState.Load<Saved>(StateFile);
        _commodity = saved?.Commodity ?? "";
        _buying = saved?.Buying ?? true;
        _maxDistance = saved?.MaxDistance ?? "100";
        _minQuantity = saved?.MinQuantity ?? "1";
        _largePad = saved?.LargePad ?? false;
        _carriers = saved?.Carriers ?? true;
        _age = saved?.Age ?? PriceAge.Week;
        _nearestFirst = saved?.NearestFirst ?? false;
        _searchedAt = saved?.SearchedAt;
        _searchedFrom = saved?.SearchedFrom;
        Sort = new ColumnSort<OfferRow>("find-commodity", Resort,
            new("Station", r => r.Station),
            new("System", r => r.System),
            new("Distance", r => r.Saved.DistanceLy),
            new("Arrival", r => r.Saved.DistanceLs),
            new("Pad", r => OfferRow.PadRank(r.Saved.Pad), DescendingFirst: true),
            new("Price", r => r.Saved.Price),
            new("VsAverage", r => r.Saved.Mean > 0 ? (double)r.Saved.Price / r.Saved.Mean : null),
            new("Quantity", r => r.Saved.Quantity, DescendingFirst: true),
            new("Seen", r => r.Saved.Updated, DescendingFirst: true),
            new("Source", r => r.SourceText));
        foreach (var r in Sort.Apply((saved?.Rows ?? []).Select(r => new OfferRow(r, market)))) Rows.Add(r);
        market.PinsChanged += () => { foreach (var r in Rows) r.Pin?.Refresh(); };

        Names = [.. CommodityCatalog.Tradeable.Select(c => c.Name).Distinct()];
        Modes =
        [
            new("Where to buy", () => Buying, () => Buying = true),
            new("Where to sell", () => !Buying, () => Buying = false),
        ];
        Ages =
        [
            new("Any age", () => Age == PriceAge.Any, () => Age = PriceAge.Any),
            new("1 day", () => Age == PriceAge.Day, () => Age = PriceAge.Day),
            new("1 week", () => Age == PriceAge.Week, () => Age = PriceAge.Week),
            new("1 month", () => Age == PriceAge.Month, () => Age = PriceAge.Month),
        ];
        Orders =
        [
            new("Best price", () => !NearestFirst, () => NearestFirst = false),
            new("Nearest", () => NearestFirst, () => NearestFirst = true),
        ];
        SearchCommand = new RelayCommand(() => _ = SearchAsync(askSpansh: true));
        CancelCommand = new RelayCommand(() => _cancel?.Cancel());
        OpenConnectionsCommand = new RelayCommand(() => _openConnections?.Invoke());

        // While there is an answer, new prices from the feed are looked through every half minute, and the ages move on.
        _refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _refresh.Tick += (_, _) =>
        {
            if (!IsRunning && Rows.Count > 0 && FeedOn) _ = SearchAsync(askSpansh: false);
            else foreach (var r in Rows) r.Tick();
            OnPropertyChanged(nameof(BookText));
            OnPropertyChanged(nameof(FeedText));
        };
        _refresh.Start();
        if (_connections is not null) _connections.Changed += () => { OnPropertyChanged(nameof(FeedOn)); OnPropertyChanged(nameof(FeedText)); OnPropertyChanged(nameof(SpanshOff)); };
    }

    private sealed record Saved(string Commodity, bool Buying, string MaxDistance, string MinQuantity, bool LargePad, bool Carriers,
        PriceAge Age, bool NearestFirst, DateTimeOffset? SearchedAt, string? SearchedFrom, List<OfferRow.Data>? Rows);

    public IReadOnlyList<string> Names { get; }
    public IReadOnlyList<SegmentChoice> Modes { get; }
    public IReadOnlyList<SegmentChoice> Ages { get; }
    public IReadOnlyList<SegmentChoice> Orders { get; }
    public ObservableCollection<OfferRow> Rows { get; } = [];

    /// <summary>The column the list is sorted by (click a heading); the order of the answer until one is chosen.</summary>
    public ColumnSort<OfferRow> Sort { get; }

    private void Resort()
    {
        var sorted = Sort.Apply(Rows.ToList()).ToList();
        Rows.Clear();
        foreach (var r in sorted) Rows.Add(r);
        Save();
    }
    public RelayCommand SearchCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand OpenConnectionsCommand { get; }

    public string Commodity { get => _commodity; set { if (Set(ref _commodity, value ?? "")) { OnPropertyChanged(nameof(CanSearch)); Save(); } } }
    public bool Buying { get => _buying; set { if (Set(ref _buying, value)) Changed(); } }
    public string MaxDistance { get => _maxDistance; set { if (Set(ref _maxDistance, value ?? "")) Save(); } }
    public string MinQuantity { get => _minQuantity; set { if (Set(ref _minQuantity, value ?? "")) Save(); } }
    public bool LargePad { get => _largePad; set { if (Set(ref _largePad, value)) Save(); } }
    public bool Carriers { get => _carriers; set { if (Set(ref _carriers, value)) Save(); } }
    public PriceAge Age { get => _age; set { if (Set(ref _age, value)) Changed(); } }
    public bool NearestFirst { get => _nearestFirst; set { if (Set(ref _nearestFirst, value)) Changed(); } }

    public bool IsRunning { get => _isRunning; private set { if (Set(ref _isRunning, value)) OnPropertyChanged(nameof(CanSearch)); } }
    public bool CanSearch => !IsRunning && CommodityCatalog.ByName(_commodity) is not null;
    public string Status { get => _status; private set { if (Set(ref _status, value)) OnPropertyChanged(nameof(HasStatus)); } }
    public bool StatusIsProblem { get => _statusIsProblem; private set => Set(ref _statusIsProblem, value); }
    public bool HasStatus => _status.Length > 0;

    public bool HasRows => Rows.Count > 0;
    public bool HasNoRows => !HasRows && _searchedAt is not null && !IsRunning;
    public string PriceHead => Buying ? "Buy" : "Sell";
    public string QuantityHead => Buying ? "Stock" : "Demand";
    public string ResultTitle => _searchedAt is null ? "" :
        $"{(Buying ? "Where to buy" : "Where to sell")} {_commodity}" + (_searchedFrom is { } from ? $" near {from}" : "");
    public string SearchedText => _searchedAt is { } t ? $"{Rows.Count} {(Rows.Count == 1 ? "market" : "markets")} · searched {Format.Ago(t)}" : "";

    public bool SpanshOff => _connections is { Config.SpanshLookups: false };
    public bool FeedOn => _connections?.Config.EddnListening == true;
    public string FeedText => FeedOn
        ? (_market.Prices.LastFeedMarket is { } t ? $"EDDN feed on · last market {Format.Ago(t)}" : "EDDN feed on · waiting for the first market")
        : "EDDN feed off · showing prices kept from earlier";
    public string BookText => $"{_market.Prices.MarketCount:#,0} markets known · {_market.Prices.SystemCount:#,0} system positions"
        + (_market.Prices.Newest is { } n ? $" · newest {Format.Ago(n)}" : "");

    private void Changed()
    {
        Save();
        OnPropertyChanged(nameof(PriceHead));
        OnPropertyChanged(nameof(QuantityHead));
        foreach (var s in Modes.Concat(Ages).Concat(Orders)) s.Refresh();
    }

    private void Save() => SavedState.Save(StateFile, new Saved(_commodity, _buying, _maxDistance, _minQuantity, _largePad, _carriers, _age,
        _nearestFirst, _searchedAt, _searchedFrom, [.. Rows.Select(r => r.Saved)]));

    private OfferQuery? Query(out string? problem)
    {
        problem = null;
        if (CommodityCatalog.ByName(_commodity) is not { } c) { problem = "Pick a commodity from the list."; return null; }
        var max = double.TryParse(_maxDistance, NumberStyles.Float, Inv, out var d) && d > 0 ? d : 0;
        var min = long.TryParse(_minQuantity, NumberStyles.Integer, Inv, out var q) && q > 0 ? q : 1;
        TimeSpan? age = _age switch { PriceAge.Day => TimeSpan.FromDays(1), PriceAge.Week => TimeSpan.FromDays(7), PriceAge.Month => TimeSpan.FromDays(31), _ => null };
        return new OfferQuery(c.Symbol, _buying, _market.Trade.Position, max, min, _largePad, _carriers, age);
    }

    /// <summary>Looks through the kept prices at once, then asks Spansh and looks again with its answer.</summary>
    public async Task SearchAsync(bool askSpansh)
    {
        if (Query(out var problem) is not { } q)
        {
            if (askSpansh) { Status = problem ?? ""; StatusIsProblem = true; }
            return;
        }
        var run = ++_run;
        var from = _market.Trade.System;
        var book = _market.Prices;
        if (askSpansh)
        {
            _cancel?.Cancel();
            _cancel = new CancellationTokenSource();
            IsRunning = true;
            Status = "Looking through the prices the app has kept…";
            StatusIsProblem = false;
        }
        if (_connections is not null && !_connections.PricesLoaded.IsCompleted) await _connections.PricesLoaded;
        var offers = await Task.Run(() => book.Find(q));
        if (run != _run) return;
        Show(q, offers, from);

        if (!askSpansh) return;
        string done;
        var problemNow = false;
        if (SpanshOff || _connections is null) done = "Spansh is off in Connections: these are the prices the app has kept.";
        else if (from is null) done = "Where you are is not known yet, so Spansh was not asked.";
        else
        {
            Status = "Asking Spansh…";
            try
            {
                var n = await _connections.Stations.SearchAsync(q, from, _nearestFirst, _cancel!.Token);
                offers = await Task.Run(() => book.Find(q));
                if (run != _run) return;
                Show(q, offers, from);
                done = n == 0 ? "Spansh knew of no more markets." : $"Spansh answered with {n} {(n == 1 ? "market" : "markets")}; newer prices from the feed are kept where there are any.";
            }
            catch (OperationCanceledException)
            {
                done = "Stopped. These are the prices the app has kept.";
            }
            catch (PlotException ex)
            {
                done = ex.UnknownSystem ? PlotException.UnknownSystemText : $"Spansh did not answer ({ex.Message}). These are the prices the app has kept.";
                problemNow = true;
            }
        }
        if (run != _run) return;
        IsRunning = false;
        Status = done;
        StatusIsProblem = problemNow;
        OnPropertyChanged(nameof(HasNoRows));
    }

    private void Show(OfferQuery q, List<Offer> offers, string? from)
    {
        var mean = offers.Select(o => o.Row.Mean).FirstOrDefault(m => m > 0);
        IEnumerable<Offer> ordered = _nearestFirst
            ? offers.OrderBy(o => o.DistanceLy ?? double.MaxValue).ThenBy(o => q.Buying ? o.Row.Buy : -o.Row.Sell)
            : offers;
        Rows.Clear();
        var made = ordered.Take(200).Select(o => new OfferRow(OfferRow.From(o, q.Buying, mean, Journal.Commodity.Symbol(q.Symbol)), _market)).ToList();
        foreach (var r in Sort.Apply(made)) Rows.Add(r);
        _searchedAt = DateTimeOffset.UtcNow;
        _searchedFrom = from;
        Save();
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(HasNoRows));
        OnPropertyChanged(nameof(ResultTitle));
        OnPropertyChanged(nameof(SearchedText));
        OnPropertyChanged(nameof(BookText));
    }
}

/// <summary>A market on the answer.</summary>
public sealed class OfferRow : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>What is saved between runs.</summary>
    public sealed record Data(string Station, string System, string? Type, char? Pad, double? DistanceLy, double? DistanceLs,
        long Price, long Quantity, long Mean, DateTimeOffset Updated, PriceSource Source, bool Buying, long MarketId = 0, string? Symbol = null);

    public OfferRow(Data d, MarketService? market = null)
    {
        Saved = d;
        if (d.MarketId != 0 && d.Symbol is { Length: > 0 } symbol)
            Pin = new PinButton(market, new MarketPin(d.MarketId, d.Station, d.System, d.Type is "FleetCarrier", symbol, !d.Buying, d.Price, d.Quantity,
                DateTimeOffset.UtcNow));
    }

    public PinButton? Pin { get; }

    /// <summary>Largest pad first when sorting: large, medium, small, not known.</summary>
    internal static int PadRank(char? pad) => pad switch { 'L' => 3, 'M' => 2, 'S' => 1, _ => 0 };

    public Data Saved { get; }

    public static Data From(Offer o, bool buying, long mean, string symbol) =>
        new(o.Market.Station, o.Market.System, o.Market.StationType, o.Market.Pad, o.DistanceLy, o.Market.DistanceLs,
            buying ? o.Row.Buy : o.Row.Sell, buying ? o.Row.Stock : o.Row.Demand, o.Row.Mean > 0 ? o.Row.Mean : mean,
            o.Market.Updated, o.Market.Source, buying, o.Market.MarketId, symbol);

    public string Station => Saved.Station;
    public string System => Saved.System;
    public string TypeText => StationMarketViewModel.TypeName(Saved.Type ?? "");
    public bool IsCarrier => Saved.Type is "FleetCarrier";
    public string DistanceText => Saved.DistanceLy is { } d ? d.ToString(d < 100 ? "0.0" : "#,0", Inv) + " ly" : "?";
    public string DistanceTip => Saved.DistanceLy is null ? "The system's position is not known yet" : "";
    public string ArrivalText => Saved.DistanceLs is { } ls ? ls.ToString("#,0", Inv) + " ls" : "";
    public string PadText => Saved.Pad?.ToString() ?? "";
    public string PriceText => Saved.Price.ToString("#,0", Inv);
    public string QuantityText => Saved.Quantity.ToString("#,0", Inv);
    public string VsAverageText => StationMarketViewModel.Percent(Saved.Price, Saved.Mean);
    /// <summary>At least 10 % better than the galactic average.</summary>
    public bool IsGood => Saved.Mean > 0 && (Saved.Buying
        ? Saved.Price <= Saved.Mean * (1 - StationMarketViewModel.Notable)
        : Saved.Price >= Saved.Mean * (1 + StationMarketViewModel.Notable));
    public string AgeText => Saved.Updated == DateTimeOffset.MinValue ? "unknown" : Format.Ago(Saved.Updated);
    public string AgeTip => (Saved.Source switch
    {
        PriceSource.Own => "Your own look at the market",
        PriceSource.Eddn => "From the EDDN feed",
        _ => "From Spansh",
    }) + (Saved.Updated == DateTimeOffset.MinValue ? "" : ", " + Saved.Updated.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv));
    /// <summary>Older than a day: worth a second look before flying there.</summary>
    public bool IsOld => DateTimeOffset.UtcNow - Saved.Updated > TimeSpan.FromDays(1);
    public bool IsStale => DateTimeOffset.UtcNow - Saved.Updated > TimeSpan.FromDays(7);
    public string SourceText => Saved.Source switch { PriceSource.Own => "You", PriceSource.Eddn => "EDDN", _ => "Spansh" };

    public void Tick()
    {
        OnPropertyChanged(nameof(AgeText));
        OnPropertyChanged(nameof(IsOld));
        OnPropertyChanged(nameof(IsStale));
    }
}
