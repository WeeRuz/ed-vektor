using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Market;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Economy › Market › Deals &amp; alerts: prices far off their galactic average (from every market the app has kept),
/// and price alerts checked against every new price from the EDDN feed and your own markets. Fired alerts are listed
/// here; they go out through <see cref="MarketService.AlertFired"/>, where voice and pop-ups are to hook in later.
/// The choices, the rules and the fired alerts are saved.
/// </summary>
public sealed class DealsViewModel : ObservableObject
{
    private const string StateFile = "market-deals.json";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly MarketService _market;
    private readonly Connections? _connections;
    private readonly DispatcherTimer _refresh;
    private bool _stationBuys;
    private double _ratio;
    private string _maxDistance;
    private bool _largePad;
    private bool _carriers;
    private PriceAge _age;
    private bool _isSearching;
    private DateTimeOffset? _searchedAt;
    private int _run;
    private int _found;

    // The new alert
    private string _newCommodity = "";
    private bool _newStationBuys = true;
    private string _newPrice = "";
    private string _newDistance = "50";
    private string _newQuantity = "100";
    private bool _newLargePad;
    private bool _newCarriers;

    public DealsViewModel(MarketService market, Connections? connections = null)
    {
        _market = market;
        _connections = connections;
        var saved = SavedState.Load<Saved>(StateFile);
        _stationBuys = saved?.StationBuys ?? true;
        _ratio = saved?.Ratio is > 1 ? saved.Ratio : 1.5;
        _maxDistance = saved?.MaxDistance ?? "0";
        _largePad = saved?.LargePad ?? false;
        _carriers = saved?.Carriers ?? true;
        _age = saved?.Age ?? PriceAge.Week;

        Names = [.. CommodityCatalog.Tradeable.Select(c => c.Name).Distinct()];
        Modes =
        [
            new("Paying far above average", () => StationBuys, () => StationBuys = true),
            new("Selling far below average", () => !StationBuys, () => StationBuys = false),
        ];
        Ratios = [.. new[] { 1.25, 1.5, 2.0, 3.0 }.Select(r => new SegmentChoice(r.ToString("0.##", Inv) + "×", () => Math.Abs(Ratio - r) < 0.001, () => Ratio = r))];
        Ages =
        [
            new("Any age", () => Age == PriceAge.Any, () => Age = PriceAge.Any),
            new("1 day", () => Age == PriceAge.Day, () => Age = PriceAge.Day),
            new("1 week", () => Age == PriceAge.Week, () => Age = PriceAge.Week),
            new("1 month", () => Age == PriceAge.Month, () => Age = PriceAge.Month),
        ];
        NewModes =
        [
            new("Station pays at least", () => NewStationBuys, () => NewStationBuys = true),
            new("Station sells for at most", () => !NewStationBuys, () => NewStationBuys = false),
        ];
        DealSort = new ColumnSort<UnusualPriceRow>("deals", ReorderDeals,
            new("Commodity", r => r.Commodity),
            new("Station", r => r.Station),
            new("Pad", r => OfferRow.PadRank(r.Deal.Market.Pad), DescendingFirst: true),
            new("Price", r => r.Deal.Price),
            new("Average", r => r.Deal.Average),
            new("Off", r => r.Deal.Ratio, DescendingFirst: true),
            new("Quantity", r => r.Deal.Quantity, DescendingFirst: true),
            new("Gain", r => r.Deal.Gain, DescendingFirst: true),
            new("Distance", r => r.Deal.DistanceLy),
            new("Prices", r => r.Updated, DescendingFirst: true),
            new("Source", r => r.SourceText));
        HitSort = new ColumnSort<AlertHitRow>("deal-alerts", RebuildHits,
            new("When", r => r.Hit.At, DescendingFirst: true),
            new("Commodity", r => r.Commodity),
            new("What", r => r.WhatText),
            new("Price", r => r.Hit.Price, DescendingFirst: true),
            new("Quantity", r => r.Hit.Quantity, DescendingFirst: true),
            new("Station", r => r.Station),
            new("Distance", r => r.Hit.DistanceLy),
            new("Source", r => r.SourceText));
        SearchCommand = new RelayCommand(() => _ = SearchAsync());
        AddAlertCommand = new RelayCommand(AddAlert);
        ClearHitsCommand = new RelayCommand(() => { _market.ClearHits(); RebuildHits(); });

        _refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _refresh.Tick += (_, _) =>
        {
            if (FeedOn && !_isSearching) _ = SearchAsync();
            foreach (var a in Rules) a.Refresh();
            OnPropertyChanged(nameof(SearchedText));
        };
        _refresh.Start();
        if (_connections is not null) _connections.Changed += () => { OnPropertyChanged(nameof(FeedOn)); OnPropertyChanged(nameof(FeedOff)); };
        market.AlertFired += _ => RebuildHits();
        market.PinsChanged += () => { foreach (var d in Deals) d.Pin?.Refresh(); };
        market.Changed += () =>
        {
            OnPropertyChanged(nameof(IsLoading));
            OnPropertyChanged(nameof(IsReady));
            if (_market.IsReady && _searchedAt is null) _ = SearchAsync();
        };
        RebuildRules();
        RebuildHits();
        if (_market.IsReady) _ = SearchAsync();
    }

