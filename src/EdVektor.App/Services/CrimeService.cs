using Avalonia.Threading;
using EdVektor.Journal;
using EdVektor.Journal.Crime;

namespace EdVektor.App.Services;

/// <summary>
/// Commander › Crime: your crimes, fines and bounties per system, what you paid and your crime statistics, from the journal.
/// The history is read in the background; new lines are followed live.
/// Lives on the UI thread; <see cref="Changed"/> is raised there.
/// </summary>
public sealed class CrimeService
{
    private int _generation;

    public CrimeService(JournalService journal)
    {
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
    }

    /// <summary>What the journal has said so far. Replaced when the history is read again.</summary>
    public CrimeTracker Tracker { get; private set; } = new();

    /// <summary>The journal history has been read.</summary>
    public bool IsReady { get; private set; }

    /// <summary>Something changed (on the UI thread).</summary>
    public event Action? Changed;

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        IsReady = false;
        Perf.Raise(Changed, "Crime");
        Task.Run(() =>
        {
            var tracker = new CrimeTracker();
            JournalReplay.History(entries, CrimeTracker.Events, tracker.Observe);
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                Tracker = tracker;
                IsReady = true;
                Perf.Raise(Changed, "Crime");
            });
        });
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (!IsReady) return;
        if (JournalReplay.Live(entries, CrimeTracker.Events, Tracker.Observe)) Perf.Raise(Changed, "Crime");
    }
}
