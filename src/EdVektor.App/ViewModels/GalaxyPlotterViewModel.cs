using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json.Nodes;
using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Spansh;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Navigation → Galaxy plotter: Spansh's galaxy ("exact") plotter for the ship you are flying, from its Loadout in
/// the journal. The route can be flown: it then takes the game route's place under Current route.
/// </summary>
public sealed class GalaxyPlotterViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly RouteService _routes;
    private readonly JournalService _journal;
    private readonly Connections _connections;
    private readonly Action _showRoute;
    private CancellationTokenSource? _plotting;

    private string _from = "";
    private string _to = "";
    private string _cargo = "0";
    private string _reserve = "0";
    private bool _useSupercharge = true;
    private bool _alreadySupercharged;
    private bool _excludeSecondary;
    private bool _refuelEveryScoopable = true;
    private ChoiceItem<InjectionUse> _injections;
    private ChoiceItem<GalaxyAlgorithm> _algorithm;
    private ChoiceItem<int> _maxTime;
    private ShipProfile? _ship;
    private string? _shipProblem;
    private string _error = "";
    private string _progressText = "";
    private double _progress;
    private GalaxyRoute? _route;
    private bool _showForm = true;

    public GalaxyPlotterViewModel(RouteService routes, JournalService journal, Connections connections, Action showRoute, Action openAccounts)
    {
        OpenAccountsCommand = new RelayCommand(openAccounts);
        connections.Changed += () =>
        {
            OnPropertyChanged(nameof(SpanshOff));
            OnPropertyChanged(nameof(CanPlot));
        };
        _routes = routes;
        _journal = journal;
        _connections = connections;
        _showRoute = showRoute;
        _injections = Injections[0];
        _algorithm = Algorithms[0];
        _maxTime = MaxTimes[1];
        PlotCommand = new RelayCommand(() => _ = PlotAsync());
        Origin = new PlotOrigin(routes, connections.Plotter, () => From, () => To, () => _ = PlotAsync());
        CancelCommand = new RelayCommand(() => _plotting?.Cancel());
        UseHereCommand = new RelayCommand(() => From = _routes.SystemName ?? From);
        SwapCommand = new RelayCommand(() => (From, To) = (To, From));
        FlyCommand = new RelayCommand(Fly);
        EditCommand = new RelayCommand(() => ShowForm = true);
        journal.HistoryLoaded += _ => ReadShip();
        journal.LiveEntries += entries =>
        {
            if (entries.Any(e => e.Event == "Loadout")) ReadShip();
        };
        routes.Changed += () =>
        {
            if (From.Length == 0 && _routes.SystemName is { } here) From = here;
            OnPropertyChanged(nameof(HereText));
        };
        _from = routes.SystemName ?? "";
        Restore();
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(From) or nameof(To)) Origin.Refresh();
            if (e.PropertyName is nameof(From) or nameof(To) or nameof(Cargo) or nameof(Reserve) or nameof(UseSupercharge)
                or nameof(AlreadySupercharged) or nameof(ExcludeSecondary) or nameof(RefuelEveryScoopable) or nameof(Injection)
                or nameof(Algorithm) or nameof(MaxTime) or nameof(ShowForm))
                Save();
        };
        ReadShip();
    }

    /// <summary>The question and the last answer, kept between runs.</summary>
    public const string StateFile = "galaxy-plotter.json";

    public sealed record State(string From, string To, string Cargo, string Reserve, bool UseSupercharge, bool AlreadySupercharged,
        bool ExcludeSecondary, bool RefuelEveryScoopable, InjectionUse Injection, GalaxyAlgorithm Algorithm, int MaxTime,
        bool ShowForm, GalaxyRoute? Route);

    private void Save() => SavedState.Save(StateFile, new State(From, To, Cargo, Reserve, UseSupercharge, AlreadySupercharged,
        ExcludeSecondary, RefuelEveryScoopable, Injection.Value, Algorithm.Value, MaxTime.Value, ShowForm, _route));

    private void Restore()
    {
        if (SavedState.Load<State>(StateFile) is not { } s) return;
        _from = s.From ?? _from;
        _to = s.To ?? "";
        _cargo = s.Cargo ?? "0";
        _reserve = s.Reserve ?? "0";
        _useSupercharge = s.UseSupercharge;
        _alreadySupercharged = s.AlreadySupercharged;
        _excludeSecondary = s.ExcludeSecondary;
        _refuelEveryScoopable = s.RefuelEveryScoopable;
        _injections = Injections.FirstOrDefault(i => i.Value == s.Injection) ?? Injections[0];
        _algorithm = Algorithms.FirstOrDefault(a => a.Value == s.Algorithm) ?? Algorithms[0];
        _maxTime = MaxTimes.FirstOrDefault(m => m.Value == s.MaxTime) ?? MaxTimes[1];
        if (s.Route is { Jumps.Count: > 0 } route)
        {
            _route = route;
            for (var i = 0; i < route.Jumps.Count; i++) Rows.Add(new PlottedJumpRow(route.Jumps[i], i));
            _showForm = s.ShowForm;
        }
    }

    public RelayCommand PlotCommand { get; }

    /// <summary>Plotting from where you are when Spansh does not know it: from the nearest system it knows.</summary>
    public PlotOrigin Origin { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand UseHereCommand { get; }
    public RelayCommand SwapCommand { get; }
    public RelayCommand FlyCommand { get; }
    public RelayCommand OpenAccountsCommand { get; }
    public RelayCommand EditCommand { get; }

    // ---- The question ----

    public string From { get => _from; set => Set(ref _from, value ?? ""); }
    public string To { get => _to; set => Set(ref _to, value ?? ""); }
    public string Cargo { get => _cargo; set => Set(ref _cargo, value ?? ""); }
    public string Reserve { get => _reserve; set => Set(ref _reserve, value ?? ""); }
    public bool UseSupercharge { get => _useSupercharge; set => Set(ref _useSupercharge, value); }
    public bool AlreadySupercharged { get => _alreadySupercharged; set => Set(ref _alreadySupercharged, value); }
    public bool ExcludeSecondary { get => _excludeSecondary; set => Set(ref _excludeSecondary, value); }
    public bool RefuelEveryScoopable { get => _refuelEveryScoopable; set => Set(ref _refuelEveryScoopable, value); }

    /// <summary>The form; folded away after a plot so the route gets the room.</summary>
    public bool ShowForm { get => _showForm; private set { if (Set(ref _showForm, value)) OnPropertyChanged(nameof(QuestionText)); } }

    /// <summary>The folded form in one line.</summary>
    public string QuestionText =>
        $"{From}  →  {To}  ·  {Algorithm.Label}  ·  injections: {Injection.Label.ToLowerInvariant()}" +
        (ParseInt(Cargo) is > 0 and var c ? $"  ·  {c} t cargo" : "");

    public string HereText => _routes.SystemName is { } s ? "You are in " + s : "";

    public IReadOnlyList<ChoiceItem<InjectionUse>> Injections { get; } =
    [
        new(InjectionUse.Never, "Never", "No FSD injections."),
        new(InjectionUse.WhenRequired, "When there is no other way", "Only where the route can not go on without one."),
        new(InjectionUse.Always, "Whenever it helps", "Wherever there is no neutron star to boost from."),
    ];

    public ChoiceItem<InjectionUse> Injection { get => _injections; set => Set(ref _injections, value ?? Injections[0]); }

    public IReadOnlyList<ChoiceItem<GalaxyAlgorithm>> Algorithms { get; } =
    [
        new(GalaxyAlgorithm.Optimistic, "Optimistic", "Favours neutron stars. Usually the fastest route (Spansh's default)."),
        new(GalaxyAlgorithm.Pessimistic, "Pessimistic", "Quicker to work out, the route can be a little longer."),
        new(GalaxyAlgorithm.Guided, "Guided", "Follows a neutron plotter route."),
        new(GalaxyAlgorithm.Fuel, "Least fuel", "No scooping and no boosts."),
        new(GalaxyAlgorithm.FuelJumps, "Least fuel, fewer jumps", "Least fuel, then fewer jumps using the whole tank."),
    ];

    public ChoiceItem<GalaxyAlgorithm> Algorithm { get => _algorithm; set => Set(ref _algorithm, value ?? Algorithms[0]); }

    /// <summary>Spansh keeps improving the route for this long, so a plot takes about that time.</summary>
    public IReadOnlyList<ChoiceItem<int>> MaxTimes { get; } =
    [
        new(30, "30 s", "Quick, maybe not the best route."),
        new(60, "1 min", "Spansh's default."),
        new(120, "2 min", "Better on long routes."),
        new(300, "5 min", "The longest Spansh allows from here."),
    ];

    public ChoiceItem<int> MaxTime { get => _maxTime; set => Set(ref _maxTime, value ?? MaxTimes[1]); }

    // ---- The ship ----

    public bool HasShip => _ship is not null;
    public string ShipText => _ship is null ? "No ship" : ShipName(_ship);
    public string FsdText => _ship is null ? "" :
        $"FSD {_ship.Fsd.Label}{(_ship.FsdEngineered ? " engineered" : "")}" +
        (_ship.RangeBoost is { } b ? $" · Guardian booster +{b:0.##} ly" : "") +
        $" · tank {_ship.TankSize:0.#} t";
    public string RangeText => _ship is null ? "" :
        $"≈ {_ship.JumpRange(_ship.TankSize, 0):0.0} ly with a full tank, no cargo" +
        (ParseInt(Cargo) is > 0 and var c ? $" · ≈ {_ship.JumpRange(_ship.TankSize, c):0.0} ly with {c} t cargo" : "");
    public string ShipProblem => _shipProblem ?? "";
    public bool HasShipProblem => _shipProblem is not null;

    /// <summary>"Spansh lookups" is switched off in Connections.</summary>
    public bool SpanshOff => !_connections.Config.SpanshLookups;

    // ---- Plotting ----

    public bool IsPlotting => _plotting is not null;
    public bool CanPlot => !IsPlotting && HasShip && !SpanshOff;
    public string ProgressText { get => _progressText; private set => Set(ref _progressText, value); }
    public double Progress { get => _progress; private set => Set(ref _progress, value); }
    public string Error { get => _error; private set { if (Set(ref _error, value)) OnPropertyChanged(nameof(HasError)); } }
    public bool HasError => Error.Length > 0;

    // ---- The route ----

    public ObservableCollection<PlottedJumpRow> Rows { get; } = [];
    public bool HasRoute => _route is not null;
    public bool IsIncomplete => _route?.Incomplete == true;
    public string SummaryText => _route is not { } r ? "" :
        $"{r.JumpCount} jumps · {NavigationViewModel.Ly(r.Distance)} · {r.RefuelStops} refuel stops · {r.NeutronBoosts} neutron boosts" +
        (r.Injections > 0 ? $" · {r.Injections} injections" : "") + $" · {r.FuelUsed:0.#} t fuel";
    public string RouteTitle => _route is not { } r ? "" : $"{r.Jumps[0].Name}  →  {r.Jumps[^1].Name}";
    public string WebUrl => _route?.WebUrl ?? "";

    private async Task PlotAsync()
    {
        if (IsPlotting) return;
        ReadShip();
        if (_ship is not { } ship)
        {
            Error = _shipProblem ?? "No ship loadout in the journal yet.";
            return;
        }
        if (string.IsNullOrWhiteSpace(From) || string.IsNullOrWhiteSpace(To))
        {
            Error = "Fill in where the route starts and where it goes.";
            return;
        }
        var request = new GalaxyRequest(From, To, ship,
            Cargo: Math.Max(0, ParseInt(Cargo) ?? 0),
            ReserveFuel: Math.Max(0, ParseDouble(Reserve) ?? 0),
            AlreadySupercharged: AlreadySupercharged,
            UseSupercharge: UseSupercharge,
            Injections: Injection.Value,
            ExcludeSecondary: ExcludeSecondary,
            RefuelEveryScoopable: RefuelEveryScoopable,
            Algorithm: Algorithm.Value,
            MaxTimeSeconds: MaxTime.Value);

        Error = "";
        _plotting = new CancellationTokenSource();
        RaisePlotting();
        var expected = TimeSpan.FromSeconds(MaxTime.Value);
        var progress = new Progress<TimeSpan>(waited =>
        {
            Progress = Math.Min(1, waited / expected);
            ProgressText = $"Spansh is plotting… {waited.TotalSeconds:0} s of about {expected.TotalSeconds:0} s";
        });
        ProgressText = "Sending the route to Spansh…";
        Progress = 0;
        try
        {
            var (from, to) = await Origin.EndsAsync(request.From, request.To, t => ProgressText = t, _plotting.Token);
            request = request with { From = from, To = to };
            var route = await Task.Run(() => _connections.Plotter.PlotAsync(request, progress, _plotting.Token));
            Show(route);
        }
        catch (OperationCanceledException)
        {
            Error = "Stopped.";
        }
        catch (PlotException ex)
        {
            Error = ex.Message;
            Origin.Failed();
        }
        finally
        {
            _plotting.Dispose();
            _plotting = null;
            ProgressText = "";
            RaisePlotting();
        }
    }

    private void Show(GalaxyRoute route)
    {
        _route = route;
        ShowForm = false;
        Rows.Clear();
        for (var i = 0; i < route.Jumps.Count; i++) Rows.Add(new PlottedJumpRow(route.Jumps[i], i));
        Save();
        foreach (var n in new[] { nameof(HasRoute), nameof(IsIncomplete), nameof(SummaryText), nameof(RouteTitle), nameof(WebUrl) })
            OnPropertyChanged(n);
    }

    /// <summary>Makes the plotted route the current route, until "Back to game route".</summary>
    private void Fly()
    {
        if (_route is not { } r) return;
        var stops = r.Jumps.Select(j => new RouteStop(j.Name, j.Id64, null, j.Position,
            new StopHints(j.MustRefuel, j.HasNeutron, j.IsScoopable, j.MustInject, j.FuelInTank))).ToList();
        _routes.Feed(new PlannedRoute("Spansh galaxy plotter", stops, DateTimeOffset.Now, false));
        _showRoute();
    }

    private void RaisePlotting()
    {
        OnPropertyChanged(nameof(IsPlotting));
        OnPropertyChanged(nameof(CanPlot));
    }

    /// <summary>The last Loadout in the journal: the ship you are flying.</summary>
    private void ReadShip()
    {
        _ship = CurrentShip.Read(_journal, _connections, out var problem);
        _shipProblem = _ship is null ? problem : null;
        foreach (var n in new[] { nameof(HasShip), nameof(ShipText), nameof(FsdText), nameof(RangeText), nameof(ShipProblem), nameof(HasShipProblem), nameof(CanPlot) })
            OnPropertyChanged(n);
    }

    private static string ShipName(ShipProfile s) => CurrentShip.Name(s);

    private static int? ParseInt(string s) =>
        int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var v) || int.TryParse(s.Trim(), NumberStyles.Integer, Inv, out v) ? v : null;

    private static double? ParseDouble(string s) =>
        double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, Inv, out var v) ? v : null;
}

