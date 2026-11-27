using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Navigation;
using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Market;
using EdVektor.Services.Spansh;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Economy › Colonisation and its tabs: Constructions (the depots and what they still need), Where to buy (the
/// nearest sellers of each commodity a depot needs) and Claims &amp; deliveries. The chosen depot, hidden depots, the
/// filters and the last search are saved between runs.
/// </summary>
public sealed class ColonisationViewModel : ObservableObject, IPageTabs
{
    public const string ConstructionsTab = "constructions";
    public const string ShoppingTab = "shopping";
    public const string ClaimsTab = "claims";
    private const string StateFile = "colonisation.json";

    /// <summary>Hold size assumed for trips when the journal has not said (no Loadout yet).</summary>
    public const long DefaultHold = 100;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly ColonisationService _colonisation;
    private readonly MarketService? _market;
    private readonly Connections? _connections;
    private readonly Action? _openConnections;
    private readonly SettingsStore? _settings;
    private readonly HashSet<long> _hidden;
    private PageTabViewModel _tab;
    private long? _selectedId;
    private bool _showVisited;
    private bool _showHidden;
    private bool _showDone;
    private string _maxDistance;
    private bool _largePad;
    private bool _carriers;
    private bool _askSpansh;
    private PriceAge _age;
    private long? _shoppingFor;
    private DateTimeOffset? _searchedAt;
    private string? _searchedFrom;
    private bool _isRunning;
    private string _status = "";
    private bool _statusIsProblem;
    private CancellationTokenSource? _cancel;
    private int _run;

    public ColonisationViewModel(ColonisationService colonisation, MarketService? market = null, Connections? connections = null,
        Action? openConnections = null, SettingsStore? settings = null)
    {
        _colonisation = colonisation;
        _market = market;
        _connections = connections;
        _openConnections = openConnections;
        _settings = settings;
        var saved = SavedState.Load<Saved>(StateFile);
        _hidden = [.. saved?.Hidden ?? []];
        _selectedId = saved?.Selected;
        _showVisited = saved?.ShowVisited ?? false;
        _showHidden = saved?.ShowHidden ?? false;
        _showDone = saved?.ShowDone ?? false;
        _maxDistance = saved?.MaxDistance ?? "100";
        _largePad = saved?.LargePad ?? true;
        _carriers = saved?.Carriers ?? true;
        _askSpansh = saved?.AskSpansh ?? true;
        _age = saved?.Age ?? PriceAge.Week;
        _shoppingFor = saved?.ShoppingFor;
        _searchedAt = saved?.SearchedAt;
        _searchedFrom = saved?.SearchedFrom;
        foreach (var s in saved?.Suppliers ?? []) Suppliers.Add(new SupplierRow(s));
        foreach (var s in saved?.Stops ?? []) Stops.Add(new OneStopRow(s));

        Tabs =
        [
            new(ConstructionsTab, "Constructions", "The construction sites you work on and the commodities they still need.", Select),
            new(ShoppingTab, "Where to buy", "The nearest stations that sell what a construction site still needs.", Select),
            new(ClaimsTab, "Claims & deliveries", "The systems you claimed and everything you delivered.", Select),
        ];
        var tab = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Colonisation));
        _tab = Tabs.FirstOrDefault(t => t.Key == tab) ?? Tabs[0];
        _tab.IsSelected = true;
        Ages =
        [
            new("Any age", () => Age == PriceAge.Any, () => Age = PriceAge.Any),
            new("1 day", () => Age == PriceAge.Day, () => Age = PriceAge.Day),
            new("1 week", () => Age == PriceAge.Week, () => Age = PriceAge.Week),
            new("1 month", () => Age == PriceAge.Month, () => Age = PriceAge.Month),
        ];
        ToggleVisitedCommand = new RelayCommand(() => ShowVisited = !ShowVisited);
        ToggleHiddenCommand = new RelayCommand(() => ShowHidden = !ShowHidden);
        ToggleDoneCommand = new RelayCommand(() => ShowDone = !ShowDone);
        WhereToBuyCommand = new RelayCommand(() =>
        {
            if (Selected is { } d) ShoppingDepot = ShoppingChoices.FirstOrDefault(c => c.MarketId == d.Depot.MarketId) ?? ShoppingDepot;
            Select(Tabs[1]);
        });
        HideSelectedCommand = new RelayCommand(() => { if (Selected is { } d) Hide(d, true); });
        ShowSelectedCommand = new RelayCommand(() => { if (Selected is { } d) Hide(d, false); });
        SearchCommand = new RelayCommand(() => _ = SearchAsync());
        CancelCommand = new RelayCommand(() => _cancel?.Cancel());
        OpenConnectionsCommand = new RelayCommand(() => _openConnections?.Invoke());

        colonisation.Changed += Rebuild;
        if (market is not null) market.Changed += RefreshHold;
        if (connections is not null) connections.Changed += () => OnPropertyChanged(nameof(SpanshOff));
        Rebuild();
    }

    private sealed record Saved(long? Selected, long[]? Hidden, bool ShowVisited, bool ShowHidden, bool ShowDone,
        string MaxDistance, bool LargePad, bool Carriers, bool AskSpansh, PriceAge Age, long? ShoppingFor,
        DateTimeOffset? SearchedAt, string? SearchedFrom, List<SupplierRow.Data>? Suppliers, List<OneStopRow.Data>? Stops);

    public IReadOnlyList<PageTabViewModel> Tabs { get; }
    public bool IsConstructionsTab => _tab.Key == ConstructionsTab;
    public bool IsShoppingTab => _tab.Key == ShoppingTab;
    public bool IsClaimsTab => _tab.Key == ClaimsTab;

    public bool IsLoading => !_colonisation.IsReady;
    private ColonisationTracker Tracker => _colonisation.Tracker;

    // ---- Constructions ---------------------------------------------------------------------

    /// <summary>Your constructions, then (when shown) the depots you only docked at, then (when shown) the hidden ones.</summary>
    public ObservableCollection<DepotRow> Depots { get; } = [];
    public ObservableCollection<ResourceRow> Resources { get; } = [];

    public bool HasAnything => !IsLoading && Tracker.Depots.Count + Tracker.Claims.Count + Tracker.Deliveries.Count > 0;
    public bool HasNothing => !IsLoading && !HasAnything;
    public bool HasDepots => !IsLoading && Tracker.Depots.Count > 0;
    public bool HasNoDepots => !IsLoading && Tracker.Depots.Count == 0;

    public DepotRow? Selected
    {
        get => Depots.FirstOrDefault(d => d.Depot.MarketId == _selectedId);
        set
        {
            if (value is null || value.Depot.MarketId == _selectedId) return;
            _selectedId = value.Depot.MarketId;
            Save();
            ShowSelected();
        }
    }

    public bool HasSelected => Selected is not null;
    public bool HasNoSelected => !IsLoading && HasDepots && Selected is null;

    public int VisitedCount { get; private set; }
    public int HiddenCount { get; private set; }
    public bool HasVisited => VisitedCount > 0;
    public bool HasHidden => HiddenCount > 0;
    public bool HasNoYours { get; private set; }

    public bool ShowVisited { get => _showVisited; set { if (Set(ref _showVisited, value)) { Save(); Rebuild(); } } }
    public bool ShowHidden { get => _showHidden; set { if (Set(ref _showHidden, value)) { Save(); Rebuild(); } } }
    public bool ShowDone { get => _showDone; set { if (Set(ref _showDone, value)) { Save(); ShowSelected(); } } }
    public string VisitedToggleText => (_showVisited ? "▾ " : "▸ ") + $"Depots you only docked at ({VisitedCount})";
    public string HiddenToggleText => (_showHidden ? "▾ " : "▸ ") + $"Hidden ({HiddenCount})";
    public string DoneToggleText => (_showDone ? "Hide " : "Show ") + $"delivered ({DoneCount})";
    public int DoneCount { get; private set; }
    public bool HasDone => DoneCount > 0;

    public RelayCommand ToggleVisitedCommand { get; }
    public RelayCommand ToggleHiddenCommand { get; }
    public RelayCommand ToggleDoneCommand { get; }
    public RelayCommand WhereToBuyCommand { get; }
    public RelayCommand HideSelectedCommand { get; }
    public RelayCommand ShowSelectedCommand { get; }
    public bool SelIsHidden => Selected?.IsHidden == true;
    public bool SelIsShown => Selected is { IsHidden: false };

    public string ActiveText { get; private set; } = "";
    public string ActiveDetail { get; private set; } = "";
    public string NeededText { get; private set; } = "";
    public string NeededDetail { get; private set; } = "";
    public string HoldText { get; private set; } = "";
    public string HoldDetail { get; private set; } = "";
    public string DeliveredText { get; private set; } = "";
    public string DeliveredDetail { get; private set; } = "";

    // The chosen depot.
    public string SelTitle { get; private set; } = "";
    public string SelSystem { get; private set; } = "";
    public string SelKindText { get; private set; } = "";
    public string SelProgressText { get; private set; } = "";
    public double SelProgress { get; private set; }
    public string SelRemainingText { get; private set; } = "";
    public string SelRemainingDetail { get; private set; } = "";
    public string SelTripsText { get; private set; } = "";
    public string SelTripsDetail { get; private set; } = "";
    public string SelPaysText { get; private set; } = "";
    public string SelPaysDetail { get; private set; } = "";
    public string SelStaleText { get; private set; } = "";
    public bool SelIsComplete { get; private set; }
    public bool SelIsFailed { get; private set; }
    public bool SelIsStale { get; private set; }
    public bool SelCanBuy { get; private set; }
    public bool SelHasResources => Resources.Count > 0;
    public bool SelHasNoResources => HasSelected && Resources.Count == 0;
    public string SelNoResourcesText { get; private set; } = "";

    // ---- Where to buy ----------------------------------------------------------------------

    public ObservableCollection<DepotChoice> ShoppingChoices { get; } = [];

    public DepotChoice? ShoppingDepot
    {
        get => ShoppingChoices.FirstOrDefault(c => c.MarketId == _shoppingFor);
        set
        {
            if (value is null || value.MarketId == _shoppingFor) return;
            _shoppingFor = value.MarketId;
            Suppliers.Clear();
            Stops.Clear();
            _searchedAt = null;
            _searchedFrom = null;
            Status = "";
            Save();
            OnPropertyChanged();
            RaiseShopping();
        }
    }

    public bool HasShoppingChoices => ShoppingChoices.Count > 0;
    public bool HasNoShoppingChoices => !IsLoading && ShoppingChoices.Count == 0;

    public ObservableCollection<SupplierRow> Suppliers { get; } = [];
    public ObservableCollection<OneStopRow> Stops { get; } = [];
    public IReadOnlyList<SegmentChoice> Ages { get; }

    public string MaxDistance { get => _maxDistance; set { if (Set(ref _maxDistance, value ?? "")) Save(); } }
    public bool LargePad { get => _largePad; set { if (Set(ref _largePad, value)) Save(); } }
    public bool Carriers { get => _carriers; set { if (Set(ref _carriers, value)) Save(); } }
    public bool AskSpansh { get => _askSpansh; set { if (Set(ref _askSpansh, value)) Save(); } }

    public PriceAge Age
    {
        get => _age;
        set
        {
            if (!Set(ref _age, value)) return;
            Save();
            foreach (var a in Ages) a.Refresh();
        }
    }

    public bool IsRunning { get => _isRunning; private set { if (Set(ref _isRunning, value)) OnPropertyChanged(nameof(CanSearch)); } }
    public bool CanSearch => !IsRunning && ShoppingDepot is not null;
    public string Status { get => _status; private set { if (Set(ref _status, value)) OnPropertyChanged(nameof(HasStatus)); } }
    public bool StatusIsProblem { get => _statusIsProblem; private set => Set(ref _statusIsProblem, value); }
    public bool HasStatus => _status.Length > 0;
    public bool SpanshOff => _connections is { Config.SpanshLookups: false };

    public bool HasSuppliers => Suppliers.Count > 0;
    public bool HasStops => Stops.Count > 0;
    public bool HasNoSearch => ShoppingDepot is not null && _searchedAt is null && !IsRunning;
    public string SearchedText => _searchedAt is { } t
        ? $"Searched {Format.Ago(t)}" + (_searchedFrom is { } f ? $" around {f}" : "")
        : "";
    public string BookText => _market is null ? "" :
        $"{_market.Prices.MarketCount:#,0} markets known · {_market.Prices.SystemCount:#,0} system positions";

    public RelayCommand SearchCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand OpenConnectionsCommand { get; }

    // ---- Claims & deliveries ---------------------------------------------------------------

    public ObservableCollection<ClaimRow> Claims { get; } = [];
    public ObservableCollection<DeliveryRow> Deliveries { get; } = [];
    public ObservableCollection<DeliveredTotalRow> DeliveredTotals { get; } = [];
    public bool HasClaims => Claims.Count > 0;
    public bool HasNoClaims => !IsLoading && Claims.Count == 0;
    public bool HasDeliveries => Deliveries.Count > 0;
    public bool HasNoDeliveries => !IsLoading && Deliveries.Count == 0;
    public string DeliveriesTitle { get; private set; } = "";

    // ---- Work ------------------------------------------------------------------------------

    internal void Hide(DepotRow row, bool hide)
    {
        if (hide) _hidden.Add(row.Depot.MarketId);
        else _hidden.Remove(row.Depot.MarketId);
        Save();
        Rebuild();
    }

    private void Save() => SavedState.Save(StateFile, new Saved(_selectedId, [.. _hidden], _showVisited, _showHidden, _showDone,
        _maxDistance, _largePad, _carriers, _askSpansh, _age, _shoppingFor, _searchedAt, _searchedFrom,
        [.. Suppliers.Select(s => s.Saved)], [.. Stops.Select(s => s.Saved)]));

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsConstructionsTab));
        OnPropertyChanged(nameof(IsShoppingTab));
        OnPropertyChanged(nameof(IsClaimsTab));
        OnPropertyChanged(nameof(BookText));
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Colonisation)] = tab.Key;
        _settings.Save();
    }

    private void Rebuild()
    {
        var now = DateTimeOffset.UtcNow;
        Depots.Clear();
        Claims.Clear();
        Deliveries.Clear();
        DeliveredTotals.Clear();
        ShoppingChoices.Clear();
        VisitedCount = HiddenCount = 0;
        HasNoYours = false;
        if (!IsLoading)
        {
            var t = Tracker;
            var all = t.Depots.Values
                .Select(d => (Depot: d, Inv: t.InvolvementOf(d)))
                // Up to date first, then out of date, then finished; the latest visit first in each.
                .OrderBy(x => x.Depot.IsFinished).ThenBy(x => x.Depot.IsStale(now)).ThenByDescending(x => x.Depot.Updated)
                .ToList();
            var hidden = all.Where(x => _hidden.Contains(x.Depot.MarketId)).ToList();
            var shown = all.Where(x => !_hidden.Contains(x.Depot.MarketId)).ToList();
            var yours = shown.Where(x => x.Inv != Involvement.Visited).ToList();
            var visited = shown.Where(x => x.Inv == Involvement.Visited).ToList();
            VisitedCount = visited.Count;
            HiddenCount = hidden.Count;
            HasNoYours = yours.Count == 0;
            foreach (var (d, inv) in yours) Depots.Add(new DepotRow(d, inv, false, now, this));
            if (_showVisited) foreach (var (d, inv) in visited) Depots.Add(new DepotRow(d, inv, false, now, this));
            if (_showHidden) foreach (var (d, inv) in hidden) Depots.Add(new DepotRow(d, inv, true, now, this));

            // The chosen depot stays chosen while it is listed; otherwise the first of yours (or the first listed).
            if (Selected is null && Depots.FirstOrDefault() is { } first) _selectedId = first.Depot.MarketId;

            foreach (var (d, _) in shown.Where(x => !x.Depot.IsFinished && x.Depot.RemainingTons > 0))
                ShoppingChoices.Add(new DepotChoice(d.MarketId, Title(d) + (d.System.Length > 0 ? "  ·  " + d.System : "")));
            if (ShoppingDepot is null && ShoppingChoices.Count > 0)
            {
                _shoppingFor = ShoppingChoices.FirstOrDefault(c => c.MarketId == _selectedId)?.MarketId ?? ShoppingChoices[0].MarketId;
                Suppliers.Clear();
                Stops.Clear();
                _searchedAt = null;
            }

            foreach (var c in t.Claims.AsEnumerable().Reverse()) Claims.Add(new ClaimRow(c, t));
            foreach (var d in t.Deliveries.AsEnumerable().Reverse().Take(500)) Deliveries.Add(new DeliveryRow(d));
            foreach (var g in t.Deliveries.GroupBy(d => d.Symbol, StringComparer.OrdinalIgnoreCase)
                         .Select(g => (Name: g.Last().Name, Tons: g.Sum(d => d.Tons), Times: g.Count()))
                         .OrderByDescending(g => g.Tons))
                DeliveredTotals.Add(new DeliveredTotalRow(g.Name, g.Tons, g.Times));
            var total = t.Deliveries.Sum(d => d.Tons);
            var depots = t.Deliveries.Select(d => d.MarketId).Distinct().Count();
            DeliveriesTitle = t.Deliveries.Count == 0 ? "" :
                $"{total:#,0} t to {depots:#,0} {(depots == 1 ? "depot" : "depots")}";
        }
        Summarise(now);
        ShowSelected();
        OnPropertyChanged(string.Empty);
    }

    private long HoldOf(string symbol) =>
        _market?.Trade.Hold?.Where(c => c.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase)).Sum(c => c.Count - c.MissionCount) ?? 0;

    private long Capacity => _market?.Trade.CargoCapacity is { } c and > 0 ? c : DefaultHold;
    private bool CapacityKnown => _market?.Trade.CargoCapacity is > 0;

    private void Summarise(DateTimeOffset now)
    {
        if (IsLoading) return;
        var t = Tracker;
        var active = t.Active(now).Where(d => !_hidden.Contains(d.MarketId)).ToList();
        ActiveText = active.Count.ToString(Inv);
        ActiveDetail = active.Count == 0 ? "None under way" : $"{active.Count(d => t.InvolvementOf(d) == Involvement.Claimed)} in systems you claimed";
        var needed = active.Sum(d => d.RemainingTons);
        NeededText = needed.ToString("#,0", Inv) + " t";
        NeededDetail = active.Count == 0 ? "" : $"{Trips(needed)} trips with a {Capacity:#,0} t hold" + (CapacityKnown ? "" : " (assumed)");
        var symbols = active.SelectMany(d => d.Resources.Where(r => r.Remaining > 0).Select(r => r.Symbol)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hold = symbols.Sum(HoldOf);
        HoldText = hold.ToString("#,0", Inv) + " t";
        HoldDetail = _market?.Trade.Hold is null ? "Your hold is not known yet" : hold == 0 ? "Nothing the depots need" : "Of what your constructions need";
        var delivered = t.Deliveries.Sum(d => d.Tons);
        DeliveredText = delivered.ToString("#,0", Inv) + " t";
        DeliveredDetail = t.Deliveries.Count == 0 ? "Nothing delivered yet" : $"To {t.Deliveries.Select(d => d.MarketId).Distinct().Count():#,0} depots · last {Format.Ago(t.Deliveries[^1].Time)}";
    }

    private long Trips(long tons) => tons <= 0 ? 0 : (tons + Capacity - 1) / Capacity;

    private void RefreshHold()
    {
        if (IsLoading) return;
        Summarise(DateTimeOffset.UtcNow);
        ShowSelected();
        foreach (var s in Suppliers) s.SetHold(HoldOf(s.Saved.Symbol));
        OnPropertyChanged(nameof(HoldText));
        OnPropertyChanged(nameof(HoldDetail));
        OnPropertyChanged(nameof(NeededDetail));
        OnPropertyChanged(nameof(SelTripsText));
        OnPropertyChanged(nameof(BookText));
    }

    private void ShowSelected()
    {
        Resources.Clear();
        DoneCount = 0;
        var row = Selected;
        foreach (var d in Depots) d.IsSelected = d == row;
        if (row is not null)
        {
            var d = row.Depot;
            var now = DateTimeOffset.UtcNow;
            SelTitle = Title(d);
            SelSystem = d.System;
            SelKindText = $"{KindText(d.Kind)} · {row.WhoseText} · updated {Format.Ago(d.Updated)}";
            SelProgress = Math.Clamp(d.Progress, 0, 1);
            SelProgressText = (d.Progress * 100).ToString("0.0", Inv) + "%";
            SelRemainingText = d.RemainingTons.ToString("#,0", Inv) + " t";
            SelRemainingDetail = $"of {d.RequiredTons:#,0} t";
            SelTripsText = Trips(d.RemainingTons).ToString("#,0", Inv);
            SelTripsDetail = $"With a {Capacity:#,0} t hold" + (CapacityKnown ? "" : " (assumed)");
            SelPaysText = Format.CreditsShort(d.RemainingPayment);
            SelPaysDetail = d.DeliveredTons > 0 ? $"You delivered {d.DeliveredTons:#,0} t" : "For the rest, delivered";
            SelIsComplete = d.Complete;
            SelIsFailed = d.Failed;
            SelIsStale = d.IsStale(now);
            SelStaleText = SelIsStale
                ? $"Not updated for {(int)(now - d.Updated).TotalDays} days. " + (d.Kind == DepotKind.ColonisationShip
                    ? "A colonisation ship has four weeks to be finished, so this one has been finished or has expired by now."
                    : "The game updates a depot only while you are docked there, so it may have moved on or been finished since.")
                  + " Dock there to update it, or hide it."
                : "";
            SelCanBuy = !d.IsFinished && d.RemainingTons > 0 && !(SelIsStale && d.Kind == DepotKind.ColonisationShip);
            var list = d.Resources.OrderBy(r => r.IsDone).ThenByDescending(r => r.Remaining).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
            DoneCount = list.Count(r => r.IsDone);
            foreach (var r in list.Where(r => _showDone || !r.IsDone))
                Resources.Add(new ResourceRow(r, HoldOf(r.Symbol), d.Delivered.GetValueOrDefault(r.Symbol)));
            SelNoResourcesText = d.Resources.Count == 0
                ? "The depot's shopping list is not in your journal yet: open the construction screen at the depot and it appears here."
                : d.IsFinished ? "Finished: nothing more is needed." : "Everything is delivered.";
        }
        OnPropertyChanged(string.Empty);
    }

    internal static string Title(Depot d) => d.Station.Length > 0 ? d.Station
        : d.Kind == DepotKind.ColonisationShip ? "Colonisation ship" : "Construction site";

    internal static string KindText(DepotKind kind) => kind switch
    {
        DepotKind.ColonisationShip => "Colonisation ship (the system's first port)",
        DepotKind.Orbital => "Orbital construction site",
        DepotKind.Surface => "Planetary construction site",
        _ => "Construction site",
    };

    private void RaiseShopping()
    {
        OnPropertyChanged(nameof(HasSuppliers));
        OnPropertyChanged(nameof(HasStops));
        OnPropertyChanged(nameof(HasNoSearch));
        OnPropertyChanged(nameof(SearchedText));
        OnPropertyChanged(nameof(CanSearch));
        OnPropertyChanged(nameof(BookText));
    }

    /// <summary>Looks through the kept prices for each commodity the depot needs, then (when on) asks Spansh and looks again.</summary>
    public async Task SearchAsync()
    {
        if (_market is null || ShoppingDepot is not { } choice || !Tracker.Depots.TryGetValue(choice.MarketId, out var depot)) return;
        var needs = depot.Resources.Where(r => r.Remaining > 0).OrderByDescending(r => r.Remaining).ToList();
        if (needs.Count == 0) { Status = "The depot needs nothing more."; StatusIsProblem = false; return; }
        var book = _market.Prices;
        var origin = depot.Position ?? (depot.System.Length > 0 ? book.PositionOf(depot.System) : null)
            ?? (depot.System.Length > 0 && _market.Trade.Positions.TryGetValue(depot.System, out var p) ? p : null);
        var from = depot.System.Length > 0 && origin is not null ? depot.System : null;
        if (origin is null)
        {
            origin = _market.Trade.Position;
            from = _market.Trade.System;
        }
        var max = double.TryParse(_maxDistance, NumberStyles.Float, Inv, out var dist) && dist > 0 ? dist : 0;
        TimeSpan? age = _age switch { PriceAge.Day => TimeSpan.FromDays(1), PriceAge.Week => TimeSpan.FromDays(7), PriceAge.Month => TimeSpan.FromDays(31), _ => null };
        var hold = Capacity;
        var supply = new SupplyQuery(needs, origin, max, hold, _largePad, _carriers, age);
        var queries = needs.Select(supply.For).ToList();
        var run = ++_run;
        _cancel?.Cancel();
        _cancel = new CancellationTokenSource();
        var token = _cancel.Token;
        IsRunning = true;
        StatusIsProblem = false;
        Status = "Looking through the prices the app has kept…";
        if (_connections is not null && !_connections.PricesLoaded.IsCompleted) await _connections.PricesLoaded;
        var found = await Task.Run(() => Suppliers_(book, supply));
        if (run != _run) return;
        Show(found, from);

        string done;
        var problem = false;
        if (!_askSpansh) done = "Prices the app has kept (your own markets, the EDDN feed and earlier Spansh answers).";
        else if (SpanshOff || _connections is null) done = "Spansh is off in Connections: these are the prices the app has kept.";
        else if (from is null) done = "Where the construction site is in the galaxy is not known yet, so Spansh was not asked.";
        else
        {
            var answered = 0;
            var failed = 0;
            try
            {
                for (var i = 0; i < queries.Count; i++)
                {
                    Status = $"Asking Spansh about {needs[i].Name} ({i + 1} of {queries.Count})…";
                    try
                    {
                        answered += await _connections.Stations.SearchAsync(queries[i], from, nearestFirst: true, token);
                    }
                    catch (PlotException)
                    {
                        // One commodity Spansh does not know (or a hiccup) does not stop the rest; three in a row do.
                        if (++failed >= 3 && answered == 0) throw;
                    }
                }
                found = await Task.Run(() => Suppliers_(book, supply));
                if (run != _run) return;
                Show(found, from);
                done = answered == 0 ? "Spansh knew of no more markets." : $"Spansh answered with {answered:#,0} markets; newer prices from the feed are kept where there are any.";
            }
            catch (OperationCanceledException)
            {
                done = "Stopped. These are the prices the app has kept.";
            }
            catch (PlotException ex)
            {
                done = $"Spansh did not answer ({ex.Message}). These are the prices the app has kept.";
                problem = true;
            }
        }
        if (run != _run) return;
        IsRunning = false;
        Status = done;
        StatusIsProblem = problem;
        RaiseShopping();
    }

    private sealed record Found(List<SupplierRow.Data> Suppliers, List<OneStopRow.Data> Stops);

    /// <summary>The nearest seller of each commodity, and the stations that sell the most of the list.</summary>
    private static Found Suppliers_(PriceBook book, SupplyQuery q)
    {
        var plan = book.FindSuppliers(q);
        var rows = plan.Supplies.Select(s =>
        {
            var best = s.Nearest;
            var others = string.Join("\n", s.Sellers.Skip(1).Select(o =>
                $"{o.Market.Station} · {o.Market.System}" + (o.DistanceLy is { } d ? $" ({d.ToString("0.0", CultureInfo.InvariantCulture)} ly)" : "")));
            return new SupplierRow.Data(s.Need.Symbol, s.Need.Name, s.Need.Remaining,
                best?.Market.Station, best?.Market.System, best?.DistanceLy, best?.Row.Buy ?? 0, best?.Row.Stock ?? 0,
                best?.Market.Updated, best?.Market.IsFleetCarrier ?? false, best?.Market.Pad, others.Length > 0 ? others : null);
        }).ToList();
        var stops = plan.Stops.Select(s => new OneStopRow.Data(s.Market.Station, s.Market.System, s.DistanceLy, s.Items.Count, q.Needs.Count,
            s.Tons, s.Market.Updated, s.Market.IsFleetCarrier, string.Join(", ", s.Items.Select(x => x.Need.Name)))).ToList();
        return new Found(rows, stops);
    }

    private void Show(Found found, string? from)
    {
        Suppliers.Clear();
        Stops.Clear();
        foreach (var s in found.Suppliers)
        {
            var row = new SupplierRow(s);
            row.SetHold(HoldOf(s.Symbol));
            Suppliers.Add(row);
        }
        foreach (var s in found.Stops) Stops.Add(new OneStopRow(s));
        _searchedAt = DateTimeOffset.UtcNow;
        _searchedFrom = from;
        Save();
        RaiseShopping();
    }
}

