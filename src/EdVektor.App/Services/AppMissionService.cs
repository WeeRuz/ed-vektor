using System.Text.Json;
using Avalonia.Threading;
using EdVektor.App.ViewModels;
using EdVektor.Journal;
using EdVektor.Services.Accolades;
using EdVektor.Services.AppMissions;

namespace EdVektor.App.Services;

/// <summary>
/// Vektor Missions (Accolades › Active Vektor Missions and Vektor Mission Board): the <see cref="MissionBoard"/> kept on the UI
/// thread, saved to app-missions.json after every change, moved on by a clock and fed the journal. When the journal is
/// read, what you took is counted afresh from it in the background, so play while the app was closed counts. A mission
/// done while playing is an accolade (gold toast, chime, voice); its points join the accolade score.
/// </summary>
public sealed class AppMissionService : ObservableObject, IAccoladeSource
{
    private const string StateFile = "app-missions.json";
    private static readonly JsonSerializerOptions Copier = new() { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    private readonly AccoladeService _accolades;
    private readonly AlertService _alerts;
    private readonly DispatcherTimer _clock;
    private readonly Debounce _liveSave;
    private int _generation;

    public AppMissionService(JournalService journal, AccoladeService accolades, AlertService alerts)
    {
        _accolades = accolades;
        _alerts = alerts;
        Board = new MissionBoard(SavedState.Load<MissionBoardState>(StateFile));
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _clock.Tick += (_, _) => Tick();
        _clock.Start();
        // Progress from a burst of journal lines (a honk writes dozens) is saved and shown once the burst is over.
        _liveSave = new Debounce(TimeSpan.FromSeconds(1), Saved);
        accolades.AddSource(this);
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
    }

    public MissionBoard Board { get; private set; }

    public bool IsReady { get; private set; }

    /// <summary>The board or a mission changed (on the UI thread).</summary>
    public event Action? Changed;

    /// <summary>The clock ticked: time-left texts can move on (on the UI thread).</summary>
    public event Action? Clock;

    public MissionContext Context => Board.Context(DateTimeOffset.UtcNow);

    // ---- IAccoladeSource ------------------------------------------------------------------------------------------

    public long Points => Board.State.Points;
    public int Count => Board.State.Completed;

    public IEnumerable<Accolade> Earned => Board.State.History.Where(m => m.State == MissionState.Completed).Select(ToAccolade);

    public static Accolade ToAccolade(AppMission m) => new(AccoladeKind.Mission, "mission:" + m.Id, m.Title,
        $"{MissionText.Name(m.Tempo)} · {m.Difficulty} · {MissionText.Name(m.Category)}", null, null, (int)m.Difficulty + 1, m.TotalPoints,
        m.EndedAt ?? m.AcceptedAt ?? m.OfferedAt);

    // ---- What you do on the pages ---------------------------------------------------------------------------------

    public void Accept(AppMission m)
    {
        if (!IsReady || Board.Accept(m.Id, DateTimeOffset.UtcNow) is null) return;
        Saved();
    }

    public void Decline(AppMission m)
    {
        if (!IsReady || !Board.Decline(m.Id, DateTimeOffset.UtcNow)) return;
        Saved();
    }

    public void Abandon(AppMission m)
    {
        if (!IsReady || !Board.Abandon(m.Id, DateTimeOffset.UtcNow)) return;
        Saved();
    }

    private void Saved()
    {
        SavedState.Save(StateFile, Board.State);
        Perf.Raise(Changed, "Vektor Missions");
    }

    private void Tick()
    {
        if (IsReady && Board.Tick(DateTimeOffset.UtcNow))
        {
            Saved();
            // A time-limited mission turned up: a toast (System › Alerts › Accolades › New time-limited Vektor Mission).
            foreach (var m in Board.TakeNewTimed()) _alerts.Fire(OfferedAlert(m, DateTimeOffset.UtcNow));
        }
        Perf.Raise(Clock, "Vektor Missions clock");
    }

    /// <summary>"New time-limited Vektor Mission · Probe precision": what it asks, how long, the points.</summary>
    public static EdVektor.Services.Alerts.Alert OfferedAlert(AppMission m, DateTimeOffset now) => new(
        EdVektor.Services.Alerts.AlertKind.AppMissionOffered, "New time-limited Vektor Mission · " + m.Title,
        $"{string.Join(" · ", m.Objectives.Select(o => o.Text))} · {MissionText.Span(m.Window ?? TimeSpan.Zero)} once taken, on the board for {MissionText.Span(MissionBoard.TimedLinger)}",
        $"New time-limited Vektor Mission. {m.Title}, {m.Points} points.", EdVektor.Services.Alerts.AlertTone.Gold, "+" + m.Points, now);

    // ---- The journal ----------------------------------------------------------------------------------------------

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        IsReady = false;
        // The background works on a copy, so the board on screen is never touched from two threads.
        var copy = JsonSerializer.Deserialize<MissionBoardState>(JsonSerializer.Serialize(Board.State, Copier), Copier) ?? new();
        Perf.Raise(Changed, "Vektor Missions");
        Task.Run(() =>
        {
            var board = new MissionBoard(copy);
            board.BeginReplay();
            JournalReplay.History(entries, MissionCounter.Events, (ev, ts, e) =>
            {
                board.Observe(ev, ts, e, out var moved);
                return moved;
            });
            board.EndReplay();
            board.Tick(DateTimeOffset.UtcNow);
            board.TakeNewTimed(); // turned up while the app was closed or starting: no toast
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                Board = board;
                IsReady = true;
                Saved();
            });
        });
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (!IsReady) return;
        var done = new List<AppMission>();
        var moved = false;
        JournalReplay.Live(entries, MissionCounter.Events, (ev, ts, e) =>
        {
            done.AddRange(Board.Observe(ev, ts, e, out var p));
            moved |= p;
            return p;
        });
        if (!moved && done.Count == 0) return;
        if (done.Count > 0) _liveSave.Now();
        else _liveSave.Later();
        foreach (var m in done) _accolades.Tell(ToAccolade(m));
    }
}
