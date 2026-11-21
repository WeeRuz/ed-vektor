using System.Text.Json;
using EdVektor.Journal;

namespace EdVektor.App.Services;

/// <summary>Plays journal lines back into a tracker: the whole history, one file at a time, or live lines.</summary>
public static class JournalReplay
{
    public delegate bool Observer(string eventName, DateTimeOffset timestamp, JsonElement e);

    /// <summary>Reads back every entry whose event is in <paramref name="events"/>, file by file (a journal can hold years of play).</summary>
    public static void History(IReadOnlyList<JournalEntry> entries, IReadOnlySet<string> events, Observer observe)
    {
        string? file = null;
        byte[]? bytes = null;
        foreach (var entry in entries)
        {
            if (!events.Contains(entry.Event)) continue;
            if (entry.File != file)
            {
                file = entry.File;
                bytes = ReadAll(file);
            }
            if (bytes is null || entry.Offset + entry.Length > bytes.Length) continue;
            Apply(observe, entry, bytes.AsMemory((int)entry.Offset, entry.Length));
        }
    }

    /// <summary>Reads new lines as they come; true when any of them changed something.</summary>
    public static bool Live(IReadOnlyList<JournalEntry> entries, IReadOnlySet<string> events, Observer observe)
    {
        var changed = false;
        foreach (var e in entries)
        {
            if (!events.Contains(e.Event) || JournalFiles.ReadLine(e) is not { } line) continue;
            changed |= Apply(observe, e, System.Text.Encoding.UTF8.GetBytes(line));
        }
        return changed;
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

    private static bool Apply(Observer observe, JournalEntry entry, ReadOnlyMemory<byte> line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            return observe(entry.Event, entry.Timestamp, doc.RootElement);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
