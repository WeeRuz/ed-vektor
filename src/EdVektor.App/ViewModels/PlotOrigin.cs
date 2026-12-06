using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Spansh;

namespace EdVektor.App.ViewModels;

/// <summary>
/// The ends of a Spansh plot when Spansh does not know them (deep space). The start: when you plot from where you are
/// and Spansh does not know it, the plot starts from the nearest system Spansh knows. The destination: when the game
/// has told about it (targeted in the galaxy map, or on the game's route) and Spansh does not know it, the plot can aim
/// for the nearest system Spansh knows to it instead ("Aim near the destination", shared by the plotters and kept).
/// The form warns before plotting; when a plot fails, it offers to try again that way.
/// </summary>
public sealed class PlotOrigin : ObservableObject
{
    private readonly RouteService _routes;
    private readonly SpanshPlotter _plotter;
    private readonly Func<string> _from;
    private readonly Func<string> _to;
    private bool _useNearest;
    private bool _aimNear;
    private bool _canRetry;
    private bool _canRetryTo;
    private string _notice = "";

    public PlotOrigin(RouteService routes, SpanshPlotter plotter, Func<string> from, Func<string> to, Action plotAgain)
    {
        _routes = routes;
        _plotter = plotter;
        _from = from;
        _to = to;
        RetryCommand = new RelayCommand(() =>
        {
            _useNearest = true;
            CanRetry = false;
            plotAgain();
        });
        RetryToCommand = new RelayCommand(() =>
        {
            _aimNear = true;
            CanRetryTo = false;
            plotAgain();
        });
        routes.Changed += Refresh;
        routes.LookupsChanged += Refresh;
        routes.PlotPreferencesChanged += Refresh;
    }

    public RelayCommand RetryCommand { get; }
    public RelayCommand RetryToCommand { get; }

    // ---- The start ----

    /// <summary>The route starts where you are (the From box holds the current system).</summary>
    private bool FromIsHere => _routes.SystemName is { Length: > 0 } here && string.Equals(_from().Trim(), here, StringComparison.OrdinalIgnoreCase);

    private bool HereUnknown => _routes is { SystemName: { } name, SystemAddress: { } id } && Unknown(new RouteStop(name, id, null, null));

    /// <summary>Before plotting: Spansh does not know where you are, so the plot will start from the nearest system it knows.</summary>
    public string Warning => FromIsHere && HereUnknown && _routes.Position is not null
        ? $"Spansh does not know {_routes.SystemName}. The plot will start from the nearest system Spansh knows instead."
        : "";
    public bool HasWarning => Warning.Length > 0;

    /// <summary>After a failed plot from where you are: try again from the nearest system Spansh knows.</summary>
    public bool CanRetry { get => _canRetry; private set => Set(ref _canRetry, value); }

    // ---- The destination ----

    /// <summary>Aim for the nearest system Spansh knows when it does not know the destination. Shared by the plotters, kept.</summary>
    public bool AimNearDestination
    {
        get => _routes.AimNearDestination;
        set => _routes.AimNearDestination = value;
    }

    /// <summary>The destination as the game told about it, with where it is (from the route, else from its address).</summary>
    private (RouteStop Stop, (double X, double Y, double Z) Position)? Destination =>
        _routes.Known(_to()) is { } stop && (stop.Position ?? (stop.SystemAddress is { } id ? SystemAddress.Locate(id).Position : null)) is { } pos
            ? (stop, pos)
            : null;

    private bool DestinationUnknown => Destination is { } d && Unknown(d.Stop);

    /// <summary>Before plotting: Spansh does not know the destination.</summary>
    public string DestinationWarning => Destination is not { } d || !DestinationUnknown ? ""
        : AimNearDestination ? $"Spansh does not know {d.Stop.Name}. The route will aim for the nearest system Spansh knows to it."
        : $"Spansh does not know {d.Stop.Name}. Tick \"Aim near the destination\" to aim for the nearest system it knows instead.";
    public bool HasDestinationWarning => DestinationWarning.Length > 0;

    /// <summary>After a failed plot to a destination the game told about: aim for the nearest known system to it.</summary>
    public bool CanRetryTo { get => _canRetryTo; private set => Set(ref _canRetryTo, value); }
    public string RetryToText => Destination is { } d ? $"Aim for the nearest system Spansh knows to {d.Stop.Name}" : "";

    // ---- Both ----

    /// <summary>After a plot that used a nearby known system instead: which, and how far.</summary>
    public string Notice { get => _notice; private set { if (Set(ref _notice, value)) OnPropertyChanged(nameof(HasNotice)); } }
    public bool HasNotice => Notice.Length > 0;

    private bool Unknown(RouteStop stop) => stop.SystemAddress is not null && _routes.Lookup.Spansh(stop) is { Known: false };

    /// <summary>The From or To box changed, or what is known about the systems.</summary>
    public void Refresh()
    {
        foreach (var name in new[]
                 {
                     nameof(Warning), nameof(HasWarning), nameof(AimNearDestination), nameof(DestinationWarning),
                     nameof(HasDestinationWarning), nameof(RetryToText),
                 })
            OnPropertyChanged(name);
        if (!FromIsHere) CanRetry = false;
        if (Destination is null) CanRetryTo = false;
    }

    /// <summary>
    /// Where to plot from and to: <paramref name="from"/> and <paramref name="to"/>, or the nearest systems Spansh knows
    /// when it does not know them (see the class). Throws <see cref="PlotException"/> when a lookup fails.
    /// </summary>
    public async Task<(string From, string To)> EndsAsync(string from, string to, Action<string> say, CancellationToken cancel)
    {
        var nearStart = _useNearest || HasWarning;
        var nearEnd = _aimNear || AimNearDestination && DestinationUnknown;
        _useNearest = _aimNear = false;
        CanRetry = CanRetryTo = false;
        Notice = "";
        var notes = new List<string>();
        if (nearStart && FromIsHere && _routes.Position is { } here)
        {
            say("Looking up the nearest system Spansh knows to where you are…");
            var near = await Task.Run(() => _plotter.NearestAsync(here, cancel), cancel);
            notes.Add($"Spansh does not know {_routes.SystemName}: the route starts from {near.Name}, {NavigationViewModel.Ly(near.Distance)} away.");
            from = near.Name;
        }
        if (nearEnd && Destination is { } d)
        {
            say($"Looking up the nearest system Spansh knows to {d.Stop.Name}…");
            var near = await Task.Run(() => _plotter.NearestAsync(d.Position, cancel), cancel);
            notes.Add($"Spansh does not know {d.Stop.Name}: the route aims for {near.Name}, about {NavigationViewModel.Ly(near.Distance)} from it.");
            to = near.Name;
        }
        Notice = string.Join("\n", notes);
        return (from, to);
    }

    /// <summary>A plot failed: offer the nearest known systems for ends that were not swapped yet.</summary>
    public void Failed()
    {
        CanRetry = FromIsHere && !Notice.Contains("starts from") && _routes.Position is not null;
        CanRetryTo = Destination is not null && !Notice.Contains("aims for");
    }
}
