using System.Text.Json;

namespace EdVektor.Journal;

/// <summary>A route: the one the game plotted, or one another part of the app (a planner) hands over.</summary>
/// <param name="Source">What made it, for the page: "In-game route", "Spansh neutron plotter"...</param>
/// <param name="Stops">Every system on it, the origin first.</param>
/// <param name="Plotted">When it was made, when known.</param>
/// <param name="IsGameRoute">The game's own route (NavRoute.json).</param>
public sealed record PlannedRoute(string Source, IReadOnlyList<RouteStop> Stops, DateTimeOffset? Plotted, bool IsGameRoute)
{
    public const string GameSource = "In-game route";

    /// <summary>Goes round: after the last stop the first comes again (a trade loop). A last stop that repeats the
    /// first is left out of the circle.</summary>
    public bool Loop { get; init; }

    /// <summary>The stops of one lap: without a last stop that only closes the circle.</summary>
    public IReadOnlyList<RouteStop> Lap =>
        Stops.Count > 1 && Stops[^1].IsSameSystem(Stops[0].SystemAddress, Stops[0].Name) ? Stops.Take(Stops.Count - 1).ToList() : Stops;

    public static readonly PlannedRoute NoGameRoute = new(GameSource, [], null, true);

    public bool IsEmpty => Stops.Count == 0;
}

/// <summary>How often you have been to a system, by your own journal.</summary>
public sealed record SystemVisit(int Count, DateTimeOffset First, DateTimeOffset Last);

/// <summary>
/// Follows the current route from the journal: the game's plotted route (NavRoute / NavRouteClear and NavRoute.json),
/// a route handed over from elsewhere in the app that takes its place until <see cref="BackToGameRoute"/>, where the
/// commander is, and every system the journal says they have visited.
/// </summary>
/// <remarks>Not thread safe: feed it from one thread.</remarks>
public sealed class RouteTracker
{
    private readonly Dictionary<long, SystemVisit> _visitsById = [];
    private readonly Dictionary<string, SystemVisit> _visitsByName = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The events the tracker wants to see.</summary>
    public static readonly IReadOnlySet<string> Events = new HashSet<string> { "Location", "FSDJump", "CarrierJump", "NavRoute", "NavRouteClear", "FSDTarget" };

    public PlannedRoute GameRoute { get; private set; } = PlannedRoute.NoGameRoute;

    /// <summary>A route from elsewhere in the app; null while the game's route is shown.</summary>
    public PlannedRoute? FedRoute { get; private set; }

    /// <summary>The route the page shows.</summary>
    public PlannedRoute Active => FedRoute ?? GameRoute;

    public string? SystemName { get; private set; }
    public long? SystemAddress { get; private set; }
    public (double X, double Y, double Z)? Position { get; private set; }

    /// <summary>When the last NavRoute or NavRouteClear event was written (null: none seen).</summary>
    public DateTimeOffset? LastRouteEvent { get; private set; }

    /// <summary>True when the last route event was NavRoute, so NavRoute.json should be read.</summary>
    public bool RouteFilePending { get; private set; }

    /// <summary>
    /// The system the FSD is aimed at (the last FSDTarget), with its star class; null once you arrive there. The game
    /// writes the next hop's FSDTarget during the jump, before FSDJump, so arriving clears only the target you reached.
    /// </summary>
    public RouteStop? FsdTarget { get; private set; }

    /// <summary>How many recent jumps the pace is worked out from.</summary>
    public const int PaceJumps = 20;

    /// <summary>A gap between two jumps longer than this is a break (a stop, a scan, logging off), not the pace.</summary>
    public static readonly TimeSpan PaceBreak = TimeSpan.FromMinutes(15);

    private readonly List<DateTimeOffset> _jumpTimes = [];

    /// <summary>When the last hyperspace jump arrived; null before any.</summary>
    public DateTimeOffset? LastJump => _jumpTimes.Count > 0 ? _jumpTimes[^1] : null;

    /// <summary>
    /// The commander's own pace: the median time between the last <see cref="PaceJumps"/> jumps, breaks longer than
    /// <see cref="PaceBreak"/> left out, so a short stop barely moves it and a long one not at all. Null until three
    /// gaps are known.
    /// </summary>
    public TimeSpan? JumpPace
    {
        get
        {
            var gaps = new List<TimeSpan>();
            for (var i = 1; i < _jumpTimes.Count; i++)
            {
                var gap = _jumpTimes[i] - _jumpTimes[i - 1];
                if (gap > TimeSpan.Zero && gap <= PaceBreak) gaps.Add(gap);
            }
            if (gaps.Count < 3) return null;
            gaps.Sort();
            var mid = gaps.Count / 2;
            return gaps.Count % 2 == 1 ? gaps[mid] : (gaps[mid - 1] + gaps[mid]) / 2;
        }
    }

