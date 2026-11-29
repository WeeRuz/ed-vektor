using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Market;
using EdVektor.Services.Spansh;

namespace EdVektor.App.ViewModels;

/// <summary>How old station services may be.</summary>
public enum ServiceAge { Any, Month, Year }

/// <summary>A service the tab looks for.</summary>
public sealed record ServiceKind(string Key, string Label, string Group, StationServices Need, TraderKind Trader = TraderKind.None, BrokerKind Broker = BrokerKind.None);

/// <summary>
/// Economy › Market › Services: the nearest material traders, technology brokers, Interstellar Factors, Universal
/// Cartographics, Vista Genomics, shipyards, outfitting and black markets. Answers come from every station the app
/// knows the services of (each Docked event on the EDDN feed while it is on, every station you have docked at, earlier
/// Spansh answers, all kept on disk), so the list is never empty with the feed off; Spansh is asked on a press. Each
/// row says how old its information is. The choices are saved.
/// </summary>
public sealed class ServicesViewModel : ObservableObject
{
    private const string StateFile = "market-services.json";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static readonly IReadOnlyList<ServiceKind> Kinds =
    [
        new("raw", "Raw", "Material trader", StationServices.MaterialTrader, Trader: TraderKind.Raw),
        new("manufactured", "Manufactured", "Material trader", StationServices.MaterialTrader, Trader: TraderKind.Manufactured),
        new("encoded", "Encoded", "Material trader", StationServices.MaterialTrader, Trader: TraderKind.Encoded),
        new("human", "Human", "Technology broker", StationServices.TechBroker, Broker: BrokerKind.Human),
        new("guardian", "Guardian", "Technology broker", StationServices.TechBroker, Broker: BrokerKind.Guardian),
        new("factors", "Interstellar Factors", "Other", StationServices.InterstellarFactors),
        new("cartographics", "Universal Cartographics", "Other", StationServices.UniversalCartographics),
        new("vista", "Vista Genomics", "Other", StationServices.VistaGenomics),
        new("shipyard", "Shipyard", "Other", StationServices.Shipyard),
        new("outfitting", "Outfitting", "Other", StationServices.Outfitting),
        new("blackmarket", "Black market", "Other", StationServices.BlackMarket),
    ];

    private readonly MarketService _market;
    private readonly Connections? _connections;
    private readonly Action? _openConnections;
    private readonly DispatcherTimer _refresh;
    private ServiceKind _kind;
    private string _maxDistance;
    private bool _largePad;
    private bool _carriers;
    private ServiceAge _age;
    private bool _isSearching;
    private bool _isAsking;
    private string _status = "";
    private bool _statusIsProblem;
    private DateTimeOffset? _searchedAt;
    private string? _searchedFrom;
    private CancellationTokenSource? _cancel;
    private int _run;
    private (string?, long?) _lastKey;

    public ServicesViewModel(MarketService market, Connections? connections = null, Action? openConnections = null)
    {
        _market = market;
        _connections = connections;
        _openConnections = openConnections;
        var saved = SavedState.Load<Saved>(StateFile);
        _kind = Kinds.FirstOrDefault(k => k.Key == saved?.Service) ?? Kinds[0];
        Sort = new ColumnSort<ServiceRow>("services", () => Show(Rows.ToList()),
            new("Station", r => r.Station),
            new("System", r => r.System),
            new("Distance", r => r.DistanceLy),
            new("Arrival", r => r.ArrivalLs),
            new("Pad", r => OfferRow.PadRank(r.Pad), DescendingFirst: true),
            new("Economy", r => r.EconomyText),
            new("Also", r => r.ServicesText),
            new("Seen", r => r.Updated, DescendingFirst: true),
            new("Source", r => r.SourceText));
        _maxDistance = saved?.MaxDistance ?? "0";
        _largePad = saved?.LargePad ?? false;
        _carriers = saved?.Carriers ?? false;
        _age = saved?.Age ?? ServiceAge.Any;

        Traders = [.. Kinds.Where(k => k.Group == "Material trader").Select(Choice)];
        Brokers = [.. Kinds.Where(k => k.Group == "Technology broker").Select(Choice)];
        Others = [.. Kinds.Where(k => k.Group == "Other").Select(Choice)];
        Ages =
        [
            new("Any age", () => Age == ServiceAge.Any, () => Age = ServiceAge.Any),
            new("1 month", () => Age == ServiceAge.Month, () => Age = ServiceAge.Month),
            new("1 year", () => Age == ServiceAge.Year, () => Age = ServiceAge.Year),
        ];
        AskSpanshCommand = new RelayCommand(() => _ = AskSpanshAsync());
        CancelCommand = new RelayCommand(() => _cancel?.Cancel());
        OpenConnectionsCommand = new RelayCommand(() => _openConnections?.Invoke());

        // Stations from the feed are worked in every minute, and the ages move on.
        _refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _refresh.Tick += (_, _) =>
        {
            if (FeedOn && !_isSearching && !_isAsking) _ = SearchAsync();
            else foreach (var r in Rows) r.Tick();
            OnPropertyChanged(nameof(SearchedText));
            OnPropertyChanged(nameof(FeedText));
            OnPropertyChanged(nameof(BookText));
        };
        _refresh.Start();
        if (_connections is not null)
            _connections.Changed += () =>
            {
                OnPropertyChanged(nameof(FeedOn));
                OnPropertyChanged(nameof(FeedText));
                OnPropertyChanged(nameof(SpanshOff));
                OnPropertyChanged(nameof(CanAskSpansh));
            };
        market.Changed += OnMarketChanged;
        OnMarketChanged();
    }

