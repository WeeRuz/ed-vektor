using Avalonia.Threading;
using EdVektor.Journal;
using EdVektor.Journal.Carriers;
using EdVektor.Services.Alerts;

namespace EdVektor.App.Services;

/// <summary>
/// Economy › Fleet carrier: your carrier and your squadron's, from the journal. The history is read in the background;
/// new lines are followed live. A clock ticks every second while a countdown or cooldown runs, and gives the carrier
/// alerts (System › Alerts). Lives on the UI thread; <see cref="Changed"/> and <see cref="Ticked"/> are raised there.
/// </summary>
public sealed class FleetCarrierService
{
    private readonly AlertService? _alerts;
    private readonly CarrierAlerts _carrierAlerts = new();
    private readonly DispatcherTimer _clock;
    private int _generation;

    public FleetCarrierService(JournalService journal, AlertService? alerts = null)
    {
        _alerts = alerts;
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += (_, _) => Tick();
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
    }

    /// <summary>What the journal has said so far. Replaced when the history is read again.</summary>
    public CarrierTracker Tracker { get; private set; } = new();

    /// <summary>The journal history has been read.</summary>
    public bool IsReady { get; private set; }

    /// <summary>Something changed (on the UI thread).</summary>
    public event Action? Changed;

    /// <summary>A second passed while a timer runs (on the UI thread): countdowns move, nothing else changed.</summary>
    public event Action? Ticked;

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        IsReady = false;
        Perf.Raise(Changed, "FleetCarrier");
        Task.Run(() =>
        {
            var tracker = new CarrierTracker();
            JournalReplay.History(entries, CarrierTracker.Events, tracker.Observe);
            tracker.Tick(DateTimeOffset.UtcNow);
            tracker.TakeNotices(); // old news
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                Tracker = tracker;
                IsReady = true;
                if (_alerts is not null) _carrierAlerts.Check(Carriers(), _alerts.Settings.Wants, DateTimeOffset.UtcNow, quiet: true);
                Perf.Raise(Changed, "FleetCarrier");
                Run();
            });
        });
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (!IsReady) return;
        if (!JournalReplay.Live(entries, CarrierTracker.Events, Tracker.Observe)) return;
        Tracker.TakeNotices();
        Alert();
        Perf.Raise(Changed, "FleetCarrier");
        Run();
    }

    private void Tick()
    {
        var now = DateTimeOffset.UtcNow;
        var before = Tracker.Personal?.Jumps.Count + Tracker.Squadron?.Jumps.Count;
        Tracker.Tick(now);
        Alert();
        if (Tracker.Personal?.Jumps.Count + Tracker.Squadron?.Jumps.Count != before) Perf.Raise(Changed, "FleetCarrier");
        else Perf.Raise(Ticked, "FleetCarrier Ticked");
        Run();
    }

    private IEnumerable<FleetCarrier> Carriers() => new[] { Tracker.Personal, Tracker.Squadron }.Where(c => c is not null).Select(c => c!);

    private void Alert()
    {
        if (_alerts is null) return;
        foreach (var a in _carrierAlerts.Check(Carriers(), _alerts.Settings.Wants, DateTimeOffset.UtcNow)) _alerts.Fire(a);
    }

    /// <summary>The clock runs only while a carrier counts down or cools down (and a bit after, for the ready alert).</summary>
    private void Run()
    {
        var now = DateTimeOffset.UtcNow;
        var running = Carriers().Any(c => c.Timer(now - TimeSpan.FromSeconds(5)) is not null);
        if (running && !_clock.IsEnabled) _clock.Start();
        else if (!running && _clock.IsEnabled) _clock.Stop();
    }
}
