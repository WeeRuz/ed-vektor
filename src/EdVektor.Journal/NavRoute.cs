using System.Text.Json;

namespace EdVektor.Journal;

/// <summary>What a planner says about a stop, beyond the star class (Spansh knows these, the game's route does not).</summary>
/// <param name="Refuel">Scoop here.</param>
/// <param name="Neutron">A neutron star to boost from.</param>
/// <param name="Scoopable">The star can be scooped.</param>
/// <param name="Inject">Use an FSD injection for the next jump.</param>
/// <param name="FuelInTank">Fuel on arrival, t.</param>
public sealed record StopHints(bool Refuel, bool Neutron, bool Scoopable, bool Inject, double? FuelInTank);

/// <summary>What to trade at a stop (Market's trade routes and run planner put these on the route).</summary>
/// <param name="Commodity">The commodity's name as the page shows it.</param>
/// <param name="Amount">Tonnes, when known.</param>
/// <param name="Station">The station (or carrier) to trade at.</param>
/// <param name="Price">Credits per tonne, when known.</param>
public sealed record TradeAction(TradeKind Kind, string Commodity, long? Amount = null, string? Station = null, long? Price = null);

/// <summary>One system on a route.</summary>
/// <param name="Name">The system's name, as the game (or the planner) spells it.</param>
/// <param name="SystemAddress">The game's id64 for the system; null when the source does not say.</param>
/// <param name="StarClass">Main star class ("K", "DA", "N"...); null when not known.</param>
/// <param name="Position">Galactic coordinates in light years (x, y, z); null when not known.</param>
/// <param name="Hints">What the planner said about the stop; null for the game's route.</param>
/// <param name="Trade">What to buy and sell here (trade routes); null elsewhere.</param>
public sealed record RouteStop(string Name, long? SystemAddress, string? StarClass, (double X, double Y, double Z)? Position, StopHints? Hints = null,
    IReadOnlyList<TradeAction>? Trade = null)
{
    /// <summary>The fuel scoop works on K, G, B, F, O, A and M stars (KGBFOAM).</summary>
    /// <remarks>Giants count too ("K_OrangeGiant"); "MS" (an S-type) and "AeBe" (a proto star) do not.</remarks>
    public bool IsScoopable => StarClass is { Length: > 0 } c ? "KGBFOAM".Contains(c[0]) && (c.Length == 1 || c[1] == '_') : Hints?.Scoopable == true;

    /// <summary>Neutron star or white dwarf: the FSD can be boosted there, carefully.</summary>
    public bool IsNeutron => StarClass == "N" || Hints?.Neutron == true;
    public bool IsWhiteDwarf => StarClass is { Length: > 0 } c && c[0] == 'D';

    /// <summary>Straight line distance to another stop, when both positions are known.</summary>
    public double? DistanceTo(RouteStop other) =>
        Position is { } a && other.Position is { } b
            ? Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z))
            : null;

    /// <summary>Same system: by id64 when both have one, otherwise by name.</summary>
    public bool IsSameSystem(long? address, string? name) =>
        SystemAddress is { } mine && address is { } theirs
            ? mine == theirs
            : name is not null && string.Equals(Name, name, StringComparison.OrdinalIgnoreCase);
}

/// <summary>The route the game has plotted, as NavRoute.json holds it.</summary>
public static class NavRouteFile
{
    public const string FileName = "NavRoute.json";

    /// <summary>The stops of the plotted route, origin first; empty when there is none (cleared, missing, unreadable).</summary>
    /// <returns>The route and the file's timestamp (null when it could not be read).</returns>
    public static (IReadOnlyList<RouteStop> Stops, DateTimeOffset? Timestamp) Read(string folder)
    {
        var path = Path.Combine(folder, FileName);
        try
        {
            if (!File.Exists(path)) return ([], null);
            using var fs = JournalFiles.OpenShared(path);
            using var doc = JsonDocument.Parse(fs);
            return Parse(doc.RootElement);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return ([], null);
        }
    }

    /// <summary>Reads the text of a NavRoute.json (or a NavRoute event that carries "Route").</summary>
    public static (IReadOnlyList<RouteStop> Stops, DateTimeOffset? Timestamp) Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return Parse(doc.RootElement);
        }
        catch (JsonException)
        {
            return ([], null);
        }
    }

    private static (IReadOnlyList<RouteStop>, DateTimeOffset?) Parse(JsonElement root)
    {
        DateTimeOffset? time = root.TryGetProperty("timestamp", out var t) && t.ValueKind == JsonValueKind.String && t.TryGetDateTimeOffset(out var ts) ? ts : null;
        if (root.TryGetProperty("event", out var ev) && ev.ValueKind == JsonValueKind.String && ev.GetString() == "NavRouteClear") return ([], time);
        if (!root.TryGetProperty("Route", out var route) || route.ValueKind != JsonValueKind.Array) return ([], time);

        var stops = new List<RouteStop>(route.GetArrayLength());
        foreach (var s in route.EnumerateArray())
        {
            if (s.ValueKind != JsonValueKind.Object) continue;
            if (!s.TryGetProperty("StarSystem", out var n) || n.ValueKind != JsonValueKind.String || n.GetString() is not { Length: > 0 } name) continue;
            long? address = s.TryGetProperty("SystemAddress", out var a) && a.TryGetInt64(out var av) ? av : null;
            string? star = s.TryGetProperty("StarClass", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
            (double, double, double)? pos = null;
            if (s.TryGetProperty("StarPos", out var p) && p.ValueKind == JsonValueKind.Array && p.GetArrayLength() == 3)
                pos = (p[0].GetDouble(), p[1].GetDouble(), p[2].GetDouble());
            stops.Add(new RouteStop(name, address, star, pos));
        }
        return (stops, time);
    }
}
