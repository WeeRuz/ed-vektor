using EdVektor.App.ViewModels;
using EdVektor.Journal;
using EdVektor.Services.Alerts;

namespace EdVektor.App.Services;

/// <summary>
/// Follows the current system and the route and hands what is worth telling to <see cref="AlertService"/>: valuable
/// bodies, biological signals, species analysed, every body found, and the next star on the route. What the journal
/// history already held when the app started is taken in quietly, so only new things are told. On the UI thread.
/// </summary>
public sealed class AlertWatcher
{
    private readonly AlertService _alerts;
    private readonly CurrentSystemService _system;
    private readonly RouteService _routes;
    private readonly ExplorationAlerts _exploration = new();
    private readonly RouteAlerts _route = new();
    private bool _systemSeeded;
    private bool _routeSeeded;

    public AlertWatcher(AlertService alerts, JournalService journal, CurrentSystemService system, RouteService routes)
    {
        _alerts = alerts;
        _system = system;
        _routes = routes;
        // The history was read (again): what it holds is old news.
        journal.HistoryLoaded += _ =>
        {
            _systemSeeded = false;
            _routeSeeded = false;
        };
        system.Changed += SystemChanged;
        routes.Changed += RouteChanged;
        routes.LookupsChanged += LookupsChanged;
        if (system.IsReady) SystemChanged();
        if (routes.IsReady) RouteChanged();
    }

    private bool Wants(AlertKind kind) => _alerts.Settings.Wants(kind);

    private void SystemChanged()
    {
        if (!_system.IsReady || _system.Current is not { } current) return;
        var high = SystemViewOption.HighValueAt;
        if (!_systemSeeded)
        {
            _systemSeeded = true;
            _exploration.Seed(current, high);
            return;
        }
        foreach (var a in _exploration.Check(current, high, Wants, DateTimeOffset.Now)) _alerts.Fire(a);
    }

    private RouteStop? Next => _routes.IsLoop ? (_routes.Ahead.Count > 0 ? _routes.Ahead[0].Stop : null) : _routes.Remaining.FirstOrDefault();

    private void RouteChanged()
    {
        if (!_routes.IsReady) return;
        if (!_routeSeeded)
        {
            _routeSeeded = true;
            _route.Seed(Next);
            return;
        }
        foreach (var a in _route.Check(Next, Wants, DateTimeOffset.Now)) _alerts.Fire(a);
        LookupsChanged();
    }

    private void LookupsChanged()
    {
        if (!_routeSeeded || !_routes.IsReady || Next is not { } next || !Wants(AlertKind.RouteUnknown)) return;
        var row = new RouteStopRow(next, 1, null, false, true, true, true, _routes);
        if (row.Edsm is null || row.IsSpanshPending) return; // wait for both answers
        if (_route.Lookup(next.Name, row.IsUnknownToBoth, row.IsEdsmMissingBodies, DateTimeOffset.Now) is { } a) _alerts.Fire(a);
    }
}
