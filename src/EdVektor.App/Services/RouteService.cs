using System.Text.Json;
using Avalonia.Threading;
using EdVektor.Journal;
using EdVektor.Services.Systems;

namespace EdVektor.App.Services;

/// <summary>
/// The current route for the whole app. By default the game's plotted route, followed live from the journal; other
/// parts of the app (a Spansh plotter, later) can <see cref="Feed"/> a route of their own, and
/// <see cref="BackToGameRoute"/> returns to the game's. The next <see cref="Lookahead"/> stops are looked up on EDSM
/// and Spansh. Lives on the UI thread; <see cref="Changed"/> is raised there.
/// </summary>
public sealed class RouteService : IDisposable
{
    /// <summary>How many of the next jumps are looked up.</summary>
    public const int Lookahead = 10;

    /// <summary>The fed route, kept between runs (none: the game's route is shown).</summary>
    public const string StateFile = "current-route.json";

    /// <summary>The two "copy the next system" switches, kept between runs.</summary>
    public const string CopyStateFile = "route-copy.json";

    private readonly JournalService _journal;
    private RouteTracker _tracker = new();
    private CopySettings _copy = new(false, false);
    private PlotPreferences _plot = new(false);
    private GameMode? _lastMode;
    private int _generation;
    private DispatcherTimer? _retry;

    public RouteService(JournalService journal, SystemLookup lookup)
    {
        _journal = journal;
        Lookup = lookup;
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        journal.TargetChanged += TargetMayHaveChanged;
        journal.ModeChanged += TargetMayHaveChanged;
        journal.ModeChanged += OnModeChanged;
        _lastMode = journal.Mode;
        _copy = SavedState.Load<CopySettings>(CopyStateFile) ?? _copy;
        _plot = SavedState.Load<PlotPreferences>(PlotStateFile) ?? _plot;
        lookup.Changed += () => Dispatcher.UIThread.Post(() => Perf.Raise(LookupsChanged, "Route LookupsChanged"));
        if (SavedState.Load<PlannedRoute>(StateFile) is { Stops.Count: > 0 } saved) _tracker.Feed(saved);
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
    }

    public SystemLookup Lookup { get; }

    /// <summary>The route, the commander's place on it or the visits changed.</summary>
    public event Action? Changed;

    /// <summary>An EDSM or Spansh answer came in (or a lookup started).</summary>
    public event Action? LookupsChanged;

    /// <summary>False until the journal history has been read.</summary>
    public bool IsReady { get; private set; }

    public PlannedRoute Active => _tracker.Active;
    public bool IsGameRoute => _tracker.FedRoute is null;
    public bool HasGameRoute => !_tracker.GameRoute.IsEmpty;

    /// <summary>The route the game plotted (NavRoute.json), even while a fed route is shown.</summary>
    public PlannedRoute GameRoute => _tracker.GameRoute;
    public string? SystemName => _tracker.SystemName;
    public long? SystemAddress => _tracker.SystemAddress;

    /// <summary>Your own time per jump, from the journal (see <see cref="RouteTracker.JumpPace"/>).</summary>
    public TimeSpan? JumpPace => _tracker.JumpPace;
    public DateTimeOffset? LastJump => _tracker.LastJump;
    public int CurrentIndex => _tracker.CurrentIndex;
    public IReadOnlyList<RouteStop> Remaining => _tracker.Remaining;
    public SystemVisit? Visit(RouteStop stop) => _tracker.Visit(stop);

    /// <summary>
    /// The system the game is aimed at next (Status.json Destination while the game runs, else the last FSDTarget not
    /// reached yet): the stop on the route when it is on it (with what the planner knows), else just the system, with
    /// its star class from FSDTarget. Null when the game has no system targeted.
    /// </summary>
    public RouteStop? Target { get; private set; }

    /// <summary>Where <see cref="Target"/> is on the active route; -1 when it is not on it (or there is none).</summary>
    public int TargetIndex { get; private set; } = -1;

    /// <summary>Where you are in the galaxy (from the last jump).</summary>
    public (double X, double Y, double Z)? Position => _tracker.Position;

