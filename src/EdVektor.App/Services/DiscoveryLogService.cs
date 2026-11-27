using Avalonia.Threading;
using EdVektor.Journal;

namespace EdVektor.App.Services;

/// <summary>
/// Sales, deaths and footfalls from the whole journal (Commander › Discoveries). The history is read in the background;
/// new lines are followed live. Lives on the UI thread; <see cref="Changed"/> is raised there.
/// </summary>
public sealed class DiscoveryLogService : IDisposable
{
    private readonly JournalService _journal;
    private int _generation;

    public DiscoveryLogService(JournalService journal)
    {
        _journal = journal;
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
    }

    /// <summary>Something was sold, you died or set foot somewhere (or the history was read).</summary>
    public event Action? Changed;

    /// <summary>False until the journal history has been read.</summary>
    public bool IsReady { get; private set; }

    public DiscoveryLog Log { get; private set; } = new();

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        IsReady = false;
        Perf.Raise(Changed, "DiscoveryLog");
        Task.Run(() =>
        {
            var tracker = Replay(entries);
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                Log = tracker;
                IsReady = true;
                Perf.Raise(Changed, "DiscoveryLog");
            });
        });
    }

    internal static DiscoveryLog Replay(IReadOnlyList<JournalEntry> entries)
    {
        var tracker = new DiscoveryLog();
        JournalReplay.History(entries, DiscoveryLog.Events, tracker.Observe);
        return tracker;
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (IsReady && JournalReplay.Live(entries, DiscoveryLog.Events, Log.Observe)) Perf.Raise(Changed, "DiscoveryLog");
    }

    public void Dispose()
    {
        _journal.HistoryLoaded -= OnHistory;
        _journal.LiveEntries -= OnLive;
    }
}
