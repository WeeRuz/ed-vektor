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
    private readonly JournalService _journal;

    public EngineeringService(JournalService journal)
    {
        _journal = journal;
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
        Perf.Raise(Changed, "Engineering");
        var folder = _journal.Folder;
        Task.Run(() =>
        {
            var data = EngineeringData.Instance;
            var tracker = new EngineeringTracker();
            JournalReplay.History(entries, EngineeringTracker.Events, tracker.Observe);
            ReadLockerFile(tracker, folder);
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                Data = data;
                Tracker = tracker;
                IsReady = true;
                Perf.Raise(Changed, "Engineering");
            });
        });
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (!IsReady) return;
        if (JournalReplay.Live(entries, EngineeringTracker.Events, Tracker.Observe)) Perf.Raise(Changed, "Engineering");
        if (entries.Any(e => e.Event == "ShipLocker")) ReadLockerSoon();
    }

    /// <summary>A ShipLocker event without the lists means ShipLocker.json was written: read it in the background.</summary>
    private void ReadLockerSoon()
    {
        var folder = _journal.Folder;
        var generation = _generation;
        Task.Run(async () =>
        {
            await Task.Delay(300);
            var doc = ReadLocker(folder);
            if (doc is null) return;
            Dispatcher.UIThread.Post(() =>
            {
                using (doc)
                    if (generation == _generation && Tracker.ApplyLocker(doc.RootElement, TimeOf(doc.RootElement))) Perf.Raise(Changed, "Engineering");
            });
        });
    }

    private static DateTimeOffset TimeOf(System.Text.Json.JsonElement root) =>
        root.TryGetProperty("timestamp", out var t) && t.ValueKind == System.Text.Json.JsonValueKind.String && t.TryGetDateTimeOffset(out var ts)
            ? ts : DateTimeOffset.MinValue;

    /// <summary>Applies ShipLocker.json from the journal folder; true when it held the full lists.</summary>
    private static bool ReadLockerFile(EngineeringTracker tracker, string folder)
    {
        using var doc = ReadLocker(folder);
        if (doc is null) return false;
        return tracker.ApplyLocker(doc.RootElement, TimeOf(doc.RootElement));
    }

    private static System.Text.Json.JsonDocument? ReadLocker(string folder)
    {
        if (string.IsNullOrEmpty(folder)) return null;
        try
        {
            var path = Path.Combine(folder, "ShipLocker.json");
            if (!File.Exists(path)) return null;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return System.Text.Json.JsonDocument.Parse(fs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
