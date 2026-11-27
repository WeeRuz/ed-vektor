using System.Globalization;
using System.Text.Json.Nodes;

namespace EdVektor.Services.Spansh;

/// <summary>A ring with hotspots on record at Spansh.</summary>
/// <param name="Signals">Hotspots by commodity name, most first.</param>
/// <param name="DistanceLy">From the reference system.</param>
/// <param name="ArrivalLs">The ring's body from the arrival star.</param>
public sealed record HotspotHit(
    string System, string Body, string Ring, string? RingType, IReadOnlyList<(string Name, int Count)> Signals,
    double? DistanceLy, double? ArrivalLs, string? Reserve)
{
    public int CountOf(string name) =>
        Signals.Where(s => Same(s.Name, name)).Select(s => s.Count).DefaultIfEmpty(0).Max();

    /// <summary>Spansh and the journal name a few commodities differently ("Void Opal" / "Void Opals").</summary>
    public static bool Same(string a, string b) =>
        string.Equals(a.TrimEnd('s'), b.TrimEnd('s'), StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Spansh's bodies search, asked for rings with hotspots of one commodity near a system (Economy › Mining › Hotspots).
/// </summary>
public static class SpanshHotspots
{
    public const int PageSize = 50;

    /// <summary>Rings with at least <paramref name="minCount"/> hotspots of the commodity, nearest first.</summary>
    /// <exception cref="PlotException">Spansh said no, or could not be reached.</exception>
    public static async Task<IReadOnlyList<HotspotHit>> FindHotspotsAsync(this SpanshPlotter spansh, string commodity, string referenceSystem,
        int minCount = 1, CancellationToken cancel = default, (double X, double Y, double Z)? origin = null)
    {
        var page = await spansh.SearchAsync(ServiceEndpoints.Spansh.BodySearch, Query(commodity, referenceSystem, minCount, origin), cancel);
        return Parse(page.Results, commodity);
    }

    /// <summary>
    /// The search Spansh's bodies page sends for a "ring signals" filter: shaped like its "signals" filter (planet
    /// signals, used by Find planets), which takes "count", not "value" (Spansh answered "invalid request" to "value").
    /// Searched from <paramref name="origin"/>'s coordinates when known, as Find planets does: Spansh answers "invalid
    /// request" to a reference system it does not know (far out, where nobody has been).
    /// </summary>
    public static JsonObject Query(string commodity, string referenceSystem, int minCount = 1, (double X, double Y, double Z)? origin = null)
    {
        var q = Base(commodity, minCount);
        if (origin is { } o) q["reference_coords"] = new JsonObject { ["x"] = o.X, ["y"] = o.Y, ["z"] = o.Z };
        else q["reference_system"] = referenceSystem.Trim();
        return q;
    }

    private static JsonObject Base(string commodity, int minCount) => new()
    {
        ["filters"] = new JsonObject
        {
            ["ring_signals"] = new JsonArray(new JsonObject
            {
                ["comparison"] = "<=>",
                ["count"] = new JsonArray(Math.Max(1, minCount), 9999),
                ["name"] = commodity,
            }),
        },
        ["sort"] = new JsonArray(new JsonObject { ["distance"] = new JsonObject { ["direction"] = "asc" } }),
        ["size"] = PageSize,
        ["page"] = 0,
    };

    /// <summary>
    /// The rings of Spansh's bodies that have the commodity. Ring signals come as a list of {name, count}, as
    /// {name: count}, or nested under "signals" as in Spansh's dumps; all are read.
    /// </summary>
    public static List<HotspotHit> Parse(IEnumerable<JsonObject> bodies, string commodity)
    {
        var hits = new List<HotspotHit>();
        foreach (var b in bodies)
        {
            var body = Str(b["name"]) ?? "";
            var system = Str(b["system_name"]) ?? Str((b["system"] as JsonObject)?["name"]) ?? "";
            foreach (var ring in (b["rings"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var signals = Signals(ring["signals"]);
                if (signals.Count == 0 || !signals.Any(s => HotspotHit.Same(s.Name, commodity))) continue;
                hits.Add(new HotspotHit(system, body, Str(ring["name"]) ?? body, Str(ring["type"]),
                    [.. signals.OrderByDescending(s => s.Count).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)],
                    Num(b["distance"]), Num(b["distance_to_arrival"]), Str(b["reserve_level"])));
            }
        }
        return [.. hits.OrderBy(h => h.DistanceLy ?? double.MaxValue).ThenByDescending(h => h.CountOf(commodity))];
    }

    private static List<(string Name, int Count)> Signals(JsonNode? node)
    {
        var list = new List<(string, int)>();
        switch (node)
        {
            case JsonArray a:
                foreach (var s in a.OfType<JsonObject>())
                    if (Str(s["name"]) is { Length: > 0 } n && !n.StartsWith('$')) list.Add((n, (int)(Num(s["count"]) ?? Num(s["value"]) ?? 1)));
                break;
            case JsonObject o when o["signals"] is JsonObject inner:
                return Signals(inner);
            case JsonObject o:
                foreach (var (k, v) in o)
                    if (!k.StartsWith('$') && k != "update_time" && k != "updateTime" && Num(v) is { } c) list.Add((k, (int)c));
                break;
        }
        return list;
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static double? Num(JsonNode? n) => n is JsonValue v
        ? v.TryGetValue<double>(out var d) ? d
        : v.TryGetValue<long>(out var l) ? l
        : v.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : null
        : null;
}
