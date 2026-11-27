using Avalonia.Threading;
using EdVektor.Journal;

namespace EdVektor.App.Services;

/// <summary>
/// Economy › Colonisation: construction depots, your deliveries and your claims, from the whole journal. The history is
/// read in the background; new lines are followed live. Lives on the UI thread; <see cref="Changed"/> is raised there.
/// </summary>
public sealed class ColonisationService
{
    private int _generation;

    public ColonisationService(JournalService journal)
    {
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
    }

    /// <summary>What the journal has said so far. Replaced when the history is read again.</summary>
    public ColonisationTracker Tracker { get; private set; } = new();

    /// <summary>The journal history has been read.</summary>
    public bool IsReady { get; private set; }

    /// <summary>Something changed (on the UI thread).</summary>
    public event Action? Changed;

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        IsReady = false;
        Perf.Raise(Changed, "Colonisation");
        Task.Run(() =>
        {
            var tracker = new ColonisationTracker();
            JournalReplay.History(entries, ColonisationTracker.Events, tracker.Observe);
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                Tracker = tracker;
                IsReady = true;
                Perf.Raise(Changed, "Colonisation");
            });
        });
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (!IsReady) return;
        if (JournalReplay.Live(entries, ColonisationTracker.Events, Tracker.Observe)) Perf.Raise(Changed, "Colonisation");
    }
}
