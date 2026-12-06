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
    private readonly JournalService _journal;
    private readonly ExplorationAlerts _exploration = new();
    private readonly RouteAlerts _route = new();
    private readonly GravityAlerts _gravity = new();
    private readonly LookupAlerts _lookup = new();
    private bool _systemSeeded;
    private bool _routeSeeded;

    public AlertWatcher(AlertService alerts, JournalService journal, CurrentSystemService system, RouteService routes)
    {
        _alerts = alerts;
        _system = system;
        _routes = routes;
        _journal = journal;
        // Own alerts: after the current system has taken the same lines in (it listens first), so the body is known.
        journal.LiveEntries += CustomEntries;
        // The history was read (again): what it holds is old news.
        journal.HistoryLoaded += _ =>
        {
            _systemSeeded = false;
            _routeSeeded = false;
        };
        system.Changed += SystemChanged;
        system.LookupsChanged += HereLookups;
        // A planet's gravity, as orbital cruise begins (Status.json gives its name with latitude/longitude).
        journal.SurfaceChanged += SurfaceChanged;
        routes.Changed += RouteChanged;
        routes.LookupsChanged += LookupsChanged;
        if (system.IsReady) SystemChanged();
        if (routes.IsReady) RouteChanged();
    }

    private bool Wants(AlertKind kind) => _alerts.Settings.Wants(kind);

    private void SurfaceChanged()
    {
        var s = _journal.Surface;
        var inShip = s is not null && ApproachRules.Phase(s.Flags, s.Flags2) is ApproachPhase.OrbitalCruise or ApproachPhase.Glide or ApproachPhase.Flight;
        var name = inShip ? s!.BodyName : null;
        var sys = _system.IsReady ? _system.Current : null;
        var body = name is null || sys is null ? null
            : sys.Bodies.Values.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));
        var shortName = name is null ? "" : sys is null ? name : AlertWords.BodyShort(name, sys.Name);
        if (_gravity.Near(name, shortName, body?.Gravity, Wants, DateTimeOffset.Now) is { } a) _alerts.Fire(a);
    }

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
        HereLookups();
    }

    /// <summary>EDSM or Spansh answered (or the system changed): tell when Spansh knows more bodies than EDSM. Cache reads only.</summary>
    private void HereLookups()
    {
        if (!_systemSeeded || !_system.IsReady || _system.Current is not { } current || _system.Here is not { } here || _system.Lookup is not { } lookup) return;
        var edsm = lookup.Edsm(here);
        var spansh = lookup.Spansh(here);
        if (_lookup.Check(current.Name, current.Address, edsm, spansh, Wants, DateTimeOffset.Now) is { } a) _alerts.Fire(a);
        if (_lookup.CheckSpanshLacks(current.Name, current.Address, edsm, spansh, Wants, DateTimeOffset.Now) is { } b) _alerts.Fire(b);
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
        if (!_routeSeeded || !_routes.IsReady || Next is not { } next) return;
        var row = new RouteStopRow(next, 1, null, false, true, true, true, _routes);
        // The next stop: one database knows bodies the other lacks (your scans would fill it in).
        if (row.Edsm is not null && row.Spansh is not null)
        {
            if (_lookup.Check(next.Name, next.SystemAddress, row.Edsm, row.Spansh, Wants, DateTimeOffset.Now) is { } m) _alerts.Fire(m);
            if (_lookup.CheckSpanshLacks(next.Name, next.SystemAddress, row.Edsm, row.Spansh, Wants, DateTimeOffset.Now) is { } l) _alerts.Fire(l);
        }
        if (!Wants(AlertKind.RouteUnknown)) return;
        if (row.Edsm is null || row.IsSpanshPending) return; // wait for both answers
        if (_route.Lookup(next.Name, row.IsUnknownToBoth, row.IsEdsmMissingBodies, DateTimeOffset.Now) is { } a) _alerts.Fire(a);
    }

    // ---- Own alerts (System › Alerts › Make your own alert) ----

    private void CustomEntries(IReadOnlyList<JournalEntry> entries)
    {
        var defs = _alerts.Settings.Custom;
        if (defs.Count == 0 || !_alerts.Settings.Enabled) return;
        foreach (var entry in entries)
        {
            var wanted = defs.Where(d => d.Events.Contains(entry.Event, StringComparer.OrdinalIgnoreCase)
                                         && _alerts.Settings.Wants(d.Kind)).ToList();
            if (wanted.Count == 0) continue;
            if (Context(entry) is not { } c) continue;
            foreach (var d in wanted)
                if (CustomTemplate.Evaluate(d, c) is { } a) _alerts.Fire(a);
        }
    }

    /// <summary>What an own alert's variables read for <paramref name="entry"/>; null when the line can't be read.</summary>
    public AlertContext? Context(JournalEntry entry)
    {
        if (JournalFiles.ReadLine(entry) is not { } line) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(line);
            return new AlertContext(entry.Event, entry.Timestamp, doc.RootElement.Clone(), _system.Current, Facts());
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The newest journal line of one of <paramref name="events"/> (the builder's preview fills the line in from it);
    /// null when the journal has none.
    /// </summary>
    public AlertContext? Latest(IReadOnlyList<string> events)
    {
        if (events.Count == 0) return null;
        var all = _journal.Entries;
        for (var i = all.Count - 1; i >= 0; i--)
            if (events.Contains(all[i].Event, StringComparer.OrdinalIgnoreCase))
                return Context(all[i]);
        return null;
    }

    /// <summary>Your newest journal line of each of <paramref name="events"/> that has one (for the field lists).</summary>
    public List<AlertContext> LatestEach(IReadOnlyList<string> events) =>
        [.. events.Select(e => Latest([e])).OfType<AlertContext>()];

    /// <summary>The commander, the ship and the route as the app knows them now.</summary>
    public AlertFacts Facts()
    {
        var cmdr = _journal.Commander;
        var next = Next;
        var remaining = _routes.IsReady ? _routes.Remaining : [];
        double? ly = null;
        if (remaining.Count > 0)
        {
            double total = 0;
            var stops = _routes.Active.Stops;
            var previous = _routes.CurrentIndex >= 0 && _routes.CurrentIndex < stops.Count ? stops[_routes.CurrentIndex] : null;
            foreach (var stop in remaining)
            {
                if (previous?.DistanceTo(stop) is { } d) total += d;
                previous = stop;
            }
            ly = total > 0 ? total : null;
        }
        return new AlertFacts
        {
            Commander = cmdr.Commander,
            Credits = cmdr.Credits,
            Ship = cmdr.Ship,
            UnsoldCartographic = cmdr.CartographicValue,
            UnsoldExobiology = cmdr.ExobiologyValue,
            UnsoldSamples = cmdr.ExobiologySamples,
            NextSystem = next?.Name,
            NextStar = next?.StarClass is { Length: > 0 } c ? c : next?.IsNeutron == true ? "N" : null,
            NextScoopable = next is null || (next.StarClass is not { Length: > 0 } && next.Hints is null) ? null : next.IsScoopable,
            JumpsLeft = _routes.IsReady && !_routes.Active.IsEmpty ? remaining.Count : null,
            Destination = _routes.IsReady && !_routes.Active.IsEmpty && !_routes.IsLoop ? _routes.Active.Stops[^1].Name : null,
            LightYearsLeft = ly,
            HighValue = SystemViewOption.HighValueAt,
            Edsm = _system.Here is { } here ? _system.Lookup?.Edsm(here) : null,
            Spansh = _system.Here is { } here2 ? _system.Lookup?.Spansh(here2) : null,
        };
    }
}
