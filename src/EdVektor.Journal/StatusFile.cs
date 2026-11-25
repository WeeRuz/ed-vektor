using System.Text.Json;

namespace EdVektor.Journal;

/// <summary>Status.json: the small file the game rewrites several times a second while it runs.</summary>
/// <summary>
/// What Status.json says about where you are aiming: the target the game has set (<see cref="TargetName"/>, the body
/// <see cref="TargetBodyId"/> in the system <see cref="TargetSystem"/>), and the body you are near or on
/// (<see cref="NearBody"/>, with an id in the system you are in).
/// </summary>
public sealed record GameTarget(long? TargetSystem, int? TargetBodyId, string? TargetName, string? NearBody)
{
    public static readonly GameTarget None = new(null, null, null, null);
}

public static class StatusFile
{
    /// <summary>The target and the body you are near, from Status.json; null if it is missing or unreadable.</summary>
    public static GameTarget? ReadTarget(string folder)
    {
        var path = Path.Combine(folder, "Status.json");
        try
        {
            if (!File.Exists(path)) return null;
            using var fs = JournalFiles.OpenShared(path);
            using var doc = JsonDocument.Parse(fs);
            return ParseTarget(doc.RootElement);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>The target in a parsed Status.json.</summary>
    public static GameTarget ParseTarget(JsonElement root)
    {
        long? system = null;
        int? body = null;
        string? name = null;
        if (root.TryGetProperty("Destination", out var d) && d.ValueKind == JsonValueKind.Object)
        {
            if (d.TryGetProperty("System", out var sy) && sy.ValueKind == JsonValueKind.Number && sy.TryGetInt64(out var sv)) system = sv;
            if (d.TryGetProperty("Body", out var b) && b.ValueKind == JsonValueKind.Number && b.TryGetInt32(out var bv)) body = bv;
            if (d.TryGetProperty("Name", out var n) && n.ValueKind == JsonValueKind.String) name = n.GetString();
        }
        var near = root.TryGetProperty("BodyName", out var bn) && bn.ValueKind == JsonValueKind.String ? bn.GetString() : null;
        return new GameTarget(system, body, name, string.IsNullOrEmpty(near) ? null : near);
    }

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
