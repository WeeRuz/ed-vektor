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

/// <summary>
/// Where you are on a planet's surface, from Status.json: latitude and longitude in degrees, heading in degrees
/// (0 north, 90 east), the planet's radius in metres and the body's name. <see cref="Altitude"/> is in metres: above
/// the ground below you, or above the planet's average radius high up (<see cref="StatusBits.AltitudeFromAverageRadius"/>
/// in <see cref="Flags"/>). The flags are Status.json's own, for the approach overlay.
/// </summary>
public sealed record SurfacePosition(double Latitude, double Longitude, double? Heading, double? PlanetRadius, string? BodyName,
    double? Altitude = null, uint Flags = 0, uint Flags2 = 0);

/// <summary>The bits of Status.json's Flags and Flags2 that the approach overlay reads.</summary>
public static class StatusBits
{
    public const uint Landed = 1u << 1;
    public const uint Supercruise = 1u << 4;
    public const uint HasLatLong = 1u << 21;
    public const uint InMainShip = 1u << 24;
    public const uint InSrv = 1u << 26;
    public const uint AltitudeFromAverageRadius = 1u << 29;

    /// <summary>Flags2: the ship is gliding from orbital cruise down to the surface.</summary>
    public const uint GlideMode = 1u << 12;
}

/// <summary>The ship as Status.json tells it while the game runs: fuel in the main tank and reservoir (t), cargo (t) and legal state.</summary>
public sealed record ShipStatus(double? FuelMain, double? FuelReservoir, double? Cargo, string? LegalState);

public static class StatusFile
{
    /// <summary>Fuel, cargo and legal state from Status.json; null when it is missing, unreadable or says none of them.</summary>
    public static ShipStatus? ReadShip(string folder)
    {
        var path = Path.Combine(folder, "Status.json");
        try
        {
            if (!File.Exists(path)) return null;
            using var fs = JournalFiles.OpenShared(path);
            using var doc = JsonDocument.Parse(fs);
            return ParseShip(doc.RootElement);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>The ship's fuel, cargo and legal state in a parsed Status.json; null when it says none of them.</summary>
    public static ShipStatus? ParseShip(JsonElement root)
    {
        static double? Num(JsonElement r, string name) =>
            r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : null;
        double? main = null, reservoir = null;
        if (root.TryGetProperty("Fuel", out var f) && f.ValueKind == JsonValueKind.Object)
        {
            main = Num(f, "FuelMain");
            reservoir = Num(f, "FuelReservoir");
        }
        var legal = root.TryGetProperty("LegalState", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() : null;
        var cargo = Num(root, "Cargo");
        return main is null && cargo is null && legal is null ? null : new ShipStatus(main, reservoir, cargo, legal);
    }

    /// <summary>Where you are on the surface, from Status.json; null when you are not near a surface or it is unreadable.</summary>
    public static SurfacePosition? ReadSurface(string folder)
    {
        var path = Path.Combine(folder, "Status.json");
        try
        {
            if (!File.Exists(path)) return null;
            using var fs = JournalFiles.OpenShared(path);
            using var doc = JsonDocument.Parse(fs);
            return ParseSurface(doc.RootElement);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>The surface position in a parsed Status.json; null without latitude and longitude.</summary>
    public static SurfacePosition? ParseSurface(JsonElement root)
    {
        static double? Num(JsonElement r, string name) =>
            r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : null;
        if (Num(root, "Latitude") is not { } lat || Num(root, "Longitude") is not { } lon) return null;
        var body = root.TryGetProperty("BodyName", out var bn) && bn.ValueKind == JsonValueKind.String ? bn.GetString() : null;
        static uint Bits(JsonElement r, string name) =>
            r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? (uint)n : 0;
        return new SurfacePosition(lat, lon, Num(root, "Heading"), Num(root, "PlanetRadius"), string.IsNullOrEmpty(body) ? null : body,
            Num(root, "Altitude"), Bits(root, "Flags"), Bits(root, "Flags2"));
    }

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
