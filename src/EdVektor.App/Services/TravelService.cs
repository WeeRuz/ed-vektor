using Avalonia.Threading;
using EdVektor.Journal;

namespace EdVektor.App.Services;

/// <summary>
/// Your path through the galaxy (Scanners › Galaxy map), from the whole journal, followed live. Read in the background;
/// lives on the UI thread and raises <see cref="Changed"/> there.
/// </summary>
public sealed class TravelService : IDisposable
{
    private readonly JournalService _journal;
    private TravelLog _log = new();
    private int _generation;

    public TravelService(JournalService journal)
    {
        _journal = journal;
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
    }

    /// <summary>A place was added (or the history was read).</summary>
    public event Action? Changed;

    public bool IsReady { get; private set; }

    public IReadOnlyList<TravelPoint> Points => _log.Points;

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        IsReady = false;
        Task.Run(() =>
        {
            var log = new TravelLog();
            JournalReplay.History(entries, TravelLog.Events, log.Observe);
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                _log = log;
                IsReady = true;
                Perf.Raise(Changed, "Travel");
            });
        });
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (IsReady && JournalReplay.Live(entries, TravelLog.Events, _log.Observe)) Perf.Raise(Changed, "Travel");
    }

    public void Dispose()
    {
        _journal.HistoryLoaded -= OnHistory;
        _journal.LiveEntries -= OnLive;
    }
}
