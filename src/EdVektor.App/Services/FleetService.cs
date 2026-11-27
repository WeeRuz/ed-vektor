using Avalonia.Threading;
using EdVektor.Journal;
using EdVektor.Journal.Engineering;
using EdVektor.Journal.Fleet;

namespace EdVektor.App.Services;

/// <summary>
/// Commander › Hangar: your ships, how each is fitted, where they and your stored modules are, from the journal.
/// The history, the module names and the blueprint names are read in the background; new lines are followed live. Lives on the UI
/// thread; <see cref="Changed"/> is raised there.
/// </summary>
public sealed class FleetService
{
    private int _generation;

    public FleetService(JournalService journal)
    {
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
        else _ = Task.Run(() => (EngineeringData.Instance, Outfitting.NameOf("int_engine_size2_class1"), ShipCatalog.NameOf("sidewinder")));
    }

    /// <summary>What the journal has said so far. Replaced when the history is read again.</summary>
    public FleetTracker Tracker { get; private set; } = new();

    /// <summary>Blueprint and experimental names for engineered modules (read in the background; ready when <see cref="IsReady"/>).</summary>
    public EngineeringData? Data { get; private set; }

    /// <summary>The journal history and the data have been read.</summary>
    public bool IsReady { get; private set; }

    /// <summary>Something changed (on the UI thread).</summary>
    public event Action? Changed;

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        IsReady = false;
        Perf.Raise(Changed, "Fleet");
        Task.Run(() =>
        {
            var data = EngineeringData.Instance;
            // Warm the module and ship tables so the page's first look does not read them on the UI thread.
            _ = Outfitting.NameOf("int_engine_size2_class1");
            _ = ShipCatalog.NameOf("sidewinder");
            var tracker = new FleetTracker();
            JournalReplay.History(entries, FleetTracker.Events, tracker.Observe);
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                Data = data;
                Tracker = tracker;
                IsReady = true;
                Perf.Raise(Changed, "Fleet");
            });
        });
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (!IsReady) return;
        if (JournalReplay.Live(entries, FleetTracker.Events, Tracker.Observe)) Perf.Raise(Changed, "Fleet");
    }
}