/// <summary>One option of a dropdown.</summary>
public sealed record ChoiceItem<T>(T Value, string Label, string Description)
{
    public override string ToString() => Label;
}

/// <summary>One row of a plotted route.</summary>
public sealed class PlottedJumpRow(GalaxyJump jump, int index)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public string NumberText => index == 0 ? "◦" : index.ToString(Inv);
    public string Name => jump.Name;
    public string DistanceText => index == 0 ? "" : NavigationViewModel.Ly(jump.Distance);
    public string RemainingText => NavigationViewModel.Ly(jump.DistanceToDestination);
    public string FuelText => jump.FuelInTank.ToString("0.0", Inv) + " t";
    public bool IsRefuel => jump.MustRefuel;
    public bool IsNeutron => jump.HasNeutron;
    public bool IsScoopable => jump.IsScoopable && !jump.MustRefuel;
    public bool IsInject => jump.MustInject;
}

/// <summary>The ship you are flying, from the last Loadout in the journal.</summary>
internal static class CurrentShip
{
    public static ShipProfile? Read(JournalService journal, Connections connections, out string? problem)
    {
        var entries = journal.Entries;
        JournalEntry? last = null;
        for (var i = entries.Count - 1; i >= 0; i--)
            if (entries[i].Event == "Loadout") { last = entries[i]; break; }

        problem = "No ship loadout in the journal yet. It is written when you load the game or change ships.";
        if (last is not null && JournalFiles.ReadLine(last) is { } line && JsonNode.Parse(line) is JsonObject o)
            return ShipProfile.FromLoadout(o, connections.Software.Name, connections.Software.Version, out problem);
        return null;
    }

