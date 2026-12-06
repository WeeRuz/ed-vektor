using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Spansh;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Navigation → Neutron router: Spansh's neutron plotter. Gives waypoints along the neutron highway rather than every
/// jump; you plot to each waypoint in the galaxy map. Quick, and the jump range is all it needs to know of the ship.
/// </summary>
public sealed class NeutronRouterViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The question and the last answer, kept between runs.</summary>
    public const string StateFile = "neutron-router.json";

    private readonly RouteService _routes;
    private readonly JournalService _journal;
    private readonly Connections _connections;
    private readonly Action _showRoute;
    private CancellationTokenSource? _plotting;

    private string _from = "";
    private string _to = "";
    private string _range = "";
    private bool _rangeEdited;
    private string _cargo = "0";
    private int _efficiency = 60;
    private string _viaInput = "";
    private ShipProfile? _ship;
    private string? _shipProblem;
    private string _error = "";
    private string _progressText = "";
    private NeutronRoute? _route;
    private bool _showForm = true;
    private bool _restoring;

    public NeutronRouterViewModel(RouteService routes, JournalService journal, Connections connections, Action showRoute, Action openAccounts)
    {
        _routes = routes;
        _journal = journal;
        _connections = connections;
        _showRoute = showRoute;
        PlotCommand = new RelayCommand(() => _ = PlotAsync());
        Origin = new PlotOrigin(routes, connections.Plotter, () => From, () => To, () => _ = PlotAsync());
        CancelCommand = new RelayCommand(() => _plotting?.Cancel());
        UseHereCommand = new RelayCommand(() => From = _routes.SystemName ?? From);
        SwapCommand = new RelayCommand(() => (From, To) = (To, From));
        FlyCommand = new RelayCommand(Fly);
        EditCommand = new RelayCommand(() => ShowForm = true);
        OpenAccountsCommand = new RelayCommand(openAccounts);
        ShipRangeCommand = new RelayCommand(() =>
        {
            _rangeEdited = false;
            FillRange();
        });
        AddViaCommand = new RelayCommand(AddVia);
        connections.Changed += () =>
        {
            OnPropertyChanged(nameof(SpanshOff));
            OnPropertyChanged(nameof(CanPlot));
        };
        journal.HistoryLoaded += _ => ReadShip();
        journal.LiveEntries += entries =>
        {
            if (entries.Any(e => e.Event == "Loadout")) ReadShip();
        };
        routes.Changed += () =>
        {
            if (From.Length == 0 && _routes.SystemName is { } here) From = here;
        };
        _from = routes.SystemName ?? "";
        Restore();
        Via.CollectionChanged += (_, _) => { OnPropertyChanged(nameof(HasVia)); Save(); };
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(From) or nameof(To)) Origin.Refresh();
            if (e.PropertyName is nameof(From) or nameof(To) or nameof(Range) or nameof(Cargo) or nameof(Efficiency) or nameof(ShowForm))
                Save();
        };
        ReadShip();
    }

    public RelayCommand PlotCommand { get; }

    /// <summary>Plotting from where you are when Spansh does not know it: from the nearest system it knows.</summary>
    public PlotOrigin Origin { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand UseHereCommand { get; }
    public RelayCommand SwapCommand { get; }
    public RelayCommand FlyCommand { get; }
    public RelayCommand EditCommand { get; }
    public RelayCommand OpenAccountsCommand { get; }
    public RelayCommand ShipRangeCommand { get; }
    public RelayCommand AddViaCommand { get; }

    // ---- The question ----

    public string From { get => _from; set => Set(ref _from, value ?? ""); }
    public string To { get => _to; set => Set(ref _to, value ?? ""); }
    public string HereText => _routes.SystemName is { } s ? "You are in " + s : "";

    /// <summary>Laden jump range, ly. Follows the ship (full tank, the cargo below) until you type your own.</summary>
    public string Range
    {
        get => _range;
        set
        {
            if (Set(ref _range, value ?? "") && !_restoring) _rangeEdited = true;
        }
    }

    public string Cargo
    {
        get => _cargo;
        set
        {
            if (Set(ref _cargo, value ?? "")) FillRange();
        }
    }

    /// <summary>1–100: how closely to keep to the straight line.</summary>
    public int Efficiency
    {
        get => _efficiency;
        set
        {
            if (Set(ref _efficiency, Math.Clamp(value, 1, 100))) OnPropertyChanged(nameof(EfficiencyText));
        }
    }

    public string EfficiencyText => $"{Efficiency} %";

    public ObservableCollection<ViaItem> Via { get; } = [];
    public bool HasVia => Via.Count > 0;
    public string ViaInput { get => _viaInput; set => Set(ref _viaInput, value ?? ""); }

    private void AddVia()
    {
        if (string.IsNullOrWhiteSpace(ViaInput)) return;
        Via.Add(new ViaItem(ViaInput.Trim(), v => Via.Remove(v)));
        ViaInput = "";
    }

    /// <summary>The form; folded away after a plot so the route gets the room.</summary>
    public bool ShowForm { get => _showForm; private set { if (Set(ref _showForm, value)) OnPropertyChanged(nameof(QuestionText)); } }

    public string QuestionText =>
        $"{From}  →  {To}" + (Via.Count > 0 ? $"  ·  via {string.Join(", ", Via.Select(v => v.Name))}" : "") +
        $"  ·  {Range} ly  ·  efficiency {Efficiency} %";

    // ---- The ship ----

    public bool HasShip => _ship is not null;
    public string ShipText => _ship is null ? "No ship" : CurrentShip.Name(_ship);
    public string FsdText => _ship is null ? "" :
        $"FSD {_ship.Fsd.Label}{(_ship.FsdEngineered ? " engineered" : "")} · neutron boost ×{Multiplier}";
    public string ShipProblem => _shipProblem ?? "";
    public bool HasShipProblem => _shipProblem is not null;
    private int Multiplier => _ship?.Fsd.SuperchargeMultiplier ?? 4;

    public bool SpanshOff => !_connections.Config.SpanshLookups;

    // ---- Plotting ----

    public bool IsPlotting => _plotting is not null;
    public bool CanPlot => !IsPlotting && !SpanshOff;
    public string ProgressText { get => _progressText; private set => Set(ref _progressText, value); }
    public string Error { get => _error; private set { if (Set(ref _error, value)) OnPropertyChanged(nameof(HasError)); } }
    public bool HasError => Error.Length > 0;

    // ---- The route ----

    public ObservableCollection<NeutronStopRow> Rows { get; } = [];
    public bool HasRoute => _route is not null;
    public string SummaryText => _route is not { } r ? "" :
        $"{r.Waypoints} waypoints · about {r.Jumps} jumps · {NavigationViewModel.Ly(r.Distance)} · {r.Neutrons} neutron stars" +
        $" · range {r.Range:0.##} ly · efficiency {r.Efficiency} %";
    public string RouteTitle => _route is not { } r ? "" : $"{r.Stops[0].Name}  →  {r.Stops[^1].Name}";
    public string WebUrl => _route?.WebUrl ?? "";

    private async Task PlotAsync()
    {
        if (IsPlotting) return;
        if (string.IsNullOrWhiteSpace(From) || string.IsNullOrWhiteSpace(To))
        {
            Error = "Fill in where the route starts and where it goes.";
            return;
        }
        if (ParseDouble(Range) is not (> 0 and var range))
        {
            Error = "Fill in the jump range in light years.";
            return;
        }
        var request = new NeutronRequest(From, To, range, Efficiency, Multiplier, [.. Via.Select(v => v.Name)]);

        Error = "";
        _plotting = new CancellationTokenSource();
        RaisePlotting();
        var progress = new Progress<TimeSpan>(waited => ProgressText = $"Spansh is plotting… {waited.TotalSeconds:0} s");
        ProgressText = "Sending the route to Spansh…";
        try
        {
            var (from, to) = await Origin.EndsAsync(request.From, request.To, t => ProgressText = t, _plotting.Token);
            request = request with { From = from, To = to };
            Show(await Task.Run(() => _connections.Plotter.PlotAsync(request, progress, _plotting.Token)));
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

    private void Show(NeutronRoute route)
    {
        _route = route;
        Rows.Clear();
        for (var i = 0; i < route.Stops.Count; i++) Rows.Add(new NeutronStopRow(route.Stops[i], i));
        ShowForm = false;
        Save();
        foreach (var n in new[] { nameof(HasRoute), nameof(SummaryText), nameof(RouteTitle), nameof(WebUrl) })
            OnPropertyChanged(n);
    }

    /// <summary>Makes the waypoints the current route, until "Back to game route".</summary>
    private void Fly()
    {
        if (_route is not { } r) return;
        var stops = r.Stops.Select(s => new RouteStop(s.Name, s.Id64, s.IsNeutron ? "N" : null, s.Position,
            new StopHints(false, s.IsNeutron, false, false, null))).ToList();
        _routes.Feed(new PlannedRoute("Spansh neutron router", stops, DateTimeOffset.Now, false));
        _showRoute();
    }

    private void RaisePlotting()
    {
        OnPropertyChanged(nameof(IsPlotting));
        OnPropertyChanged(nameof(CanPlot));
    }

    private void ReadShip()
    {
        _ship = CurrentShip.Read(_journal, _connections, out var problem);
        _shipProblem = _ship is null ? problem : null;
        FillRange();
        foreach (var n in new[] { nameof(HasShip), nameof(ShipText), nameof(FsdText), nameof(ShipProblem), nameof(HasShipProblem) })
            OnPropertyChanged(n);
    }

    /// <summary>The ship's laden range: a full tank and the cargo.</summary>
    private void FillRange()
    {
        if (_rangeEdited || _ship is not { } ship) return;
        _range = ship.JumpRange(ship.TankSize, Math.Max(0, ParseDouble(Cargo) ?? 0)).ToString("0.00", Inv);
        OnPropertyChanged(nameof(Range));
    }

    public sealed record State(string From, string To, string Range, bool RangeEdited, string Cargo, int Efficiency,
        IReadOnlyList<string> Via, bool ShowForm, NeutronRoute? Route);

    private void Save()
    {
        if (_restoring) return;
        SavedState.Save(StateFile, new State(From, To, Range, _rangeEdited, Cargo, Efficiency, [.. Via.Select(v => v.Name)], ShowForm, _route));
    }

    private void Restore()
    {
        if (SavedState.Load<State>(StateFile) is not { } s) return;
        _restoring = true;
        _from = s.From ?? _from;
        _to = s.To ?? "";
        _range = s.Range ?? "";
        _rangeEdited = s.RangeEdited;
        _cargo = s.Cargo ?? "0";
        _efficiency = Math.Clamp(s.Efficiency, 1, 100);
        foreach (var v in s.Via ?? []) Via.Add(new ViaItem(v, i => Via.Remove(i)));
        if (s.Route is { Stops.Count: > 0 } route)
        {
            _route = route;
            for (var i = 0; i < route.Stops.Count; i++) Rows.Add(new NeutronStopRow(route.Stops[i], i));
            _showForm = s.ShowForm;
        }
        _restoring = false;
    }

    private static double? ParseDouble(string s) =>
        double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, Inv, out var v) ? v : null;
}

/// <summary>A system to pass on the way.</summary>
public sealed class ViaItem
{
    public ViaItem(string name, Action<ViaItem> remove)
    {
        Name = name;
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public string Name { get; }
    public RelayCommand RemoveCommand { get; }
}

/// <summary>One waypoint row.</summary>
public sealed class NeutronStopRow(NeutronStop stop, int index)
{
    public string NumberText => index == 0 ? "◦" : index.ToString(CultureInfo.InvariantCulture);
    public string Name => stop.Name;
    public bool IsNeutron => stop.IsNeutron;
    public string JumpsText => index == 0 ? "" : stop.Jumps.ToString(CultureInfo.InvariantCulture);
    public string DistanceText => index == 0 ? "" : NavigationViewModel.Ly(stop.Distance);
    public string RemainingText => NavigationViewModel.Ly(stop.DistanceToDestination);
}
