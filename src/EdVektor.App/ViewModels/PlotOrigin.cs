using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Spansh;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Where a Spansh plot starts when you are somewhere Spansh does not know (deep space): the plotters then start from
/// the nearest system Spansh knows instead. When the lookup of the current system already says Spansh does not know
/// it, the form warns before plotting and the swap happens by itself; when a plot fails from an unknown start, it
/// offers to plot again from the nearest known system.
/// </summary>
public sealed class PlotOrigin : ObservableObject
{
    private readonly RouteService _routes;
    private readonly SpanshPlotter _plotter;
    private readonly Func<string> _from;
    private bool _useNearest;
    private bool _canRetry;
    private string _notice = "";

    public PlotOrigin(RouteService routes, SpanshPlotter plotter, Func<string> from, Action plotAgain)
    {
        _routes = routes;
        _plotter = plotter;
        _from = from;
        RetryCommand = new RelayCommand(() =>
        {
            _useNearest = true;
            CanRetry = false;
            plotAgain();
        });
        routes.Changed += Refresh;
        routes.LookupsChanged += Refresh;
    }

    public RelayCommand RetryCommand { get; }

    /// <summary>The route starts where you are (the From box holds the current system).</summary>
    private bool FromIsHere => _routes.SystemName is { Length: > 0 } here && string.Equals(_from().Trim(), here, StringComparison.OrdinalIgnoreCase);

    /// <summary>The lookup of the current system on Spansh came back: Spansh does not have it.</summary>
    private bool HereUnknown => _routes is { SystemName: { } name, SystemAddress: { } id } &&
        _routes.Lookup.Spansh(new RouteStop(name, id, null, null)) is { Known: false };

    /// <summary>Before plotting: Spansh does not know where you are, so the plot will start from the nearest system it knows.</summary>
    public string Warning => FromIsHere && HereUnknown && _routes.Position is not null
        ? $"Spansh does not know {_routes.SystemName}. The plot will start from the nearest system Spansh knows instead."
        : "";
    public bool HasWarning => Warning.Length > 0;

    /// <summary>After a failed plot from where you are: try again from the nearest system Spansh knows.</summary>
    public bool CanRetry { get => _canRetry; private set => Set(ref _canRetry, value); }

    /// <summary>After a plot that started from the nearest known system instead: which one, and how far.</summary>
    public string Notice { get => _notice; private set { if (Set(ref _notice, value)) OnPropertyChanged(nameof(HasNotice)); } }
    public bool HasNotice => Notice.Length > 0;

    /// <summary>The From box changed, or what is known about where you are.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(Warning));
        OnPropertyChanged(nameof(HasWarning));
        if (!FromIsHere) CanRetry = false;
    }

    /// <summary>
    /// Where to plot from: <paramref name="from"/>, or the nearest system Spansh knows when Spansh does not know where
    /// you are (or a plot from there failed and you asked to try that). Throws <see cref="PlotException"/> when that
    /// lookup fails.
    /// </summary>
    public async Task<string> StartAsync(string from, Action<string> say, CancellationToken cancel)
    {
        var useNearest = _useNearest || HasWarning;
        _useNearest = false;
        CanRetry = false;
        Notice = "";
        if (!useNearest || !FromIsHere || _routes.Position is not { } here) return from;
        say("Looking up the nearest system Spansh knows…");
        var near = await Task.Run(() => _plotter.NearestAsync(here, cancel), cancel);
        Notice = $"Spansh does not know {_routes.SystemName}: the route starts from {near.Name}, {NavigationViewModel.Ly(near.Distance)} away.";
        return near.Name;
    }

    /// <summary>A plot failed: offer the nearest known system when it started where you are and that was not tried yet.</summary>
    public void Failed() => CanRetry = FromIsHere && !HasNotice && _routes.Position is not null;
}