    private sealed record Saved(bool StationBuys, double Ratio, string MaxDistance, bool LargePad, bool Carriers, PriceAge Age);

    public IReadOnlyList<string> Names { get; }
    public IReadOnlyList<SegmentChoice> Modes { get; }
    public IReadOnlyList<SegmentChoice> Ratios { get; }
    public IReadOnlyList<SegmentChoice> Ages { get; }
    public IReadOnlyList<SegmentChoice> NewModes { get; }
    public RelayCommand SearchCommand { get; }
    public RelayCommand AddAlertCommand { get; }
    public RelayCommand ClearHitsCommand { get; }
    public ObservableCollection<UnusualPriceRow> Deals { get; } = [];

    /// <summary>The column the unusual prices are sorted by (click a heading); the biggest gain first until one is chosen.</summary>
    public ColumnSort<UnusualPriceRow> DealSort { get; }

    /// <summary>The column the fired alerts are sorted by (click a heading); newest first until one is chosen.</summary>
    public ColumnSort<AlertHitRow> HitSort { get; }

    private void ReorderDeals()
    {
        var sorted = DealSort.Apply(Deals.ToList()).ToList();
        Deals.Clear();
        foreach (var r in sorted) Deals.Add(r);
    }
    public ObservableCollection<AlertRuleRow> Rules { get; } = [];
    public ObservableCollection<AlertHitRow> Hits { get; } = [];

    public bool IsLoading => !_market.IsReady;
    public bool IsReady => _market.IsReady;
    public bool FeedOn => _connections?.Config.EddnListening == true;
    public bool FeedOff => !FeedOn;

    // ---- Unusual prices ----

    public bool StationBuys { get => _stationBuys; set { if (Set(ref _stationBuys, value)) Changed(); } }
    public double Ratio { get => _ratio; set { if (Set(ref _ratio, value)) Changed(); } }
    public string MaxDistance { get => _maxDistance; set { if (Set(ref _maxDistance, value ?? "")) Changed(); } }
    public bool LargePad { get => _largePad; set { if (Set(ref _largePad, value)) Changed(); } }
    public bool Carriers { get => _carriers; set { if (Set(ref _carriers, value)) Changed(); } }
    public PriceAge Age { get => _age; set { if (Set(ref _age, value)) Changed(); } }

    public bool IsSearching => _isSearching;
    public bool HasDeals => Deals.Count > 0;
    public bool HasNoDeals => _searchedAt is not null && !_isSearching && Deals.Count == 0;
    public string PriceHead => _stationBuys ? "Pays" : "Sells for";
    public string QuantityHead => _stationBuys ? "Demand" : "Stock";
    public string Explain => _stationBuys
        ? "Stations and carriers buying a commodity for far more than its galactic average: sell there. Gain is what a full hold makes over selling at the average."
        : "Stations and carriers selling a commodity for far less than its galactic average: buy there. Gain is what a full hold saves over buying at the average.";
    public string SearchedText => _searchedAt is { } t
        ? $"{_found:#,0} {(_found == 1 ? "price" : "prices")} found among {_market.Prices.MarketCount:#,0} markets · looked {Format.Ago(t)}"
        : "";

    // ---- New alert ----

    public string NewCommodity { get => _newCommodity; set { if (Set(ref _newCommodity, value ?? "")) OnPropertyChanged(nameof(CanAdd)); } }
    public bool NewStationBuys
    {
        get => _newStationBuys;
        set
        {
            if (!Set(ref _newStationBuys, value)) return;
            foreach (var m in NewModes) m.Refresh();
            OnPropertyChanged(nameof(NewQuantityHead));
        }
    }
    public string NewPrice { get => _newPrice; set { if (Set(ref _newPrice, value ?? "")) OnPropertyChanged(nameof(CanAdd)); } }
    public string NewDistance { get => _newDistance; set => Set(ref _newDistance, value ?? ""); }
    public string NewQuantity { get => _newQuantity; set => Set(ref _newQuantity, value ?? ""); }
    public bool NewLargePad { get => _newLargePad; set => Set(ref _newLargePad, value); }
    public bool NewCarriers { get => _newCarriers; set => Set(ref _newCarriers, value); }
    public string NewQuantityHead => _newStationBuys ? "Demand at least" : "Stock at least";
    public bool CanAdd => CommodityCatalog.ByName(_newCommodity) is not null && ParsePrice(_newPrice) > 0;
    public bool HasRules => Rules.Count > 0;
    public bool HasNoRules => Rules.Count == 0;

