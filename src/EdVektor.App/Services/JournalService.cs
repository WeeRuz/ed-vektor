using Avalonia.Threading;
using EdVektor.App.ViewModels;
using EdVektor.Journal;

namespace EdVektor.App.Services;

public enum JournalState
{
    /// <summary>The folder does not exist or holds no journal files.</summary>
    NotFound,
    /// <summary>Reading the history.</summary>
    Loading,
    /// <summary>History read; the game is not running (or has not written anything yet).</summary>
    Offline,
    /// <summary>The game is writing to the journal right now.</summary>
    Live,
}

/// <summary>
/// Reads the journal in the background and follows it live. History arrives in one batch
/// (<see cref="HistoryLoaded"/>), later lines as <see cref="LiveEntries"/>. Events are raised on the UI thread.
/// </summary>
public sealed class JournalService : ObservableObject, IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    /// <summary>Without a new event for this long, the game counts as no longer running.</summary>
    private static readonly TimeSpan LiveTimeout = TimeSpan.FromMinutes(10);

    private CancellationTokenSource? _run;
    private JournalState _state = JournalState.Loading;
    private string _folder = "";
    private int _fileCount;
    private DateTimeOffset _lastLive;
    private string? _lastEvent;
    private CommanderStatus _commander = CommanderStatus.Empty;

    private readonly List<JournalEntry> _entries = [];

    /// <summary>Every entry read so far, oldest first. Changed only on the UI thread.</summary>
    public IReadOnlyList<JournalEntry> Entries => _entries;

    public event Action<IReadOnlyList<JournalEntry>>? HistoryLoaded;
    public event Action<IReadOnlyList<JournalEntry>>? LiveEntries;

    /// <summary>Credits, location and unsold data, as the journal tells it. Updated live.</summary>
    public CommanderStatus Commander { get => _commander; private set => Set(ref _commander, value); }

    public string Folder { get => _folder; private set => Set(ref _folder, value); }
    public int FileCount { get => _fileCount; private set => Set(ref _fileCount, value); }

    public JournalState State
    {
        get => _state;
        private set
        {
            if (!Set(ref _state, value)) return;
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(IsLive));
        }
    }

    public bool IsLive => State == JournalState.Live;

    public string StatusText => State switch
    {
        JournalState.NotFound => "No journal",
        JournalState.Loading => "Loading",
        JournalState.Live => "Live",
        _ => "Offline",
    };

    /// <summary>Starts (or restarts) reading <paramref name="folder"/>.</summary>
    public void Start(string folder)
    {
        _run?.Cancel();
        _run = new CancellationTokenSource();
        Folder = folder;
        FileCount = 0;
        _lastEvent = null;
        _entries.Clear();
        Commander = CommanderStatus.Empty;
        Ship = null;
        State = JournalState.Loading;
        var token = _run.Token;
        Task.Run(() => RunAsync(folder, token), token);
    }

    private async Task RunAsync(string folder, CancellationToken token)
    {
        var tracker = new CommanderTracker();
        var reader = new JournalReader(folder) { Observer = tracker };
        try
        {
            var history = reader.ReadNew(token);
            ApplyStatusFile(folder, tracker);
            var status = tracker.Snapshot;
            var target = StatusFile.ReadTarget(folder);
            var where = StatusFile.ReadSurface(folder);
            var flags = GameModes.Read(folder);
            var ship = StatusFile.ReadShip(folder);
            Post(token, () =>
            {
                SetShip(ship);
                SetSurface(where);
                FileCount = reader.FileCount;
                // If the game was writing a moment ago, it is probably still running.
                _lastEvent = history.Count > 0 ? history[^1].Event : null;
                _lastLive = history.Count > 0 ? history[^1].Timestamp : default;
                _entries.AddRange(history);
                Commander = status;
                SetTarget(target);
                UpdateState(reader.FileCount);
                SetMode(flags);
                SetFlags(flags);
                Perf.Raise(HistoryLoaded, history, "Journal history");
            });

            using var timer = new PeriodicTimer(PollInterval);
            while (await timer.WaitForNextTickAsync(token))
            {
                var fresh = reader.ReadNew(token);
                var files = reader.FileCount;
                ApplyStatusFile(folder, tracker);
                var now = tracker.Snapshot;
                var aim = StatusFile.ReadTarget(folder);
                var surface = StatusFile.ReadSurface(folder);
                var modeFlags = GameModes.Read(folder);
                var shipNow = StatusFile.ReadShip(folder);
                Post(token, () =>
                {
                    SetShip(shipNow);
                    FileCount = files;
                    Commander = now;
                    SetTarget(aim);
                    SetSurface(surface); // before the new lines: a sample's position is where you are now
                    if (fresh.Count > 0)
                    {
                        _lastLive = DateTimeOffset.UtcNow;
                        _lastEvent = fresh[^1].Event;
                        _entries.AddRange(fresh);
                        Perf.Raise(LiveEntries, fresh, "Journal " + string.Join(",", fresh.Select(e => e.Event).Distinct().Take(4)));
                    }
                    UpdateState(files);
                    SetMode(modeFlags);
                    SetFlags(modeFlags);
                });
            }
        }
        catch (OperationCanceledException)
        {
            // Restarted with another folder, or the app is closing.
        }
        catch (Exception ex)
        {
            // Never take the app down because of the journal; report it and stop following.
            Console.Error.WriteLine($"Journal reading stopped: {ex}");
            Post(token, () => State = JournalState.NotFound);
        }
    }

    /// <summary>What you have targeted in the game, and the body you are near (Status.json, while the game runs).</summary>
    public GameTarget Target { get; private set; } = GameTarget.None;

    /// <summary>The target or the body you are near changed. On the UI thread.</summary>
    public event Action? TargetChanged;

    private void SetTarget(GameTarget? target)
    {
        // Unreadable now (the game was rewriting it): keep what it said last.
        if (target is null || target == Target) return;
        Target = target;
        Perf.Raise(TargetChanged, "Journal TargetChanged");
    }

    /// <summary>
    /// Where you are in the game (docked, supercruise, the galaxy map, the FSS…), from Status.json and the journal;
    /// null while that is not known: the game is closed (Shutdown last) or has no Status.json.
    /// </summary>
    public GameMode? Mode { get; private set; }

    /// <summary><see cref="Mode"/> changed. On the UI thread.</summary>
    public event Action? ModeChanged;

    private void SetMode(StatusFlags? flags)
    {
        // Unreadable now (the game was rewriting it): keep what it said last.
        if (flags is null && _lastEvent != "Shutdown" && File.Exists(Path.Combine(Folder, "Status.json"))) return;
        GameMode? mode = flags is null || _lastEvent == "Shutdown" ? null : GameModes.From(flags, Commander.InMainMenu);
        if (mode == Mode) return;
        Mode = mode;
        Perf.Raise(ModeChanged, "Journal ModeChanged");
    }

    /// <summary>Status.json's flags as last read (once a second); null when it could not be read.</summary>
    public StatusFlags? Flags { get; private set; }

    /// <summary><see cref="Flags"/> changed (e.g. the frame shift drive started charging). On the UI thread.</summary>
    public event Action? FlagsChanged;

    private void SetFlags(StatusFlags? flags)
    {
        if (flags == Flags) return;
        Flags = flags;
        Perf.Raise(FlagsChanged, "Journal FlagsChanged");
    }

    /// <summary>Fuel, cargo and legal state from Status.json while the game runs; null when it has not said.</summary>
    public ShipStatus? Ship { get; private set; }

    /// <summary><see cref="Ship"/> changed. On the UI thread.</summary>
    public event Action? ShipChanged;

    private void SetShip(ShipStatus? ship)
    {
        // Unreadable now (the game was rewriting it): keep what it said last.
        if (ship is null || ship == Ship) return;
        Ship = ship;
        Perf.Raise(ShipChanged, "Journal ShipChanged");
    }

    /// <summary>Where you are on a planet's surface (Status.json, while the game runs); null away from surfaces.</summary>
    public SurfacePosition? Surface { get; private set; }

    /// <summary>You moved, turned, or left or reached a surface.</summary>
    public event Action? SurfaceChanged;

    private void SetSurface(SurfacePosition? surface)
    {
        if (surface == Surface) return;
        Surface = surface;
        Perf.Raise(SurfaceChanged, "Journal SurfaceChanged");
    }

    /// <summary>Status.json holds the live credit balance while the game runs.</summary>
    private static void ApplyStatusFile(string folder, CommanderTracker tracker)
    {
        if (StatusFile.ReadBalance(folder) is { } balance) tracker.ApplyBalance(balance);
    }

    private void UpdateState(int files) =>
        State = files == 0 ? JournalState.NotFound
            : _lastEvent is not null and not "Shutdown" && DateTimeOffset.UtcNow - _lastLive < LiveTimeout
                ? JournalState.Live
                : JournalState.Offline;

    /// <summary>Runs <paramref name="action"/> on the UI thread unless this run has been replaced.</summary>
    private static void Post(CancellationToken token, Action action) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (!token.IsCancellationRequested) action();
        });

    public void Dispose() => _run?.Cancel();
}
