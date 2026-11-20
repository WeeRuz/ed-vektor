using System.Text.Json.Nodes;

namespace EdVektor.Services;

internal static class JsonTools
{
    /// <summary>A deep copy of an object.</summary>
    public static JsonObject Copy(JsonObject o) => (JsonObject)o.DeepClone();

    /// <summary>Removes every key ending in "_Localised", at any depth.</summary>
    public static void StripLocalised(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var key in o.Select(p => p.Key).Where(k => k.EndsWith("_Localised", StringComparison.Ordinal)).ToList())
                    o.Remove(key);
                foreach (var (_, child) in o) StripLocalised(child);
                break;
            case JsonArray a:
                foreach (var child in a) StripLocalised(child);
                break;
        }
    }

    public static string? Str(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    public static long? Long(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<long>(out var l) ? l : null;

    public static JsonArray Pos(double[] p) => [p[0], p[1], p[2]];
}