    // ---- Fired alerts ----

    public bool HasHits => Hits.Count > 0;
    public bool HasNoHits => Hits.Count == 0;

    private void Changed()
    {
        SavedState.Save(StateFile, new Saved(_stationBuys, _ratio, _maxDistance, _largePad, _carriers, _age));
        foreach (var s in Modes.Concat(Ratios).Concat(Ages)) s.Refresh();
        OnPropertyChanged(nameof(PriceHead));
        OnPropertyChanged(nameof(QuantityHead));
        OnPropertyChanged(nameof(Explain));
        _ = SearchAsync();
    }

    /// <summary>Looks through the kept prices for unusual ones, in the background.</summary>
    public async Task SearchAsync()
    {
        if (!_market.IsReady) return;
        var run = ++_run;
        var max = double.TryParse(_maxDistance, NumberStyles.Float, Inv, out var d) && d > 0 ? d : 0;
        TimeSpan? age = _age switch { PriceAge.Day => TimeSpan.FromDays(1), PriceAge.Week => TimeSpan.FromDays(7), PriceAge.Month => TimeSpan.FromDays(31), _ => null };
        var q = new DealQuery(_stationBuys, _ratio, _market.Trade.Position, max, _market.Trade.CargoCapacity is { } c and > 0 ? c : 100,
            _largePad, _carriers, age);
        _isSearching = true;
        OnPropertyChanged(nameof(IsSearching));
        if (_connections is not null && !_connections.PricesLoaded.IsCompleted) await _connections.PricesLoaded;
        var book = _market.Prices;
        var deals = await Task.Run(() => book.FindDeals(q));
        if (run != _run) return;
        using var busy = Perf.Activity("Market Deals: show results");
        _isSearching = false;
        _found = deals.Count;
        _searchedAt = DateTimeOffset.UtcNow;
        Deals.Clear();
        var made = deals.Take(100).Select(deal => new UnusualPriceRow(deal, q.StationBuys)
        {
            Pin = new PinButton(_market, new MarketPin(deal.Market.MarketId, deal.Market.Station, deal.Market.System, deal.Market.IsFleetCarrier,
                deal.Symbol, q.StationBuys, deal.Price, deal.Quantity, DateTimeOffset.UtcNow)),
        });
        foreach (var r in DealSort.Apply(made)) Deals.Add(r);
        foreach (var n in new[] { nameof(IsSearching), nameof(HasDeals), nameof(HasNoDeals), nameof(SearchedText) }) OnPropertyChanged(n);
    }

    private static long ParsePrice(string s) =>
        long.TryParse(s.Replace(",", "").Replace(" ", "").Replace("CR", "", StringComparison.OrdinalIgnoreCase), NumberStyles.Integer, Inv, out var p) && p > 0 ? p : 0;

    private void AddAlert()
    {
        var price = ParsePrice(_newPrice);
        if (CommodityCatalog.ByName(_newCommodity) is not { } c || price <= 0) return;
        var rule = new PriceAlert(Guid.NewGuid(), c.Symbol, _newStationBuys, price,
            double.TryParse(_newDistance, NumberStyles.Float, Inv, out var d) && d > 0 ? d : 0,
            long.TryParse(_newQuantity, NumberStyles.Integer, Inv, out var q) && q > 0 ? q : 1,
            _newLargePad, _newCarriers);
        _market.SetAlertRules([.. _market.Alerts.Rules, rule]);
        NewPrice = "";
        RebuildRules();
    }

    internal void Update(PriceAlert rule)
    {
        _market.SetAlertRules(_market.Alerts.Rules.Select(r => r.Id == rule.Id ? rule : r));
    }

    internal void Remove(PriceAlert rule)
    {
        _market.SetAlertRules(_market.Alerts.Rules.Where(r => r.Id != rule.Id));
        RebuildRules();
    }

    private void RebuildRules()
    {
        Rules.Clear();
        foreach (var r in _market.Alerts.Rules) Rules.Add(new AlertRuleRow(r, this, _market));
        OnPropertyChanged(nameof(HasRules));
        OnPropertyChanged(nameof(HasNoRules));
    }

    private void RebuildHits()
    {
        Hits.Clear();
        foreach (var r in HitSort.Apply(_market.Hits.Select(h => new AlertHitRow(h)))) Hits.Add(r);
        OnPropertyChanged(nameof(HasHits));
        OnPropertyChanged(nameof(HasNoHits));
    }
}