/// <summary>A depot in the list on Constructions.</summary>
public sealed class DepotRow : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private bool _isSelected;

    public DepotRow(Depot depot, Involvement involvement, bool hidden, DateTimeOffset now, ColonisationViewModel owner)
    {
        Depot = depot;
        Involvement = involvement;
        IsHidden = hidden;
        IsStale = depot.IsStale(now);
        SelectCommand = new RelayCommand(() => owner.Selected = this);
    }

    public Depot Depot { get; }
    public Involvement Involvement { get; }
    public bool IsHidden { get; }
    public bool IsShown => !IsHidden;
    public bool IsStale { get; }
    public RelayCommand SelectCommand { get; }

    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    public string Title => ColonisationViewModel.Title(Depot);
    public string System => Depot.System;
    public bool HasSystem => Depot.System.Length > 0;
    public bool IsShip => Depot.Kind == DepotKind.ColonisationShip;
    public bool IsComplete => Depot.Complete;
    public bool IsFailed => Depot.Failed;
    public bool IsOutOfDate => IsStale;
    public bool IsVisited => Involvement == Involvement.Visited;
    public bool IsClaimed => Involvement == Involvement.Claimed;
    public double Progress => Math.Clamp(Depot.Progress, 0, 1);
    public string ProgressText => (Depot.Progress * 100).ToString("0.0", Inv) + "%";
    public string RemainingText => Depot.IsFinished ? "" : Depot.RemainingTons.ToString("#,0", Inv) + " t left";
    public string UpdatedText => "updated " + Format.Ago(Depot.Updated);

    public string WhoseText => Involvement switch
    {
        Involvement.Claimed => "in a system you claimed",
        Involvement.Contributed => $"you delivered {Depot.DeliveredTons:#,0} t",
        _ => "you only docked here",
    };
}

