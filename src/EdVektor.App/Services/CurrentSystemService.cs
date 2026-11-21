using System.Text.Json;
using Avalonia.Threading;
using EdVektor.Journal;

namespace EdVektor.App.Services;

/// <summary>
/// The system you are in, its bodies and signals, followed live from the journal for the whole app. After the history
/// is read it holds what the journal said since your last arrival. Lives on the UI thread; <see cref="Changed"/> is
/// raised there.
/// </summary>
public sealed class CurrentSystemService : IDisposable
{
    private readonly JournalService _journal;
    private SystemScanTracker _tracker = new();
    private int _generation;

    public CurrentSystemService(JournalService journal)
    {
        _journal = journal;
        journal.HistoryLoaded += OnHistory;
        journal.LiveEntries += OnLive;
        if (journal.Entries.Count > 0) OnHistory([.. journal.Entries]);
    }

    /// <summary>The system, its bodies or signals changed (or the history was read).</summary>
    public event Action? Changed;

    /// <summary>False until the journal history has been read.</summary>
    public bool IsReady { get; private set; }

    /// <summary>The system you are in; null before the journal has said.</summary>
    public SystemScan? Current => _tracker.Current;

    /// <summary>The commander in the journal.</summary>
    public string? Commander => _journal.Commander.Commander;

    private void OnHistory(IReadOnlyList<JournalEntry> entries)
    {
        var generation = ++_generation;
        IsReady = false;
        Task.Run(() =>
        {
            var tracker = Replay(entries);
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                _tracker = tracker;
                IsReady = true;
                Changed?.Invoke();
            });
        });
    }

    /// <summary>
    /// Builds the tracker from the history: only the lines since the last arrival in another system are read back,
    /// so years of journal stay quick.
    /// </summary>
    internal static SystemScanTracker Replay(IReadOnlyList<JournalEntry> entries)
    {
        var tracker = new SystemScanTracker();
        var start = Start(entries);
        for (var i = start; i < entries.Count; i++) Apply(tracker, entries[i]);
        return tracker;
    }

    /// <summary>Where reading starts: the last jump, or the Location before it when the game was loaded there.</summary>
    internal static int Start(IReadOnlyList<JournalEntry> entries)
    {
        for (var i = entries.Count - 1; i >= 0; i--)
            if (entries[i].Event is "FSDJump" or "CarrierJump") return i;
        for (var i = entries.Count - 1; i >= 0; i--)
            if (entries[i].Event == "Location") return i;
        return 0;
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (!IsReady) return;
        var changed = false;
        foreach (var e in entries) changed |= Apply(_tracker, e);
        if (changed) Changed?.Invoke();
    }

    private static bool Apply(SystemScanTracker tracker, JournalEntry entry)
    {
        if (!SystemScanTracker.Events.Contains(entry.Event) || JournalFiles.ReadLine(entry) is not { } line) return false;
        try
        {
            using var doc = JsonDocument.Parse(line);
            return tracker.Observe(entry.Event, entry.Timestamp, doc.RootElement);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        _journal.HistoryLoaded -= OnHistory;
        _journal.LiveEntries -= OnLive;
    }
}
