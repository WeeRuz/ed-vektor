using Avalonia.Threading;
using EdVektor.Journal;

namespace EdVektor.App.Services;

/// <summary>
/// Cockpit › Bridge: the commander, where you are and your play sessions, from the journal. The history is read in the
/// background; new lines are followed live. Lives on the UI thread; <see cref="Changed"/> is raised there.
/// </summary>
public sealed class BridgeService
{
    private int _generation;

    public BridgeService(JournalService journal)
    {
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
    }

    /// <summary>What the journal has said so far. Replaced when the history is read again.</summary>
    public BridgeTracker Tracker { get; private set; } = new();

    /// <summary>The journal history has been read.</summary>
    public bool IsReady { get; private set; }

    /// <summary>Something changed (on the UI thread).</summary>
    public event Action? Changed;

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        IsReady = false;
        Perf.Raise(Changed, "Bridge");
        Task.Run(() =>
        {
            var tracker = new BridgeTracker();
            JournalReplay.History(entries, BridgeTracker.Events, tracker.Observe);
            tracker.ApplyEnds(entries.Select(e => (e.Timestamp, e.Event)));
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                Tracker = tracker;
                IsReady = true;
                Perf.Raise(Changed, "Bridge");
            });
        });
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (!IsReady) return;
        var changed = JournalReplay.Live(entries, BridgeTracker.Events, Tracker.Observe);
        foreach (var e in entries) Tracker.Seen(e.Timestamp, e.Event);
        if (changed) Perf.Raise(Changed, "Bridge");
    }
}