/// <summary>One commodity the chosen depot asks for.</summary>
public sealed class ResourceRow
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly long _hold;

    public ResourceRow(DepotResource r, long hold, long delivered)
    {
        Symbol = r.Symbol;
        Name = r.Name;
        IsDone = r.IsDone;
        Progress = r.Progress;
        NeededText = r.IsDone ? "Done" : r.Remaining.ToString("#,0", Inv);
        ProvidedText = $"{r.Provided:#,0} / {r.Required:#,0}";
        PaymentText = r.Payment > 0 ? r.Payment.ToString("#,0", Inv) : "—";
        DeliveredText = delivered > 0 ? delivered.ToString("#,0", Inv) : "";
        Remaining = r.Remaining;
        _hold = hold;
    }

    public string Symbol { get; }
    public string Name { get; }
    public bool IsDone { get; }
    public bool IsOpen => !IsDone;
    public long Remaining { get; }
    public double Progress { get; }
    public string NeededText { get; }
    public string ProvidedText { get; }
    public string PaymentText { get; }
    public string DeliveredText { get; }
    public string HoldText => _hold > 0 ? _hold.ToString("#,0", CultureInfo.InvariantCulture) : "—";
    public bool HasHold => _hold > 0 && !IsDone;
    public bool HasNoHold => !HasHold;

    /// <summary>What you carry covers all the depot still needs of it.</summary>
    public bool HoldCovers => HasHold && _hold >= Remaining;
}

