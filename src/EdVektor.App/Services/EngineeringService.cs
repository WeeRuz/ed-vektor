using Avalonia.Threading;
using EdVektor.Journal;
using EdVektor.Journal.Engineering;

namespace EdVektor.App.Services;

/// <summary>
/// Commander › Engineering: the materials you hold, your engineers and how your ship is engineered, from the journal.
/// The history and the engineering data are read in the background; new lines are followed live. Lives on the UI
/// thread; <see cref="Changed"/> is raised there.
/// </summary>
public sealed class EngineeringService
{
    private int _generation;

    public EngineeringService(JournalService journal)
    {
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
        else _ = Task.Run(() => EngineeringData.Instance);
    }

    /// <summary>What the journal has said so far. Replaced when the history is read again.</summary>
    public EngineeringTracker Tracker { get; private set; } = new();

    /// <summary>The blueprints, experimentals and engineers (read in the background; ready when <see cref="IsReady"/>).</summary>
    public EngineeringData? Data { get; private set; }

    /// <summary>The journal history and the data have been read.</summary>
    public bool IsReady { get; private set; }

    /// <summary>Something changed (on the UI thread).</summary>
    public event Action? Changed;

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        IsReady = false;
        Changed?.Invoke();
        Task.Run(() =>
        {
            var data = EngineeringData.Instance;
            var tracker = new EngineeringTracker();
            JournalReplay.History(entries, EngineeringTracker.Events, tracker.Observe);
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                Data = data;
                Tracker = tracker;
                IsReady = true;
                Changed?.Invoke();
            });
        });
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (!IsReady) return;
        if (JournalReplay.Live(entries, EngineeringTracker.Events, Tracker.Observe)) Changed?.Invoke();
    }
}
