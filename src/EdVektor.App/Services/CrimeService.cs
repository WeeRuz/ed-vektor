using Avalonia.Threading;
using EdVektor.Journal;
using EdVektor.Journal.Crime;
using EdVektor.Services.Alerts;

namespace EdVektor.App.Services;

/// <summary>
/// Commander › Crime: your crimes, fines and bounties per system, what you paid and your crime statistics, from the journal.
/// The history is read in the background; new lines are followed live.
/// Lives on the UI thread; <see cref="Changed"/> is raised there.
/// </summary>
public sealed class CrimeService
{
    private readonly JournalService _journal;
    private readonly AlertService? _alerts;
    private int _generation;

    public CrimeService(JournalService journal, AlertService? alerts = null)
    {
        _journal = journal;
        _alerts = alerts;
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        journal.ShipChanged += CheckLegalState;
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
                tracker.ConfirmLegalState(_journal.Ship?.LegalState, DateTimeOffset.UtcNow);
                Perf.Raise(Changed, "Crime");
            });
        });
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (!IsReady) return;
        if (JournalReplay.Live(entries, CrimeTracker.Events, Tracker.Observe)) Perf.Raise(Changed, "Crime");
        // Arriving where you are wanted (System › Alerts › Crime).
        if (_alerts is not null && entries.Any(e => e.Event is "FSDJump" or "CarrierJump" or "Location")
            && CrimeAlerts.Arrived(Tracker, _alerts.Settings.Wants, DateTimeOffset.Now) is { } wanted)
            _alerts.Fire(wanted);
        // Arriving in a system and leaving a station are good moments to check the game's own word on your record.
        // Status.json is rewritten a moment after the journal line, so the check waits a few seconds for it.
        if (entries.Any(e => e.Event is "Undocked" or "FSDJump" or "CarrierJump" or "Location"))
            DispatcherTimer.RunOnce(CheckLegalState, TimeSpan.FromSeconds(5));
    }

    /// <summary>The game's legal state (Status.json) changed: "Clean" here clears bounties the journal never said were paid.</summary>
    private void CheckLegalState()
    {
        if (IsReady && Tracker.ConfirmLegalState(_journal.Ship?.LegalState, DateTimeOffset.UtcNow)) Perf.Raise(Changed, "Crime");
    }
}