/// <summary>A depot to shop for (Where to buy).</summary>
public sealed record DepotChoice(long MarketId, string Label)
{
    public override string ToString() => Label;
}

/// <summary>The nearest seller of one commodity a depot needs.</summary>
public sealed class SupplierRow : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private long _hold;

    public sealed record Data(string Symbol, string Name, long Needed, string? Station, string? System, double? DistanceLy,
        long Price, long Stock, DateTimeOffset? Updated, bool IsCarrier, char? Pad, string? Others);

    public SupplierRow(Data d) => Saved = d;

    public Data Saved { get; }
    public string Name => Saved.Name;
    public string NeededText => Saved.Needed.ToString("#,0", Inv);
    public string HoldText => _hold > 0 ? _hold.ToString("#,0", Inv) : "—";
    public bool HasHold => _hold > 0;
    public bool HasSeller => Saved.Station is not null;
    public bool HasNoSeller => !HasSeller;
    public string Station => Saved.Station ?? "";
    public string System => Saved.System ?? "";
    public bool IsCarrier => Saved.IsCarrier;
    public string DistanceText => Saved.DistanceLy is { } d ? d.ToString("0.0", Inv) + " ly" : "";
    public string PriceText => HasSeller ? Saved.Price.ToString("#,0", Inv) : "";
    public string StockText => HasSeller ? Saved.Stock.ToString("#,0", Inv) : "";
    public bool StockShort => HasSeller && Saved.Stock < Saved.Needed;
    public string AgeText => Saved.Updated is { } t ? Format.Ago(t) : "";
    public string PadText => Saved.Pad is { } p ? p.ToString() : "";
    public string OthersTip => Saved.Others is { } o ? "Also sold at:\n" + o : "No other seller found";

    internal void SetHold(long hold)
    {
        if (_hold == hold) return;
        _hold = hold;
        OnPropertyChanged(nameof(HoldText));
        OnPropertyChanged(nameof(HasHold));
    }
}

