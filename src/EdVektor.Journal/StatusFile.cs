using System.Text.Json;

namespace EdVektor.Journal;

/// <summary>Status.json: the small file the game rewrites several times a second while it runs.</summary>
public static class StatusFile
{
    /// <summary>"Balance" from Status.json in <paramref name="folder"/>; null if it is missing or unreadable.</summary>
    public static long? ReadBalance(string folder)
    {
        var path = Path.Combine(folder, "Status.json");
        try
        {
            if (!File.Exists(path)) return null;
            using var fs = JournalFiles.OpenShared(path);
            using var doc = JsonDocument.Parse(fs);
            return doc.RootElement.TryGetProperty("Balance", out var b) && b.ValueKind == JsonValueKind.Number && b.TryGetInt64(out var v)
                ? v : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null; // the game is half-way through rewriting it; try again next time
        }
    }
}