    private (RouteStop? Stop, int Index) FindTarget()
    {
        long? address;
        string? name;
        if (_journal.Mode is not null)
        {
            // The game runs: Status.json says what is targeted. A body in this system is not a jump.
            var t = _journal.Target;
            if (t.TargetSystem is not { } system || system == _tracker.SystemAddress) return (null, -1);
            address = system;
            name = t.TargetName;
        }
        else
        {
            if (_tracker.FsdTarget is not { } last) return (null, -1);
            address = last.SystemAddress;
            name = last.Name;
        }
        var stops = Active.Stops;
        var from = Math.Max(0, CurrentIndex);
        for (var i = from; i < stops.Count; i++)
            if (stops[i].IsSameSystem(address, name)) return (stops[i], i);
        for (var i = 0; i < from; i++)
            if (stops[i].IsSameSystem(address, name)) return (stops[i], i);
        if (_tracker.FsdTarget is { } fsd && fsd.IsSameSystem(address, name)) return (fsd, -1);
        return name is { Length: > 0 } ? (new RouteStop(name, address, null, null), -1) : (null, -1);
    }

    private void TargetMayHaveChanged()
    {
        if (!IsReady) return;
        var (stop, index) = FindTarget();
        if (stop == Target && index == TargetIndex) return;
        Updated();
    }

    /// <summary>The commander in the journal (to tell "you" apart from other discoverers).</summary>
    public string? Commander => _journal.Commander.Commander;

    /// <summary>Shows <paramref name="route"/> instead of the game's route.</summary>
    public void Feed(PlannedRoute route)
    {
        _tracker.Feed(route);
        SavedState.Save(StateFile, _tracker.FedRoute);
        Updated();
    }

    /// <summary>The route goes round (only a route from a planner can).</summary>
    public bool IsLoop => _tracker.Active.Loop;

    /// <summary>A looping route from the next stop on (see <see cref="RouteTracker.Ahead"/>).</summary>
    public IReadOnlyList<(RouteStop Stop, int Index)> Ahead => _tracker.Ahead;

    /// <summary>Copy the next system to the clipboard after each jump (the journal's FSDJump).</summary>
    public bool CopyAfterJump
    {
        get => _copy.AfterJump;
        set { if (_copy.AfterJump != value) SetCopy(_copy with { AfterJump = value }); }
    }

    /// <summary>Copy the next system to the clipboard when the galaxy map opens (Status.json GuiFocus).</summary>
    public bool CopyOnGalaxyMap
    {
        get => _copy.OnGalaxyMap;
        set { if (_copy.OnGalaxyMap != value) SetCopy(_copy with { OnGalaxyMap = value }); }
    }

    private void SetCopy(CopySettings copy)
    {
        _copy = copy;
        SavedState.Save(CopyStateFile, _copy);
        CopySettingsChanged?.Invoke();
    }

    /// <summary>The plotters' shared choices, kept between runs.</summary>
    public const string PlotStateFile = "plot-preferences.json";

    /// <summary>Plotters aim for the nearest system Spansh knows when it does not know the destination.</summary>
    public bool AimNearDestination
    {
        get => _plot.AimNearDestination;
        set
        {
            if (_plot.AimNearDestination == value) return;
            _plot = _plot with { AimNearDestination = value };
            SavedState.Save(PlotStateFile, _plot);
            PlotPreferencesChanged?.Invoke();
        }
    }

    public event Action? PlotPreferencesChanged;