    private SegmentChoice Choice(ServiceKind k) => new(k.Label, () => Kind == k, () => Kind = k);

    private sealed record Saved(string Service, string MaxDistance, bool LargePad, bool Carriers, ServiceAge Age);

    public IReadOnlyList<SegmentChoice> Traders { get; }
    public IReadOnlyList<SegmentChoice> Brokers { get; }
    public IReadOnlyList<SegmentChoice> Others { get; }
    public IReadOnlyList<SegmentChoice> Ages { get; }
    public RelayCommand AskSpanshCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand OpenConnectionsCommand { get; }
    public ObservableCollection<ServiceRow> Rows { get; } = [];

    /// <summary>The column the list is sorted by (click a heading); the order of the answer until one is chosen.</summary>
    public ColumnSort<ServiceRow> Sort { get; }

    private void Show(IEnumerable<ServiceRow> rows)
    {
        var made = Sort.Apply(rows).ToList();
        Rows.Clear();
        foreach (var r in made) Rows.Add(r);
    }

    public ServiceKind Kind
    {
        get => _kind;
        set
        {
            if (!Set(ref _kind, value)) return;
            foreach (var c in Traders.Concat(Brokers).Concat(Others)) c.Refresh();
            OnPropertyChanged(nameof(ResultTitle));
            OnPropertyChanged(nameof(Explain));
            Changed();
        }
    }

    public string MaxDistance { get => _maxDistance; set { if (Set(ref _maxDistance, value ?? "")) Changed(); } }
    public bool LargePad { get => _largePad; set { if (Set(ref _largePad, value)) Changed(); } }
    public bool Carriers { get => _carriers; set { if (Set(ref _carriers, value)) Changed(); } }

    public ServiceAge Age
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
    public bool IsSearching => _isSearching;
    public bool IsAsking => _isAsking;
    public bool FeedOn => _connections?.Config.EddnListening == true;
    public bool SpanshOff => _connections is { Config.SpanshLookups: false };
    public bool CanAskSpansh => !_isAsking && !SpanshOff && _connections is not null;
    public bool HasRows => Rows.Count > 0;
    public bool HasNoRows => _searchedAt is not null && !_isSearching && Rows.Count == 0;
    public bool HasNoPosition => _market.IsReady && _market.Trade.Position is null;

    public string Status { get => _status; private set { if (Set(ref _status, value)) OnPropertyChanged(nameof(HasStatus)); } }
    public bool StatusIsProblem { get => _statusIsProblem; private set => Set(ref _statusIsProblem, value); }
    public bool HasStatus => _status.Length > 0;

    public string ResultTitle => _kind.Group switch
    {
        "Material trader" => $"Nearest {_kind.Label.ToLowerInvariant()} material traders",
        "Technology broker" => $"Nearest {_kind.Label} technology brokers",
        _ => $"Nearest {_kind.Label}",
    };

