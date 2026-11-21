using System.Text.Json;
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
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation) return;
                _tracker = tracker;
                IsReady = true;
                Changed?.Invoke();
            });
        });
    }

    /// <summary>Reads back the whole history, one file at a time (a journal can hold years of play).</summary>
    internal static SystemScanTracker Replay(IReadOnlyList<JournalEntry> entries)
    {
        var tracker = new SystemScanTracker { Known = [] };
        string? file = null;
        byte[]? bytes = null;
        foreach (var entry in entries)
        {
            if (!SystemScanTracker.HistoryEvents.Contains(entry.Event)) continue;
            if (entry.File != file)
            {
                file = entry.File;
                bytes = ReadAll(file);
            }
            if (bytes is null || entry.Offset + entry.Length > bytes.Length) continue;
            Apply(tracker, entry, bytes.AsMemory((int)entry.Offset, entry.Length));
        }
        return tracker;
    }

    private static byte[]? ReadAll(string file)
    {
        try
        {
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var ms = new MemoryStream();
            fs.CopyTo(ms);
            return ms.ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void OnLive(IReadOnlyList<JournalEntry> entries)
    {
        if (!IsReady) return;
        var changed = false;
        foreach (var e in entries)
        {
            if (!SystemScanTracker.HistoryEvents.Contains(e.Event) || JournalFiles.ReadLine(e) is not { } line) continue;
            changed |= Apply(_tracker, e, System.Text.Encoding.UTF8.GetBytes(line));
        }
        if (changed) Changed?.Invoke();
    }

    private static bool Apply(SystemScanTracker tracker, JournalEntry entry, ReadOnlyMemory<byte> line)
    {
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
