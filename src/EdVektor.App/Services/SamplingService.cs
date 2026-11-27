using EdVektor.Journal;

namespace EdVektor.App.Services;

/// <summary>
/// The plant you are sampling (Exobiology › Sampling): followed live from ScanOrganic, each sample placed where
/// Status.json says you are. The journal has no positions, so the samples' places are saved and picked up again
/// after a restart. Lives on the UI thread.
/// </summary>
public sealed class SamplingService : IDisposable
{
    public const string StateFile = "exobiology-sampling.json";

    private readonly JournalService _journal;
    private SampleTracker _tracker = new();

    public SamplingService(JournalService journal)
    {
        _journal = journal;
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        journal.SurfaceChanged += OnSurface;
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
    }

    /// <summary>A sample was taken, the plant finished or dropped.</summary>
    public event Action? Changed;

    /// <summary>You moved or turned.</summary>
    public event Action? Moved;

    public SampleInProgress? Current => _tracker.Current;
    public SurfacePosition? Here => _journal.Surface;

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        // Only the last plant matters: read from the last time you left a planet (or died).
        var start = entries.Count;
        while (start > 0 && entries[start - 1].Event is not ("SupercruiseEntry" or "FSDJump" or "CarrierJump" or "Died" or "Resurrect"))
            start--;
        var tracker = new SampleTracker();
        JournalReplay.History([.. entries.Skip(start)], SampleTracker.Events, (n, t, e) => tracker.Observe(n, t, e));
        tracker.Restore(SavedState.Load<SampleInProgress>(StateFile));
        _tracker = tracker;
        Perf.Raise(Changed, "Sampling");
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (!JournalReplay.Live(entries, SampleTracker.Events, (n, t, e) => _tracker.Observe(n, t, e, _journal.Surface))) return;
        SavedState.Save(StateFile, _tracker.Current);
        Perf.Raise(Changed, "Sampling");
    }

    private void OnSurface() => Perf.Raise(Moved, "Sampling Moved");

    public void Dispose()
    {
        _journal.HistoryLoaded -= OnHistory;
        _journal.LiveEntries -= OnLive;
        _journal.SurfaceChanged -= OnSurface;
    }
}
