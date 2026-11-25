using System.Text.Json;
using EdVektor.Journal.Exo;

namespace EdVektor.Journal;

/// <summary>Where a sample was taken, in degrees.</summary>
public sealed record SamplePoint(double Latitude, double Longitude);

/// <summary>
/// The plant you are sampling: the species, how many of the three samples are taken, where each was taken (only known
/// while the app runs: the journal has no positions) and how far apart they must be (the colony range).
/// </summary>
public sealed class SampleInProgress
{
    public required string Species { get; init; }
    public required string Genus { get; init; }
    public string? Colour { get; init; }
    public long? SystemAddress { get; init; }
    public long? BodyId { get; init; }
    public DateTimeOffset Started { get; init; }

    /// <summary>1 to 3 samples taken.</summary>
    public int Stage { get; set; }

    /// <summary>Analysed: all three samples are in.</summary>
    public bool Complete { get; set; }

    public List<SamplePoint> Points { get; init; } = [];

    /// <summary>How far apart the samples must be, in metres; null when the genus is unknown.</summary>
    public int? ColonyRangeM => SampleTracker.ColonyRange(Species, Genus);

    public long? BaseValue => ExobiologyValue.Of(Species);

    /// <summary>Metres to the nearest earlier sample from <paramref name="at"/>, along the surface.</summary>
    public double? NearestM(SurfacePosition at, double radiusM) =>
        Points.Count == 0 ? null : Points.Min(p => Surface.Distance(p, at.Latitude, at.Longitude, radiusM));
}

/// <summary>Distances and directions on a planet's surface.</summary>
public static class Surface
{
    /// <summary>Great-circle distance in metres.</summary>
    public static double Distance(SamplePoint p, double lat, double lon, double radiusM)
    {
        var (lat1, lon1) = (Rad(p.Latitude), Rad(p.Longitude));
        var (lat2, lon2) = (Rad(lat), Rad(lon));
        var h = Math.Pow(Math.Sin((lat2 - lat1) / 2), 2) + Math.Cos(lat1) * Math.Cos(lat2) * Math.Pow(Math.Sin((lon2 - lon1) / 2), 2);
        return 2 * radiusM * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    /// <summary>
    /// Where <paramref name="p"/> is from you, in metres to your right and ahead of you as you face
    /// <paramref name="heading"/> (flat near you, which is fine within a few kilometres).
    /// </summary>
    public static (double Right, double Ahead) Offset(SurfacePosition me, SamplePoint p, double radiusM, double heading)
    {
        var east = Rad(p.Longitude - me.Longitude) * radiusM * Math.Cos(Rad(me.Latitude));
        var north = Rad(p.Latitude - me.Latitude) * radiusM;
        var h = Rad(heading);
        return (east * Math.Cos(h) - north * Math.Sin(h), east * Math.Sin(h) + north * Math.Cos(h));
    }

    private static double Rad(double deg) => deg * Math.PI / 180;
}

/// <summary>
/// Follows sampling from ScanOrganic: Log starts a plant (sample 1), Sample adds one, Analyse finishes it. The position
/// of each sample comes from Status.json at that moment (<c>here</c>), so it is only known live. Leaving the planet
/// (supercruise, a jump) or dying drops an unfinished plant, as the game does.
/// </summary>
public sealed class SampleTracker
{
    public static readonly HashSet<string> Events = new(StringComparer.Ordinal)
    {
        "ScanOrganic", "SupercruiseEntry", "FSDJump", "CarrierJump", "Died", "Resurrect",
    };

    public SampleInProgress? Current { get; private set; }

    /// <summary>Applies an event; true when the plant being sampled changed.</summary>
    public bool Observe(string eventName, DateTimeOffset timestamp, JsonElement e, SurfacePosition? here = null)
    {
        switch (eventName)
        {
            case "ScanOrganic":
                return OnScan(timestamp, e, here);
            case "SupercruiseEntry" or "FSDJump" or "CarrierJump" or "Died" or "Resurrect":
                if (Current is null) return false;
                Current = null;
                return true;
        }
        return false;
    }

    private bool OnScan(DateTimeOffset timestamp, JsonElement e, SurfacePosition? here)
    {
        var species = Str(e, "Species_Localised") ?? Symbol(Str(e, "Species"));
        if (species is null) return false;
        var type = Str(e, "ScanType");
        var sa = Long(e, "SystemAddress");
        var body = Long(e, "Body");
        var same = Current is { } c && !c.Complete && string.Equals(c.Species, species, StringComparison.OrdinalIgnoreCase)
            && c.SystemAddress == sa && c.BodyId == body;

        if (type == "Log" || !same)
        {
            // A new plant (a Sample without its Log means we missed the start: count from there).
            Current = new SampleInProgress
            {
                Species = species,
                Genus = Str(e, "Genus_Localised") ?? Symbol(Str(e, "Genus")) ?? ExobiologyValue.GenusOf(species),
                Colour = ExobiologyTracker.Colour(Str(e, "Variant_Localised")),
                SystemAddress = sa,
                BodyId = body,
                Started = timestamp,
                Stage = type switch { "Analyse" => 3, "Sample" => 2, _ => 1 },
                Complete = type == "Analyse",
            };
            if (type != "Analyse" && here is not null) Current.Points.Add(new SamplePoint(here.Latitude, here.Longitude));
            return true;
        }

        var cur = Current!;
        if (type == "Analyse")
        {
            cur.Stage = 3;
            cur.Complete = true;
            return true;
        }
        cur.Stage = Math.Min(3, cur.Stage + 1);
        if (here is not null) cur.Points.Add(new SamplePoint(here.Latitude, here.Longitude));
        return true;
    }

    /// <summary>Picks up where a saved plant left off (its points), when it is the same plant.</summary>
    public void Restore(SampleInProgress? saved)
    {
        if (saved is null || Current is not { } c) return;
        if (!string.Equals(c.Species, saved.Species, StringComparison.OrdinalIgnoreCase) || c.SystemAddress != saved.SystemAddress
            || c.BodyId != saved.BodyId || c.Started != saved.Started || c.Points.Count > 0) return;
        c.Points.AddRange(saved.Points.Take(c.Stage));
    }

    /// <summary>The colony range of the species (EDEXO's minSampleM), else of its genus.</summary>
    public static int? ColonyRange(string species, string genus)
    {
        var db = ExoDb.Instance;
        var sp = db.Species.FirstOrDefault(s => string.Equals(s.Name, species, StringComparison.OrdinalIgnoreCase));
        if (sp?.MinSampleM is { } m) return m;
        var g = genus.Trim();
        return db.Species.Where(s => s.MinSampleM is not null && g.Length > 0
                && (s.Genus.StartsWith(g, StringComparison.OrdinalIgnoreCase) || g.StartsWith(s.Genus.TrimEnd('s'), StringComparison.OrdinalIgnoreCase)))
            .Select(s => s.MinSampleM).FirstOrDefault();
    }

    private static string? Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? Long(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;

    private static string? Symbol(string? s) => s is null || s.StartsWith('$') ? null : s;
}
