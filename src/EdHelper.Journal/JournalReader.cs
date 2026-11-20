using System.Text.Json;

namespace EdHelper.Journal;

/// <summary>
/// Reads the journal folder incrementally. The first <see cref="ReadNew"/> returns the whole history;
/// later calls return only what the game has written since, including new files. A line the game
/// is still writing (no line break yet) is left for the next call.
/// </summary>
/// <remarks>Not thread-safe; call from one thread at a time.</remarks>
public sealed class JournalReader(string folder)
{
    private readonly Dictionary<string, long> _offsets = new(StringComparer.OrdinalIgnoreCase);

    public string Folder { get; } = folder;

    /// <summary>Number of journal files seen so far.</summary>
    public int FileCount => _offsets.Count;

    public List<JournalEntry> ReadNew(CancellationToken cancel = default)
    {
        var result = new List<JournalEntry>();
        foreach (var file in JournalFiles.List(Folder))
        {
            cancel.ThrowIfCancellationRequested();
            _offsets.TryGetValue(file, out var offset);
            long length;
            try { length = new FileInfo(file).Length; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }

            if (length < offset) offset = 0; // file was replaced; read it again
            if (length == offset && _offsets.ContainsKey(file)) continue;

            _offsets[file] = ReadFrom(file, offset, result);
        }
        return result;
    }

    /// <summary>Reads complete lines from <paramref name="offset"/>; returns the offset after the last one.</summary>
    internal static long ReadFrom(string file, long offset, List<JournalEntry> into)
    {
        byte[] bytes;
        try
        {
            using var fs = JournalFiles.OpenShared(file);
            fs.Seek(offset, SeekOrigin.Begin);
            using var ms = new MemoryStream();
            fs.CopyTo(ms);
            bytes = ms.ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return offset;
        }

        var span = bytes.AsSpan();
        var pos = 0;
        // A UTF-8 byte order mark at the start of the file is not part of the first line.
        if (offset == 0 && span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) pos = 3;

        while (pos < span.Length)
        {
            var nl = span[pos..].IndexOf((byte)'\n');
            if (nl < 0) break; // incomplete line: the game is still writing it
            var line = span.Slice(pos, nl);
            if (line.Length > 0 && line[^1] == '\r') line = line[..^1];
            if (Parse(line, file, offset + pos) is { } entry) into.Add(entry);
            pos += nl + 1;
        }
        return offset + pos;
    }

    /// <summary>One journal line to an entry; null for blank or unreadable lines (never throws on bad data).</summary>
    internal static JournalEntry? Parse(ReadOnlySpan<byte> line, string file, long offset)
    {
        if (line.Trim((byte)' ').IsEmpty) return null;
        try
        {
            if (!ScanHeader(line, out var name, out var ts)) return null;

            // Full parse only for events the activity list describes; the rest only need the header.
            string? activity = null;
            if (ActivityText.Handles(name))
            {
                using var doc = JsonDocument.Parse(line.ToArray());
                activity = ActivityText.Describe(name, doc.RootElement);
            }
            return new JournalEntry(ts, name, file, offset, line.Length, activity);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Reads the top-level "event" and "timestamp" without building a document.</summary>
    private static bool ScanHeader(ReadOnlySpan<byte> line, out string name, out DateTimeOffset timestamp)
    {
        name = "";
        timestamp = DateTimeOffset.MinValue;
        var reader = new Utf8JsonReader(line);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return false;
        bool haveName = false, haveTime = false;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            if (reader.CurrentDepth != 1) { reader.Skip(); continue; }
            var isEvent = reader.ValueTextEquals("event"u8);
            var isTime = reader.ValueTextEquals("timestamp"u8);
            reader.Read();
            if (isEvent && reader.TokenType == JsonTokenType.String)
            {
                name = reader.GetString()!;
                haveName = true;
            }
            else if (isTime && reader.TokenType == JsonTokenType.String)
            {
                haveTime = reader.TryGetDateTimeOffset(out timestamp);
            }
            else
            {
                reader.Skip();
            }
            if (haveName && haveTime) break;
        }
        return haveName && name.Length > 0;
    }
}