    /// <summary>Takes in one journal event.</summary>
    /// <returns>True if what the page shows may have changed.</returns>
    public bool Observe(string eventName, DateTimeOffset timestamp, JsonElement data)
    {
        switch (eventName)
        {
            case "Location" or "FSDJump" or "CarrierJump":
                var name = data.TryGetProperty("StarSystem", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                long? address = data.TryGetProperty("SystemAddress", out var a) && a.TryGetInt64(out var av) ? av : null;
                if (name is null) return false;
                if (FsdTarget?.IsSameSystem(address, name) == true) FsdTarget = null;
                SystemName = name;
                SystemAddress = address;
                Position = data.TryGetProperty("StarPos", out var p) && p.ValueKind == JsonValueKind.Array && p.GetArrayLength() == 3
                    ? (p[0].GetDouble(), p[1].GetDouble(), p[2].GetDouble()) : null;
                // A Location after loading the game is not a visit of its own.
                if (eventName != "Location" || !Visited(address, name)) AddVisit(address, name, timestamp);
                if (eventName == "FSDJump")
                {
                    _jumpTimes.Add(timestamp);
                    if (_jumpTimes.Count > PaceJumps + 1) _jumpTimes.RemoveAt(0);
                }
                return true;

            case "NavRoute":
                LastRouteEvent = timestamp;
                RouteFilePending = true;
                // Older games wrote the route into the event itself.
                if (data.TryGetProperty("Route", out var r) && r.ValueKind == JsonValueKind.Array && r.GetArrayLength() > 0)
                {
                    SetGameRoute(NavRouteFile.Parse(data.GetRawText()).Stops, timestamp);
                    RouteFilePending = false;
                }
                return true;

            case "FSDTarget":
                var target = data.TryGetProperty("Name", out var tn) && tn.ValueKind == JsonValueKind.String ? tn.GetString() : null;
                if (target is null) return false;
                long? targetAddress = data.TryGetProperty("SystemAddress", out var ta) && ta.TryGetInt64(out var tav) ? tav : null;
                var star = data.TryGetProperty("StarClass", out var sc) && sc.ValueKind == JsonValueKind.String ? sc.GetString() : null;
                FsdTarget = new RouteStop(target, targetAddress, star, null);
                return true;

            case "NavRouteClear":
                LastRouteEvent = timestamp;
                RouteFilePending = false;
                GameRoute = PlannedRoute.NoGameRoute;
                return true;
        }
        return false;
    }

    /// <summary>The contents of NavRoute.json after a NavRoute event (or at start).</summary>
    /// <returns>True when the file is as new as the last route event (so it is the right one).</returns>
    public bool ApplyRouteFile(IReadOnlyList<RouteStop> stops, DateTimeOffset? fileTime)
    {
        // The game writes the file just before the event; an older file is the previous route.
        if (LastRouteEvent is { } last && (fileTime is null || fileTime < last - TimeSpan.FromSeconds(5))) return false;
        if (stops.Count == 0) GameRoute = PlannedRoute.NoGameRoute;
        else SetGameRoute(stops, fileTime);
        RouteFilePending = false;
        return true;
    }

    /// <summary>Shows another route instead of the game's, until <see cref="BackToGameRoute"/>.</summary>
    public void Feed(PlannedRoute route) => FedRoute = route with { IsGameRoute = false };

    public void BackToGameRoute() => FedRoute = null;

    /// <summary>
    /// The route from elsewhere in the app has been flown to its end: the journal has you in its last system after it
    /// was made. A loop never ends, and a route with no time made is not judged.
    /// </summary>
    public bool FedRouteDone =>
        FedRoute is { Loop: false, Stops.Count: > 1, Plotted: { } made } fed
        && Visit(fed.Stops[^1]) is { } visit && visit.Last >= made;

    /// <summary>Where the commander is on the active route: the index of the current system, or -1 when not on it.</summary>
    public int CurrentIndex
    {
        get
        {
            var stops = Active.Stops;
            for (var i = stops.Count - 1; i >= 0; i--)
                if (stops[i].IsSameSystem(SystemAddress, SystemName)) return i;
            return -1;
        }
    }

    /// <summary>The stops still ahead: after the current system, or all but the origin when you are not on the route.</summary>
    public IReadOnlyList<RouteStop> Remaining
    {
        get
        {
            if (Active.Loop) return Ahead.Select(a => a.Stop).ToList();
            var stops = Active.Stops;
            if (stops.Count == 0) return [];
            var i = CurrentIndex;
            var from = i >= 0 ? i + 1 : Active.IsGameRoute ? 1 : 0;
            return stops.Skip(from).ToList();
        }
    }

    /// <summary>
    /// A looping route from the next stop on: every stop of the lap once, the one after where you are first, so the
    /// stop you just reached goes to the end. Off the route, the lap from its start. Index is the place in <see cref="PlannedRoute.Stops"/>.
    /// </summary>
    public IReadOnlyList<(RouteStop Stop, int Index)> Ahead
    {
        get
        {
            var lap = Active.Lap;
            if (lap.Count == 0) return [];
            var here = -1;
            for (var i = 0; i < lap.Count; i++)
                if (lap[i].IsSameSystem(SystemAddress, SystemName)) { here = i; break; }
            var start = here >= 0 ? here + 1 : 0;
            var count = here >= 0 ? lap.Count - 1 : lap.Count;
            return Enumerable.Range(0, count).Select(k => (start + k) % lap.Count).Select(i => (lap[i], i)).ToList();
        }
    }

    public SystemVisit? Visit(RouteStop stop) =>
        stop.SystemAddress is { } id && _visitsById.TryGetValue(id, out var v) ? v
        : _visitsByName.TryGetValue(stop.Name, out var w) ? w : null;

    public int VisitedSystems => Math.Max(_visitsById.Count, _visitsByName.Count);

    private bool Visited(long? address, string name) =>
        address is { } id ? _visitsById.ContainsKey(id) : _visitsByName.ContainsKey(name);

    private void AddVisit(long? address, string name, DateTimeOffset when)
    {
        var old = address is { } id && _visitsById.TryGetValue(id, out var v) ? v : _visitsByName.GetValueOrDefault(name);
        var visit = old is null ? new SystemVisit(1, when, when) : old with { Count = old.Count + 1, Last = when };
        if (address is { } key) _visitsById[key] = visit;
        _visitsByName[name] = visit;
    }

    private void SetGameRoute(IReadOnlyList<RouteStop> stops, DateTimeOffset? when) =>
        GameRoute = new PlannedRoute(PlannedRoute.GameSource, stops, when, true);
}
