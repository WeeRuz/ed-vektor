using Avalonia.Threading;
using EdVektor.Journal;

namespace EdVektor.App.Services;

/// <summary>
/// Every system you have scanned, from the whole journal, with what became of its data (unsold, sold or lost). The
/// history is read in the background; new lines are followed live. Lives on the UI thread; <see cref="Changed"/> is
/// raised there.
/// </summary>
public sealed class ExplorationHistoryService : IDisposable
{
    private readonly JournalService _journal;
    private SystemScanTracker _tracker = new() { Known = [] };
    private int _generation;

    public ExplorationHistoryService(JournalService journal)
    {
        _journal = journal;
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
    }

    /// <summary>A system was scanned, sold or lost (or the history was read).</summary>
    public event Action? Changed;

    /// <summary>False until the journal history has been read.</summary>
    public bool IsReady { get; private set; }

    /// <summary>Every system seen; only those with scans count as history.</summary>
    public IEnumerable<SystemScan> Systems => _tracker.Known!.Values;

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        IsReady = false;
        Task.Run(() =>
        {
            var tracker = Replay(entries);
            BioWarmUp.Warm(tracker.Known!.Values);
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                _tracker = tracker;
                IsReady = true;
                Perf.Raise(Changed, "ExplorationHistory");
            });
        });
    }

    /// <summary>Reads back the whole history, one file at a time (a journal can hold years of play).</summary>
    internal static SystemScanTracker Replay(IReadOnlyList<JournalEntry> entries)
    {
        var tracker = new SystemScanTracker { Known = [] };
        JournalReplay.History(entries, SystemScanTracker.HistoryEvents, tracker.Observe);
        return tracker;
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (IsReady && JournalReplay.Live(entries, SystemScanTracker.HistoryEvents, _tracker.Observe)) Perf.Raise(Changed, "ExplorationHistory");
    }

    public void Dispose()
    {
        _journal.HistoryLoaded -= OnHistory;
        _journal.LiveEntries -= OnLive;
    }
}
