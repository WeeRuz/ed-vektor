using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace EdVektor.Journal.Fleet;

/// <summary>
/// Links that open a ship's exact build in EDSY or Coriolis: the journal's Loadout event as compact JSON, gzipped and
/// written as URL-safe base64 (with "=" as "%3D"), the format both sites read.
/// </summary>
public static class LoadoutLinks
{
    public static string? Edsy(string? loadoutJson) => Encode(loadoutJson) is { } d ? "https://edsy.org/#/I=" + d : null;

    public static string? Coriolis(string? loadoutJson) => Encode(loadoutJson) is { } d ? "https://coriolis.io/import?data=" + d : null;

    /// <summary>The build as the links carry it; null when it is not a Loadout event.</summary>
    public static string? Encode(string? loadoutJson)
    {
        if (string.IsNullOrWhiteSpace(loadoutJson)) return null;
        string compact;
        try
        {
            using var doc = JsonDocument.Parse(loadoutJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("event", out var ev) || ev.GetString() != "Loadout") return null;
            compact = JsonSerializer.Serialize(doc.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
            gz.Write(Encoding.UTF8.GetBytes(compact));
        return Convert.ToBase64String(ms.ToArray()).Replace('+', '-').Replace('/', '_').Replace("=", "%3D", StringComparison.Ordinal);
    }

    /// <summary>The Loadout JSON back from <see cref="Encode"/> (for tests and checks).</summary>
    public static string Decode(string data)
    {
        var b64 = data.Replace("%3D", "=", StringComparison.Ordinal).Replace('-', '+').Replace('_', '/');
        using var gz = new GZipStream(new MemoryStream(Convert.FromBase64String(b64)), CompressionMode.Decompress);
        using var reader = new StreamReader(gz, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
