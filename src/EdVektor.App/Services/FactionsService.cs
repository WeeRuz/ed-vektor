using Avalonia.Threading;
using EdVektor.Journal;
using EdVektor.Journal.Factions;

namespace EdVektor.App.Services;

/// <summary>
/// Commander › Factions: your BGS work, the factions of the systems you visit, your reputation and Powerplay, from the journal.
/// The history is read in the background; new lines are followed live.
/// Lives on the UI thread; <see cref="Changed"/> is raised there.
/// </summary>
public sealed class FactionsService
{
    private int _generation;

    public FactionsService(JournalService journal)
    {
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
    }

    /// <summary>What the journal has said so far. Replaced when the history is read again.</summary>
    public FactionsTracker Tracker { get; private set; } = new();

    /// <summary>The journal history has been read.</summary>
    public bool IsReady { get; private set; }

    /// <summary>Something changed (on the UI thread).</summary>
    public event Action? Changed;

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        IsReady = false;
        Perf.Raise(Changed, "Factions");
        Task.Run(() =>
        {
            var tracker = new FactionsTracker();
            JournalReplay.History(entries, FactionsTracker.Events, tracker.Observe);
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                Tracker = tracker;
                IsReady = true;
                Perf.Raise(Changed, "Factions");
            });
        });
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (!IsReady) return;
        if (JournalReplay.Live(entries, FactionsTracker.Events, Tracker.Observe)) Perf.Raise(Changed, "Factions");
    }
}
