using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Spansh;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Navigation → Road to Riches: Spansh's list of nearby systems with bodies worth scanning (by value, or only
/// Earth-likes, ammonia worlds or rocky/metal-rich bodies), in a sensible order. Loops back to the start unless
/// you give a destination.
/// </summary>
public sealed class RichesViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The question and the last answer, kept between runs.</summary>
    public const string StateFile = "road-to-riches.json";

    private readonly RouteService _routes;
    private readonly JournalService _journal;
    private readonly Connections _connections;
    private readonly Action _showRoute;
    private CancellationTokenSource? _plotting;

    private string _from = "";
    private string _to = "";
    private string _range = "";
    private bool _rangeEdited;
    private ChoiceItem<RichesKind> _kind;
    private string _radius = "25";
    private string _maxSystems = "100";
    private string _maxDistance = "50000";
    private string _minValue = "100000";
    private bool _useMappingValue = true;
    private bool _avoidThargoids = true;
    private ShipProfile? _ship;
    private string _error = "";
    private string _progressText = "";
    private RichesRoute? _route;
    private bool _showForm = true;
    private bool _restoring;

    public RichesViewModel(RouteService routes, JournalService journal, Connections connections, Action showRoute, Action openAccounts)
    {
        _routes = routes;
        _journal = journal;
        _connections = connections;
        _showRoute = showRoute;
        _kind = Kinds[0];
        PlotCommand = new RelayCommand(() => _ = PlotAsync());
        Origin = new PlotOrigin(routes, connections.Plotter, () => From, () => To, () => _ = PlotAsync());
        CancelCommand = new RelayCommand(() => _plotting?.Cancel());
        UseHereCommand = new RelayCommand(() => From = _routes.SystemName ?? From);
        FlyCommand = new RelayCommand(Fly);
        EditCommand = new RelayCommand(() => ShowForm = true);
        OpenAccountsCommand = new RelayCommand(openAccounts);
        ShipRangeCommand = new RelayCommand(() =>
        {
            _rangeEdited = false;
            FillRange();
        });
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
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(From) or nameof(To)) Origin.Refresh();
            if (e.PropertyName is nameof(From) or nameof(To) or nameof(Range) or nameof(Kind) or nameof(Radius) or nameof(MaxSystems)
                or nameof(MaxDistance) or nameof(MinValue) or nameof(UseMappingValue) or nameof(AvoidThargoids) or nameof(ShowForm))
                Save();
        };
        ReadShip();
    }

    public RelayCommand PlotCommand { get; }

    /// <summary>Plotting from where you are when Spansh does not know it: from the nearest system it knows.</summary>
    public PlotOrigin Origin { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand UseHereCommand { get; }
    public RelayCommand FlyCommand { get; }
    public RelayCommand EditCommand { get; }
    public RelayCommand OpenAccountsCommand { get; }
    public RelayCommand ShipRangeCommand { get; }

    // ---- The question ----

    public string From { get => _from; set => Set(ref _from, value ?? ""); }

    /// <summary>Empty: back to the start.</summary>
    public string To { get => _to; set => Set(ref _to, value ?? ""); }
    public string HereText => _routes.SystemName is { } s ? "You are in " + s : "";

    public string Range
    {
        get => _range;
        set
        {
            if (Set(ref _range, value ?? "") && !_restoring) _rangeEdited = true;
        }
    }

    public IReadOnlyList<ChoiceItem<RichesKind>> Kinds { get; } =
    [
        new(RichesKind.Valuable, "Valuable bodies", "Every body worth the minimum value: the classic Road to Riches."),
        new(RichesKind.EarthLike, "Earth-like worlds", "Only Earth-like worlds, whatever they are worth."),
        new(RichesKind.Ammonia, "Ammonia worlds", "Only ammonia worlds, whatever they are worth."),
        new(RichesKind.RockyMetal, "Rocky and metal-rich", "Rocky bodies and high metal content worlds; terraformable ones pay well."),
    ];

    public ChoiceItem<RichesKind> Kind
    {
        get => _kind;
        set
        {
            if (Set(ref _kind, value ?? Kinds[0])) OnPropertyChanged(nameof(IsValuable));
        }
    }

    /// <summary>The minimum value only counts for the classic route.</summary>
    public bool IsValuable => Kind.Value == RichesKind.Valuable;

    public string Radius { get => _radius; set => Set(ref _radius, value ?? ""); }
    public string MaxSystems { get => _maxSystems; set => Set(ref _maxSystems, value ?? ""); }
    public string MaxDistance { get => _maxDistance; set => Set(ref _maxDistance, value ?? ""); }
    public string MinValue { get => _minValue; set => Set(ref _minValue, value ?? ""); }
    public bool UseMappingValue { get => _useMappingValue; set => Set(ref _useMappingValue, value); }
    public bool AvoidThargoids { get => _avoidThargoids; set => Set(ref _avoidThargoids, value); }

    public bool ShowForm { get => _showForm; private set { if (Set(ref _showForm, value)) OnPropertyChanged(nameof(QuestionText)); } }

    public string QuestionText =>
        $"{From}  →  {(To.Length > 0 ? To : "back to the start")}  ·  {Kind.Label}  ·  within {Radius} ly  ·  up to {MaxSystems} systems" +
        $"  ·  bodies within {MaxDistance} ls" + (IsValuable ? $"  ·  from {MinValue} cr" : "");

    public string ShipText => _ship is null ? "" : $"{CurrentShip.Name(_ship)} · FSD {_ship.Fsd.Label}";
    public bool HasShip => _ship is not null;
    public bool SpanshOff => !_connections.Config.SpanshLookups;

    // ---- Plotting ----

    public bool IsPlotting => _plotting is not null;
    public bool CanPlot => !IsPlotting && !SpanshOff;
    public string ProgressText { get => _progressText; private set => Set(ref _progressText, value); }
    public string Error { get => _error; private set { if (Set(ref _error, value)) OnPropertyChanged(nameof(HasError)); } }
    public bool HasError => Error.Length > 0;

    // ---- The route ----

    /// <summary>A system row, then a row for each of its bodies.</summary>
    public ObservableCollection<object> Rows { get; } = [];
    public bool HasRoute => _route is not null;
    public string SummaryText => _route is not { } r ? "" :
        $"{r.Systems.Count} systems · {r.Bodies} bodies · about {r.Jumps} jumps · ≈ {Credits(r.Value)}";
    public string RouteTitle => _route is not { } r ? "" : $"{r.Systems[0].Name}  →  {r.Systems[^1].Name}";
    public string WebUrl => _route?.WebUrl ?? "";

    internal static string Credits(long cr) => cr >= 1_000_000 ? (cr / 1_000_000.0).ToString("0.#", Inv) + " M cr" : cr.ToString("#,0", Inv) + " cr";

    private async Task PlotAsync()
    {
        if (IsPlotting) return;
        if (string.IsNullOrWhiteSpace(From))
        {
            Error = "Fill in where the route starts.";
            return;
        }
        if (ParseDouble(Range) is not (> 0 and var range))
        {
            Error = "Fill in the jump range in light years.";
            return;
        }
        var request = new RichesRequest(From, string.IsNullOrWhiteSpace(To) ? null : To, range, Kind.Value,
            Math.Max(1, ParseInt(Radius) ?? 25), Math.Max(1, ParseInt(MaxSystems) ?? 100), Math.Max(1, ParseInt(MaxDistance) ?? 50_000),
            Math.Max(1, ParseInt(MinValue) ?? 100_000), UseMappingValue, AvoidThargoids);

        Error = "";
        _plotting = new CancellationTokenSource();
        RaisePlotting();
        var progress = new Progress<TimeSpan>(waited => ProgressText = $"Spansh is looking… {waited.TotalSeconds:0} s");
        ProgressText = "Sending the question to Spansh…";
        try
        {
            var (from, to) = await Origin.EndsAsync(request.From, request.To ?? "", t => ProgressText = t, _plotting.Token);
            request = request with { From = from, To = string.IsNullOrWhiteSpace(to) ? null : to };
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

    private void Show(RichesRoute route)
    {
        _route = route;
        FillRows(route);
        ShowForm = false;
        Save();
        foreach (var n in new[] { nameof(HasRoute), nameof(SummaryText), nameof(RouteTitle), nameof(WebUrl) })
            OnPropertyChanged(n);
    }

    private void FillRows(RichesRoute route)
    {
        Rows.Clear();
        for (var i = 0; i < route.Systems.Count; i++)
        {
            var s = route.Systems[i];
            Rows.Add(new RichesSystemRow(s, i));
            foreach (var b in s.Bodies.OrderBy(b => b.Distance)) Rows.Add(new RichesBodyRow(b, s.Name));
        }
    }

    /// <summary>Makes the systems the current route, until "Back to game route".</summary>
    private void Fly()
    {
        if (_route is not { } r) return;
        var stops = r.Systems.Select(s => new RouteStop(s.Name, s.Id64, null, s.Position)).ToList();
        _routes.Feed(new PlannedRoute("Spansh Road to Riches", stops, DateTimeOffset.Now, false));
        _showRoute();
    }

    private void RaisePlotting()
    {
        OnPropertyChanged(nameof(IsPlotting));
        OnPropertyChanged(nameof(CanPlot));
    }

    private void ReadShip()
    {
        _ship = CurrentShip.Read(_journal, _connections, out _);
        FillRange();
        OnPropertyChanged(nameof(HasShip));
        OnPropertyChanged(nameof(ShipText));
    }

    /// <summary>The ship's laden range with a full tank (exploring: no cargo).</summary>
    private void FillRange()
    {
        if (_rangeEdited || _ship is not { } ship) return;
        _range = ship.JumpRange(ship.TankSize, 0).ToString("0.00", Inv);
        OnPropertyChanged(nameof(Range));
    }

    public sealed record State(string From, string To, string Range, bool RangeEdited, RichesKind Kind, string Radius, string MaxSystems,
        string MaxDistance, string MinValue, bool UseMappingValue, bool AvoidThargoids, bool ShowForm, RichesRoute? Route);

    private void Save()
    {
        if (_restoring) return;
        SavedState.Save(StateFile, new State(From, To, Range, _rangeEdited, Kind.Value, Radius, MaxSystems, MaxDistance, MinValue,
            UseMappingValue, AvoidThargoids, ShowForm, _route));
    }

    private void Restore()
    {
        if (SavedState.Load<State>(StateFile) is not { } s) return;
        _restoring = true;
        _from = s.From ?? _from;
        _to = s.To ?? "";
        _range = s.Range ?? "";
        _rangeEdited = s.RangeEdited;
        _kind = Kinds.FirstOrDefault(k => k.Value == s.Kind) ?? Kinds[0];
        _radius = s.Radius ?? "25";
        _maxSystems = s.MaxSystems ?? "100";
        _maxDistance = s.MaxDistance ?? "50000";
        _minValue = s.MinValue ?? "100000";
        _useMappingValue = s.UseMappingValue;
        _avoidThargoids = s.AvoidThargoids;
        if (s.Route is { Systems.Count: > 0 } route)
        {
            _route = route;
            FillRows(route);
            _showForm = s.ShowForm;
        }
        _restoring = false;
    }

    private static int? ParseInt(string s) =>
        int.TryParse(s.Trim().Replace(" ", "").Replace(",", ""), NumberStyles.Integer, Inv, out var v) ? v : null;

    private static double? ParseDouble(string s) =>
        double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, Inv, out var v) ? v : null;
}

/// <summary>A system on a Road to Riches route.</summary>
public sealed class RichesSystemRow(RichesSystem system, int index)
{
    public string NumberText => index == 0 ? "◦" : index.ToString(CultureInfo.InvariantCulture);
    public string Name => system.Name;
    public string JumpsText => index == 0 || system.Jumps == 0 ? "" : system.Jumps == 1 ? "1 jump" : $"{system.Jumps} jumps";
    public string BodiesText => system.Bodies.Count switch { 0 => "", 1 => "1 body", var n => $"{n} bodies" };
    public string ValueText => system.Value > 0 ? "≈ " + RichesViewModel.Credits(system.Value) : "";
}

/// <summary>A body to scan, under its system.</summary>
public sealed class RichesBodyRow(RichesBody body, string systemName)
{
    /// <summary>"A 3" rather than the whole "Pro Aec AB-C d1-2 A 3".</summary>
    public string Name => body.Name.StartsWith(systemName, StringComparison.OrdinalIgnoreCase) && body.Name.Length > systemName.Length
        ? body.Name[systemName.Length..].Trim()
        : body.Name;
    public string FullName => body.Name;
    public string TypeText => body.Type ?? "";
    public bool IsTerraformable => body.IsTerraformable;
    public string DistanceText => body.Distance.ToString("#,0", CultureInfo.InvariantCulture) + " ls";
    public string ValueText => RichesViewModel.Credits(body.Value);
    public string ValueTip => $"Scan {RichesViewModel.Credits(body.ScanValue)}, with a surface scan {RichesViewModel.Credits(body.MappingValue)}";
}
