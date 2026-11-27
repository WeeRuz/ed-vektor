using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Spansh;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Navigation → Colonisation plotter: Spansh's colonisation plotter. A chain of systems from a colonised system to the
/// one you want, each in colonisation range of the one before, so claiming and building each in turn brings the target
/// into reach.
/// </summary>
public sealed class ColonisationPlotterViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The question and the last answer, kept between runs.</summary>
    public const string StateFile = "colonisation-plotter.json";

    private readonly RouteService _routes;
    private readonly Connections _connections;
    private readonly Action _showRoute;
    private CancellationTokenSource? _plotting;
    private string _from = "";
    private string _to = "";
    private string _error = "";
    private string _progressText = "";
    private ColonisationRoute? _route;
    private bool _showForm = true;
    private bool _restoring;

    public ColonisationPlotterViewModel(RouteService routes, Connections connections, Action showRoute, Action openAccounts)
    {
        _routes = routes;
        _connections = connections;
        _showRoute = showRoute;
        PlotCommand = new RelayCommand(() => _ = PlotAsync());
        CancelCommand = new RelayCommand(() => _plotting?.Cancel());
        FromHereCommand = new RelayCommand(() => From = _routes.SystemName ?? From);
        ToHereCommand = new RelayCommand(() => To = _routes.SystemName ?? To);
        SwapCommand = new RelayCommand(() => (From, To) = (To, From));
        FlyCommand = new RelayCommand(Fly);
        EditCommand = new RelayCommand(() => ShowForm = true);
        OpenAccountsCommand = new RelayCommand(openAccounts);
        connections.Changed += () =>
        {
            OnPropertyChanged(nameof(SpanshOff));
            OnPropertyChanged(nameof(CanPlot));
        };
        Restore();
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(From) or nameof(To) or nameof(ShowForm)) Save();
        };
    }

    public RelayCommand PlotCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand FromHereCommand { get; }
    public RelayCommand ToHereCommand { get; }
    public RelayCommand SwapCommand { get; }
    public RelayCommand FlyCommand { get; }
    public RelayCommand EditCommand { get; }
    public RelayCommand OpenAccountsCommand { get; }

    // ---- The question ----

    /// <summary>A colonised system to start from; empty lets Spansh pick.</summary>
    public string From { get => _from; set => Set(ref _from, value ?? ""); }
    public string To { get => _to; set => Set(ref _to, value ?? ""); }
    public string HereText => _routes.SystemName is { } s ? "You are in " + s : "";

    /// <summary>The form; folded away after a plot so the route gets the room.</summary>
    public bool ShowForm { get => _showForm; private set { if (Set(ref _showForm, value)) OnPropertyChanged(nameof(QuestionText)); } }

    public string QuestionText => $"{(string.IsNullOrWhiteSpace(From) ? "Nearest colonised system" : From)}  →  {To}";

    public bool SpanshOff => !_connections.Config.SpanshLookups;

    // ---- Plotting ----

    public bool IsPlotting => _plotting is not null;
    public bool CanPlot => !IsPlotting && !SpanshOff;
    public string ProgressText { get => _progressText; private set => Set(ref _progressText, value); }
    public string Error { get => _error; private set { if (Set(ref _error, value)) OnPropertyChanged(nameof(HasError)); } }
    public bool HasError => Error.Length > 0;

    // ---- The route ----

    public ObservableCollection<ColonisationHopRow> Rows { get; } = [];
    public bool HasRoute => _route is not null;
    public string SummaryText => _route is not { } r ? "" :
        r.Claims == 0 ? "The target is already in colonisation range: claim it straight away."
        : $"{r.Claims} {(r.Claims == 1 ? "system" : "systems")} to claim, the target included · {NavigationViewModel.Ly(r.Distance)} in all";
    public string RouteTitle => _route is not { } r ? "" : $"{r.Hops[0].Name}  →  {r.Hops[^1].Name}";
    public string WebUrl => _route?.WebUrl ?? "";

    private async Task PlotAsync()
    {
        if (IsPlotting) return;
        if (string.IsNullOrWhiteSpace(To))
        {
            Error = "Fill in the system you want to reach.";
            return;
        }
        var request = new ColonisationRequest(string.IsNullOrWhiteSpace(From) ? null : From, To);
        Error = "";
        _plotting = new CancellationTokenSource();
        RaisePlotting();
        var progress = new Progress<TimeSpan>(waited => ProgressText = $"Spansh is plotting… {waited.TotalSeconds:0} s");
        ProgressText = "Sending the question to Spansh…";
        try
        {
            Show(await Task.Run(() => _connections.Plotter.PlotAsync(request, progress, _plotting.Token)));
        }
        catch (OperationCanceledException)
        {
            Error = "Stopped.";
        }
        catch (PlotException ex)
        {
            Error = ex.Message;
        }
        finally
        {
            _plotting.Dispose();
            _plotting = null;
            ProgressText = "";
            RaisePlotting();
        }
    }

    private void Show(ColonisationRoute route)
    {
        _route = route;
        Fill(route);
        ShowForm = false;
        Save();
        foreach (var n in new[] { nameof(HasRoute), nameof(SummaryText), nameof(RouteTitle), nameof(WebUrl) })
            OnPropertyChanged(n);
    }

    private void Fill(ColonisationRoute route)
    {
        Rows.Clear();
        for (var i = 0; i < route.Hops.Count; i++) Rows.Add(new ColonisationHopRow(route.Hops[i], i, i == route.Hops.Count - 1));
    }

    /// <summary>Makes the chain the current route, until "Back to game route".</summary>
    private void Fly()
    {
        if (_route is not { } r) return;
        var stops = r.Hops.Select(h => new RouteStop(h.Name, h.Id64, null, h.Position)).ToList();
        _routes.Feed(new PlannedRoute("Spansh colonisation plotter", stops, DateTimeOffset.Now, false));
        _showRoute();
    }

    private void RaisePlotting()
    {
        OnPropertyChanged(nameof(IsPlotting));
        OnPropertyChanged(nameof(CanPlot));
    }

    public sealed record State(string From, string To, bool ShowForm, ColonisationRoute? Route);

    private void Save()
    {
        if (_restoring) return;
        SavedState.Save(StateFile, new State(From, To, ShowForm, _route));
    }

    private void Restore()
    {
        if (SavedState.Load<State>(StateFile) is not { } s) return;
        _restoring = true;
        _from = s.From ?? "";
        _to = s.To ?? "";
        if (s.Route is { Hops.Count: > 0 } route)
        {
            _route = route;
            Fill(route);
            _showForm = s.ShowForm;
        }
        _restoring = false;
    }
}

/// <summary>One system of a colonisation route.</summary>
public sealed class ColonisationHopRow(ColonisationHop hop, int index, bool isTarget)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public string NumberText => index == 0 ? "◦" : index.ToString(Inv);
    public string Name => hop.Name;
    public bool IsStart => index == 0;
    public bool IsTarget => isTarget && index > 0;
    public bool IsClaim => index > 0 && !isTarget;
    public string DistanceText => hop.Distance > 0 ? NavigationViewModel.Ly(hop.Distance) : "";
    public string LeftText => hop.DistanceToDestination > 0 ? NavigationViewModel.Ly(hop.DistanceToDestination) : "";
    public string BodiesText => hop.Bodies is { } b ? b.ToString(Inv) : "";
    public string ValueText => hop.ScanValue is { } v && v > 0 ? Format.CreditsShort(v) : "";
}