    /// <summary>
    /// A system the game has told about by <paramref name="name"/>: the one targeted in the galaxy map, or a stop on the
    /// game's route; with its address and, from the route, where it is. Null when the game has not mentioned it.
    /// </summary>
    public RouteStop? Known(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return null;
        bool Is(RouteStop? s) => s is not null && string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase);
        if (GameRoute.Stops.LastOrDefault(Is) is { } onRoute) return onRoute;
        if (Is(Target)) return Target;
        return Is(_tracker.FsdTarget) ? _tracker.FsdTarget : null;
    }

    /// <summary>A copy switch was changed.</summary>
    public event Action? CopySettingsChanged;

    /// <summary>The next system should be on the clipboard: the name to copy. On the UI thread; the window does the copying.</summary>
    public event Action<string>? CopyRequested;

    /// <summary>The next stop to jump to: the first of <see cref="Remaining"/> (on a loop, the one after the stop you are at).</summary>
    public RouteStop? NextStop => Remaining.Count > 0 ? Remaining[0] : null;

    private void RequestCopy()
    {
        if (NextStop is { Name.Length: > 0 } next) CopyRequested?.Invoke(next.Name);
    }

    private void OnModeChanged()
    {
        var mode = _journal.Mode;
        var opened = mode == GameMode.GalaxyMap && _lastMode != GameMode.GalaxyMap;
        _lastMode = mode;
        if (opened && _copy.OnGalaxyMap && IsReady) RequestCopy();
    }

    /// <summary>Switches looping on or off for the route from a planner; kept between runs.</summary>
    public void SetLoop(bool on)
    {
        if (_tracker.FedRoute is not { } fed || fed.Loop == on) return;
        _tracker.Feed(fed with { Loop = on });
        SavedState.Save(StateFile, _tracker.FedRoute);
        Updated();
    }

    public void BackToGameRoute()
    {
        _tracker.BackToGameRoute();
        SavedState.Save<PlannedRoute>(StateFile, null);
        Updated();
    }

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        var folder = _journal.Folder;
        var fed = _tracker.FedRoute;
        IsReady = false;
        // Reading back a few thousand lines takes a moment: off the UI thread.
        Task.Run(() =>
        {
            var tracker = new RouteTracker();
            foreach (var e in entries) Apply(tracker, e);
            var (stops, time) = NavRouteFile.Read(folder);
            tracker.ApplyRouteFile(stops, time);
            if (fed is not null) tracker.Feed(fed);
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                _tracker = tracker;
                IsReady = true;
                Updated();
            });
        });
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (!IsReady) return;
        var changed = false;
        foreach (var e in entries) changed |= Apply(_tracker, e);
        if (_tracker.RouteFilePending) ReadRouteFile(0);
        if (changed) Updated();
        // After the jump the route has moved on: what is next is what to have ready for the galaxy map.
        if (_copy.AfterJump && entries.Any(e => e.Event == "FSDJump")) RequestCopy();
    }

    /// <summary>The game writes NavRoute.json around the event; if it is not there yet, look again shortly.</summary>
    private void ReadRouteFile(int attempt)
    {
        var (stops, time) = NavRouteFile.Read(_journal.Folder);
        if (_tracker.ApplyRouteFile(stops, time))
        {
            Updated();
            return;
        }
        if (attempt >= 5) return;
        _retry?.Stop();
        _retry = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _retry.Tick += (_, _) =>
        {
            _retry!.Stop();
            if (_tracker.RouteFilePending) ReadRouteFile(attempt + 1);
        };
        _retry.Start();
    }

    private static bool Apply(RouteTracker tracker, JournalEntry entry)
    {
        if (!RouteTracker.Events.Contains(entry.Event) || JournalFiles.ReadLine(entry) is not { } line) return false;
        try
        {
            using var doc = JsonDocument.Parse(line);
            return tracker.Observe(entry.Event, entry.Timestamp, doc.RootElement);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private void Updated()
    {
        // A route from a planner that has been flown to its end goes away, so leaving its last system does not show
        // the whole route again (issue #200).
        if (_tracker.FedRouteDone)
        {
            _tracker.BackToGameRoute();
            SavedState.Save<PlannedRoute>(StateFile, null);
        }
        (Target, TargetIndex) = FindTarget();
        Lookup.Want([.. (Target is { } t && TargetIndex < 0 ? [t] : Array.Empty<RouteStop>()).Concat(Remaining).Take(Lookahead)]);
        Perf.Raise(Changed, "Route");
    }

    public void Dispose()
    {
        _journal.HistoryLoaded -= OnHistory;
        _journal.LiveEntries -= OnLive;
        _journal.TargetChanged -= TargetMayHaveChanged;
        _journal.ModeChanged -= TargetMayHaveChanged;
        _journal.ModeChanged -= OnModeChanged;
        _retry?.Stop();
    }
}

/// <summary>Which events put the next system on the clipboard (Navigation › Current route).</summary>
public sealed record CopySettings(bool AfterJump, bool OnGalaxyMap);

/// <summary>Choices shared by the Spansh plotters.</summary>
public sealed record PlotPreferences(bool AimNearDestination);