/// <summary>An unusual price on the list.</summary>
public sealed class UnusualPriceRow(Deal d, bool stationBuys)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public Deal Deal { get; } = d;

    public string Commodity { get; } = CommodityCatalog.NameOf(d.Symbol);
    public PinButton? Pin { get; init; }
    public bool IsRare { get; } = CommodityCatalog.BySymbol(d.Symbol)?.Rare ?? false;
    public string Station { get; } = d.Market.Station;
    public string System { get; } = d.Market.System;
    public bool IsCarrier { get; } = d.Market.IsFleetCarrier;
    public string PriceText { get; } = Format.Credits(d.Price);
    public string AverageText { get; } = Format.Credits(d.Average);
    public string RatioText { get; } = d.Ratio.ToString(d.Ratio < 10 ? "0.0#" : "0", Inv) + "×";
    public string RatioTip { get; } = stationBuys
        ? $"Pays {d.Ratio:0.##} times the galactic average"
        : $"Sells for {(1 / d.Ratio * 100):0}% of the galactic average";
    public string QuantityText { get; } = d.Quantity.ToString("#,0", Inv) + " t";
    public string GainText { get; } = "+" + Format.Credits(d.Gain);
    public string DistanceText { get; } = TradeRoutesViewModel.Ly(d.DistanceLy);
    public string PadText { get; } = d.Market.Pad?.ToString() ?? "?";
    public DateTimeOffset Updated { get; } = d.Market.Updated;
    public string AgeText => Updated == DateTimeOffset.MinValue ? "unknown" : Format.Ago(Updated);
    public string AgeTip { get; } = TradeRoutesViewModel.AgeTip(d.Market);
    public bool IsOld => DateTimeOffset.UtcNow - Updated > TimeSpan.FromDays(1);
    public bool IsStale => DateTimeOffset.UtcNow - Updated > TimeSpan.FromDays(7);
    public string SourceText { get; } = d.Market.Source switch { PriceSource.Own => "You", PriceSource.Eddn => "EDDN", _ => "Spansh" };
}

/// <summary>An alert rule on the list.</summary>
public sealed class AlertRuleRow : ObservableObject
{
    private readonly DealsViewModel _page;
    private readonly MarketService _market;
    private PriceAlert _rule;

    public AlertRuleRow(PriceAlert rule, DealsViewModel page, MarketService market)
    {
        _rule = rule;
        _page = page;
        _market = market;
        RemoveCommand = new RelayCommand(() => _page.Remove(_rule));
        Refresh();
    }

    public RelayCommand RemoveCommand { get; }
    public string Text => _rule.Describe();
    public string MatchesText { get; private set; } = "";
    public bool HasMatches { get; private set; }

    public bool Enabled
    {
        get => _rule.Enabled;
        set
        {
            if (value == _rule.Enabled) return;
            _rule = _rule with { Enabled = value };
            _page.Update(_rule);
            OnPropertyChanged();
        }
    }

    /// <summary>How many kept markets meet the rule now (from the last week's prices).</summary>
    public void Refresh()
    {
        var now = _market.Alerts.MatchesNow(_rule, TimeSpan.FromDays(7));
        HasMatches = now.Count > 0;
        MatchesText = now.Count == 0
            ? "Nothing meets it now"
            : $"{now.Count:#,0} {(now.Count == 1 ? "market meets" : "markets meet")} it now · best {now[0].Market.Station}, {Format.Credits(_rule.StationBuys ? now[0].Row.Sell : now[0].Row.Buy)}";
        OnPropertyChanged(nameof(MatchesText));
        OnPropertyChanged(nameof(HasMatches));
    }
}

/// <summary>A fired alert.</summary>
public sealed class AlertHitRow(AlertHit h)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public AlertHit Hit { get; } = h;

    public string TimeText { get; } = h.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv);
    public string AgoText { get; } = Format.Ago(h.At);
    public string Commodity { get; } = CommodityCatalog.NameOf(h.Symbol);
    public string WhatText { get; } = h.StationBuys ? "pays" : "sells for";
    public string PriceText { get; } = Format.Credits(h.Price);
    public string QuantityText { get; } = $"{h.Quantity:#,0} t {(h.StationBuys ? "demand" : "stock")}";
    public string Station { get; } = h.Station;
    public string System { get; } = h.System;
    public string DistanceText { get; } = TradeRoutesViewModel.Ly(h.DistanceLy);
    public string Rule { get; } = h.Rule;
    public string SourceText { get; } = h.Source switch { PriceSource.Own => "You", PriceSource.Eddn => "EDDN", _ => "Spansh" };
}
