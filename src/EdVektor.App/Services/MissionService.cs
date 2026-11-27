using Avalonia.Threading;
using EdVektor.Journal;
using EdVektor.Services.Alerts;

namespace EdVektor.App.Services;

/// <summary>
/// Commander › Missions: the missions you have, the massacre stacks and every mission that ended, from the journal.
/// The history is read in the background; new lines are followed live and give the mission alerts (System › Alerts):
/// an objective done, massacre kills done, and a mission about to expire. Lives on the UI thread; <see cref="Changed"/>
/// is raised there.
/// </summary>
public sealed class MissionService
{
    private readonly AlertService? _alerts;
    private readonly MissionAlerts _missionAlerts = new();
    private int _generation;

    public MissionService(JournalService journal, AlertService? alerts = null)
    {
        _alerts = alerts;
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
        if (alerts is not null)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            timer.Tick += (_, _) => CheckExpiry();
            timer.Start();
        }
    }

    /// <summary>What the journal has said so far. Replaced when the history is read again.</summary>
    public MissionTracker Tracker { get; private set; } = new();

    /// <summary>The journal history has been read.</summary>
    public bool IsReady { get; private set; }

    /// <summary>Something changed (on the UI thread).</summary>
    public event Action? Changed;

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        IsReady = false;
        Perf.Raise(Changed, "Mission");
        Task.Run(() =>
        {
            var tracker = new MissionTracker();
            JournalReplay.History(entries, MissionTracker.Events, tracker.Observe);
            tracker.TakeNotices(); // old news
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                Tracker = tracker;
                IsReady = true;
                Perf.Raise(Changed, "Mission");
                CheckExpiry();
            });
        });
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (!IsReady) return;
        if (!JournalReplay.Live(entries, MissionTracker.Events, Tracker.Observe)) return;
        if (_alerts is not null)
            foreach (var a in _missionAlerts.From(Tracker.TakeNotices(), _alerts.Settings.Wants, DateTimeOffset.Now)) _alerts.Fire(a);
        Perf.Raise(Changed, "Mission");
    }

    private void CheckExpiry()
    {
        if (!IsReady || _alerts is null) return;
        foreach (var a in _missionAlerts.Expiring(Tracker.Active.Values, _alerts.Settings.Wants, DateTimeOffset.Now)) _alerts.Fire(a);
    }
}