    public string Explain => _kind.Group switch
    {
        "Material trader" => _kind.Trader switch
        {
            TraderKind.Raw => "Raw material traders are at stations with an Extraction or Refinery economy.",
            TraderKind.Manufactured => "Manufactured material traders are at stations with an Industrial economy.",
            _ => "Encoded material traders are at stations with a High Tech or Military economy.",
        },
        "Technology broker" => _kind.Broker == BrokerKind.Guardian
            ? "Guardian technology brokers are at stations with a High Tech economy."
            : "Human technology brokers are at stations with an Industrial economy.",
        _ => "",
    };

    public string SearchedText => _searchedAt is { } t
        ? $"{Rows.Count:#,0} {(Rows.Count == 1 ? "station" : "stations")} · looked {Format.Ago(t)}" + (_searchedFrom is { } f ? $" from {f}" : "")
        : "";

    public string FeedText => FeedOn
        ? (_market.Prices.LastFeedStation is { } t ? $"EDDN feed on · last station {Format.Ago(t)}" : "EDDN feed on · waiting for the first docking")
        : "EDDN feed off · showing stations kept from earlier";

    public string BookText => $"{_market.Prices.StationCount:#,0} stations with known services";

    private void Changed()
    {
        SavedState.Save(StateFile, new Saved(_kind.Key, _maxDistance, _largePad, _carriers, _age));
        _ = SearchAsync();
    }

    private void OnMarketChanged()
    {
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(HasNoPosition));
        // A jump or a docking moves you (and a docking may teach the book a station).
        var key = (_market.Trade.System, _market.Trade.DockedMarketId);
        if (_market.IsReady && key != _lastKey)
        {
            _lastKey = key;
            _ = SearchAsync();
        }
    }

    private ServiceQuery Query()
    {
        var ly = double.TryParse(_maxDistance, NumberStyles.Float, Inv, out var d) && d > 0 ? d : 0;
        TimeSpan? age = _age switch { ServiceAge.Month => TimeSpan.FromDays(31), ServiceAge.Year => TimeSpan.FromDays(366), _ => null };
        return new ServiceQuery(_kind.Need, _market.Trade.Position, _kind.Trader, _kind.Broker, ly, _largePad, _carriers, age);
    }

    /// <summary>Looks through the stations the app knows, in the background.</summary>
    public async Task SearchAsync()
    {
        if (!_market.IsReady) return;
        var run = ++_run;
        var q = Query();
        _isSearching = true;
        OnPropertyChanged(nameof(IsSearching));
        if (_connections is not null && !_connections.PricesLoaded.IsCompleted) await _connections.PricesLoaded;
        var book = _market.Prices;
        var hits = await Task.Run(() => book.FindServices(q));
        if (run != _run) return;
        _isSearching = false;
        _searchedAt = DateTimeOffset.UtcNow;
        _searchedFrom = _market.Trade.System;
        Show(hits.Select(h => new ServiceRow(h, _kind)));
        foreach (var n in new[] { nameof(IsSearching), nameof(HasRows), nameof(HasNoRows), nameof(SearchedText), nameof(BookText), nameof(FeedText) })
            OnPropertyChanged(n);
    }

    /// <summary>Asks Spansh for the nearest stations with the service; its answer is kept in the book.</summary>
    public async Task AskSpanshAsync()
    {
        if (_connections is null || SpanshOff || _isAsking) return;
        if (_market.Trade.System is not { } from)
        {
            Status = "Where you are is not known yet, so Spansh was not asked.";
            StatusIsProblem = true;
            return;
        }
        var q = Query() with { Limit = SpanshStations.PageSize };
        _cancel?.Cancel();
        _cancel = new CancellationTokenSource();
        SetAsking(true);
        StatusIsProblem = false;
        Status = $"Asking Spansh for the nearest {_kind.Label}…";
        try
        {
            var n = await _connections.Stations.SearchServicesAsync(q, from, _cancel.Token);
            Status = $"Spansh answered with {n:#,0} {(n == 1 ? "station" : "stations")}. Newer information from the feed is kept where there is any.";
        }
        catch (PlotException ex)
        {
            Status = $"Spansh did not answer ({ex.Message}). The list shows the stations the app has kept.";
            StatusIsProblem = true;
        }
        catch (OperationCanceledException)
        {
            Status = "Stopped. The list shows the stations the app has kept.";
        }
        SetAsking(false);
        await SearchAsync();
    }

    private void SetAsking(bool on)
    {
        _isAsking = on;
        OnPropertyChanged(nameof(IsAsking));
        OnPropertyChanged(nameof(CanAskSpansh));
    }
}

