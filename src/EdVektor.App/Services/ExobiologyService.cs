using Avalonia.Threading;
using EdVektor.Journal;

namespace EdVektor.App.Services;

/// <summary>
/// Exobiology and the codex from the whole journal (Scanners › Exobiology). The history is read in the background;
/// new lines are followed live. Lives on the UI thread; <see cref="Changed"/> is raised there.
/// </summary>
public sealed class ExobiologyService : IDisposable
{
    private readonly JournalService _journal;
    private int _generation;

    public ExobiologyService(JournalService journal)
    {
        _journal = journal;
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
    }

    /// <summary>Something was analysed, sold, lost or logged in the codex (or the history was read).</summary>
    public event Action? Changed;

    /// <summary>False until the journal history has been read.</summary>
    public bool IsReady { get; private set; }

    public ExobiologyTracker Tracker { get; private set; } = new();

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        IsReady = false;
        Perf.Raise(Changed, "Exobiology");
        Task.Run(() =>
        {
            var tracker = Replay(entries);
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                Tracker = tracker;
                IsReady = true;
                Perf.Raise(Changed, "Exobiology");
            });
        });
    }

    internal static ExobiologyTracker Replay(IReadOnlyList<JournalEntry> entries)
    {
        var tracker = new ExobiologyTracker();
        JournalReplay.History(entries, ExobiologyTracker.Events, tracker.Observe);
        return tracker;
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (IsReady && JournalReplay.Live(entries, ExobiologyTracker.Events, Tracker.Observe)) Perf.Raise(Changed, "Exobiology");
    }

    public void Dispose()
    {
        _journal.HistoryLoaded -= OnHistory;
        _journal.LiveEntries -= OnLive;
    }
}