    /// <summary>"Star leaper (Anaconda)", or just the type.</summary>
    public static string Name(ShipProfile s)
    {
        var type = Ships.Name(s.Ship);
        return s.ShipName is { } n ? $"{n} ({type})" : type;
    }
}

/// <summary>Ship names for the journal's ship symbols.</summary>
internal static class Ships
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["sidewinder"] = "Sidewinder", ["eagle"] = "Eagle", ["hauler"] = "Hauler", ["adder"] = "Adder",
        ["empire_eagle"] = "Imperial Eagle", ["viper"] = "Viper Mk III", ["cobramkiii"] = "Cobra Mk III",
        ["viper_mkiv"] = "Viper Mk IV", ["diamondback"] = "Diamondback Scout", ["cobramkiv"] = "Cobra Mk IV",
        ["type6"] = "Type-6 Transporter", ["dolphin"] = "Dolphin", ["diamondbackxl"] = "Diamondback Explorer",
        ["empire_courier"] = "Imperial Courier", ["independant_trader"] = "Keelback", ["asp_scout"] = "Asp Scout",
        ["vulture"] = "Vulture", ["asp"] = "Asp Explorer", ["federation_dropship"] = "Federal Dropship",
        ["type7"] = "Type-7 Transporter", ["typex"] = "Alliance Chieftain", ["federation_dropship_mkii"] = "Federal Assault Ship",
        ["empire_trader"] = "Imperial Clipper", ["typex_2"] = "Alliance Crusader", ["typex_3"] = "Alliance Challenger",
        ["federation_gunship"] = "Federal Gunship", ["krait_light"] = "Krait Phantom", ["krait_mkii"] = "Krait Mk II",
        ["orca"] = "Orca", ["ferdelance"] = "Fer-de-Lance", ["mamba"] = "Mamba", ["python"] = "Python",
        ["python_nx"] = "Python Mk II", ["type9"] = "Type-9 Heavy", ["belugaliner"] = "Beluga Liner",
        ["type9_military"] = "Type-10 Defender", ["anaconda"] = "Anaconda", ["federation_corvette"] = "Federal Corvette",
        ["cutter"] = "Imperial Cutter", ["mandalay"] = "Mandalay", ["type8"] = "Type-8 Transporter",
        ["cobramkv"] = "Cobra Mk V", ["corsair"] = "Corsair", ["explorer_nx"] = "Caspian Explorer",
        ["panthermkii"] = "Panther Clipper Mk II", ["lakonminer"] = "Type-11 Prospector",
    };

    public static string Name(string symbol) => Names.TryGetValue(symbol, out var n) ? n : symbol;
}