/// <summary>A station with the service.</summary>
public sealed class ServiceRow : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static readonly (StationServices Flag, string Short, string Long)[] Shown =
    [
        (StationServices.InterstellarFactors, "IF", "Interstellar Factors"),
        (StationServices.UniversalCartographics, "UC", "Universal Cartographics"),
        (StationServices.VistaGenomics, "VG", "Vista Genomics"),
        (StationServices.Shipyard, "Shipyard", "Shipyard"),
        (StationServices.Outfitting, "Outfit", "Outfitting"),
        (StationServices.BlackMarket, "BM", "Black market"),
        (StationServices.Commodities, "Market", "Commodity market"),
        (StationServices.Refuel, "Fuel", "Refuel"),
        (StationServices.Repair, "Repair", "Repair"),
        (StationServices.Rearm, "Rearm", "Rearm"),
    ];

    public double? DistanceLy { get; }
    public double? ArrivalLs { get; }
    public char? Pad { get; }

    public ServiceRow(ServiceHit h, ServiceKind kind)
    {
        var s = h.Station;
        Station = s.Name;
        System = s.System;
        IsCarrier = s.IsFleetCarrier;
        TypeText = s.Type is { } t ? StationMarketViewModel.TypeName(t) : "Station type not known";
        DistanceText = TradeRoutesViewModel.Ly(h.DistanceLy);
        DistanceTip = h.DistanceLy is null ? "The system's position is not known yet" : "From where you are";
        ArrivalText = s.DistanceLs is { } ls ? ls.ToString("#,0", Inv) + " ls" : "?";
        PadText = s.Pad?.ToString() ?? "?";
        DistanceLy = h.DistanceLy;
        ArrivalLs = s.DistanceLs;
        Pad = s.Pad;
        EconomyText = s.Economy ?? "?";
        var parts = new List<string>();
        var tips = new List<string>();
        // What was searched for is not said again.
        if (kind.Trader != TraderKind.None) { }
        else if (s.Trader != TraderKind.None) { parts.Add($"{s.Trader} trader"); tips.Add($"{s.Trader} material trader"); }
        else if (s.Has(StationServices.MaterialTrader)) { parts.Add("Trader"); tips.Add("Material trader (kind not known)"); }
        if (kind.Broker != BrokerKind.None) { }
        else if (s.Broker != BrokerKind.None) { parts.Add($"{s.Broker} broker"); tips.Add($"{s.Broker} technology broker"); }
        else if (s.Has(StationServices.TechBroker)) { parts.Add("Broker"); tips.Add("Technology broker (kind not known)"); }
        foreach (var (flag, shortName, longName) in Shown)
        {
            if (!s.Has(flag) || flag == kind.Need) continue;
            parts.Add(shortName);
            tips.Add(longName);
        }
        ServicesText = parts.Count > 0 ? string.Join(" · ", parts) : "—";
        ServicesTip = tips.Count > 0 ? string.Join("\n", tips) : "No other services known";
        Updated = s.Updated;
        SourceText = s.Source switch { PriceSource.Own => "You", PriceSource.Eddn => "EDDN", _ => "Spansh" };
        AgeTip = (s.Source switch
        {
            PriceSource.Own => "From your own journal",
            PriceSource.Eddn => "From the EDDN feed (a commander docked there)",
            _ => "From Spansh",
        }) + (Updated == DateTimeOffset.MinValue ? "" : ", " + Updated.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv));
    }

    public string Station { get; }
    public string System { get; }
    public bool IsCarrier { get; }
    public string TypeText { get; }
    public string DistanceText { get; }
    public string DistanceTip { get; }
    public string ArrivalText { get; }
    public string PadText { get; }
    public string EconomyText { get; }
    public string ServicesText { get; }
    public string ServicesTip { get; }
    public DateTimeOffset Updated { get; }
    public string SourceText { get; }
    public string AgeTip { get; }
    public string AgeText => Updated == DateTimeOffset.MinValue ? "unknown" : Format.Ago(Updated);
    public bool IsOld => DateTimeOffset.UtcNow - Updated > TimeSpan.FromDays(31);
    public bool IsStale => DateTimeOffset.UtcNow - Updated > TimeSpan.FromDays(365);

    public void Tick()
    {
        OnPropertyChanged(nameof(AgeText));
        OnPropertyChanged(nameof(IsOld));
        OnPropertyChanged(nameof(IsStale));
    }
}