/// <summary>A station that sells several of the commodities on a depot's list.</summary>
public sealed class OneStopRow(OneStopRow.Data d)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public sealed record Data(string Station, string System, double? DistanceLy, int Covers, int Of, long Tons, DateTimeOffset Updated,
        bool IsCarrier, string Commodities);

    public Data Saved { get; } = d;
    public string Station => Saved.Station;
    public string System => Saved.System;
    public bool IsCarrier => Saved.IsCarrier;
    public string CoversText => $"{Saved.Covers} of {Saved.Of}";
    public string TonsText => Saved.Tons.ToString("#,0", Inv) + " t";
    public string DistanceText => Saved.DistanceLy is { } x ? x.ToString("0.0", Inv) + " ly" : "";
    public string AgeText => Format.Ago(Saved.Updated);
    public string Commodities => Saved.Commodities;
}

/// <summary>A system you claimed.</summary>
public sealed class ClaimRow(Claim claim, ColonisationTracker tracker)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public string System { get; } = claim.System.Length > 0 ? claim.System : "Unknown system";
    public string ClaimedText { get; } = "Claimed " + claim.Claimed.ToLocalTime().ToString("yyyy-MM-dd", Inv);
    public bool HasBeacon { get; } = claim.BeaconDeployed is not null;
    public bool IsReleased { get; } = claim.IsReleased;
    public string BeaconTip { get; } = claim.BeaconDeployed is { } b ? "Beacon deployed " + b.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv) : "";
    public string ReleasedTip { get; } = claim.Released is { } r ? "Released " + r.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv) : "";

    /// <summary>The depots in the system, as far as you have seen them.</summary>
    public string DepotsText { get; } = DepotsIn(claim, tracker);

    public bool HasDepots => DepotsText.Length > 0;

    private static string DepotsIn(Claim c, ColonisationTracker t)
    {
        var depots = t.Depots.Values.Where(d => c.SystemAddress != 0 ? d.SystemAddress == c.SystemAddress : d.System.Equals(c.System, StringComparison.OrdinalIgnoreCase)).ToList();
        if (depots.Count == 0) return "";
        var done = depots.Count(d => d.Complete);
        return $"{depots.Count} {(depots.Count == 1 ? "construction" : "constructions")} seen · {done} finished";
    }
}

/// <summary>One delivery.</summary>
public sealed class DeliveryRow(Delivery d)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public string WhenText { get; } = d.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv);
    public string Name { get; } = d.Name;
    public string TonsText { get; } = d.Tons.ToString("#,0", Inv) + " t";
    public string Station { get; } = d.Station;
    public string System { get; } = d.System;
    public bool HasStation => Station.Length > 0;
    public bool HasSystem => System.Length > 0;
}

/// <summary>All you delivered of one commodity.</summary>
public sealed class DeliveredTotalRow(string name, long tons, int times)
{
    public string Name { get; } = name;
    public string TonsText { get; } = tons.ToString("#,0", CultureInfo.InvariantCulture) + " t";
    public string TimesText { get; } = $"{times:#,0} {(times == 1 ? "delivery" : "deliveries")}";
}
