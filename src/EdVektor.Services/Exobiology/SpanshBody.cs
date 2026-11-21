using System.Globalization;
using System.Text.Json.Nodes;
using EdVektor.Journal.Exo;

namespace EdVektor.Services.Exobiology;

/// <summary>
/// A body from Spansh's bodies search, and how to turn it into what the exobiology prediction reads. Spansh writes
/// EDSM-style names and units (g, atm, km, AU, days); the journal's own are rebuilt here.
/// </summary>
public sealed class SpanshBody
{
    private readonly JsonObject _o;

    public SpanshBody(JsonObject o) => _o = o;

    public string Name => Str("name") ?? "";
    public int? BodyId => Num("body_id") is { } n ? (int)n : null;
    public string? Type => Str("type");
    public string? Subtype => Str("subtype");
    /// <summary>From the search's reference point, ly.</summary>
    public double? Distance => Num("distance");
    public double? DistanceToArrival => Num("distance_to_arrival");
    public double? Gravity => Num("gravity");
    public double? SurfaceTemperature => Num("surface_temperature");
    public string? Atmosphere => Str("atmosphere");
    public string SystemName => Str("system_name") ?? "";
    public long? SystemId64 => Num("system_id64") is { } n ? (long)n : null;
    public (double X, double Y, double Z)? SystemPosition =>
        Num("system_x") is { } x && Num("system_y") is { } y && Num("system_z") is { } z ? (x, y, z) : null;
    public string? UpdatedAt => Str("updated_at");
    public string? SignalsUpdatedAt => Str("signals_updated_at");

    /// <summary>Count of a signal ("Biological"), whatever the case.</summary>
    public int Signal(string name) =>
        Items("signals").Where(s => string.Equals(Str(s, "name"), name, StringComparison.OrdinalIgnoreCase)).Sum(s => (int)(Num(s, "count") ?? 0));

    public IReadOnlyList<string> SignalNames => [.. Items("signals").Select(s => Str(s, "name")).OfType<string>()];

    /// <summary>Genera the DSS found (Spansh lists names, or objects with a name).</summary>
    public IReadOnlyList<string> Genuses =>
        _o["genuses"] is JsonArray a
            ? [.. a.Select(g => g is JsonValue v && v.TryGetValue<string>(out var s) ? s : g is JsonObject go ? Str(go, "name") : null).OfType<string>()]
            : [];

    /// <summary>Surface landmarks (type = genus, subtype = species): someone logged samples there.</summary>
    public IReadOnlyList<(string Type, string Subtype, long Value)> Landmarks =>
        [.. Items("landmarks").Select(l => (Str(l, "type") ?? "", Str(l, "subtype") ?? "", (long)(Num(l, "value") ?? 0)))];

    /// <summary>The newest date Spansh has for the body.</summary>
    public DateTimeOffset? LastData => new[] { UpdatedAt, SignalsUpdatedAt }
        .Select(s => DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : (DateTimeOffset?)null)
        .Max();

    // ---- To the prediction's inputs ----

    /// <summary>Spansh (EDSM-style) planet sub-type → the journal's PlanetClass.</summary>
    public static string JournalPlanetClass(string sub)
    {
        var s = sub.Trim();
        switch (s)
        {
            case "Metal-rich body": return "Metal rich body";
            case "High metal content world": return "High metal content body";
            case "Rocky Ice world" or "Rocky ice world": return "Rocky ice body";
            case "Earth-like world": return "Earthlike body";
            case "Gas giant with water-based life": return "Gas giant with water based life";
            case "Gas giant with ammonia-based life": return "Gas giant with ammonia based life";
            case "Helium-rich gas giant": return "Helium rich gas giant";
        }
        if (s.StartsWith("Class ", StringComparison.Ordinal) && s.EndsWith(" gas giant", StringComparison.Ordinal))
            return $"Sudarsky class {s[6..^10]} gas giant";
        return s;
    }

    /// <summary>The journal's PlanetClass → Spansh's sub-type.</summary>
    public static string SpanshSubtype(string journal) => journal switch
    {
        "High metal content body" => "High metal content world",
        "Metal rich body" => "Metal-rich body",
        "Rocky ice body" => "Rocky Ice world",
        "Earthlike body" => "Earth-like world",
        _ => journal,
    };

    /// <summary>"Thin Carbon dioxide", "Hot thin Neon-rich" → the journal's AtmosphereType ("CarbonDioxide", "NeonRich"); null for none.</summary>
    public static string? JournalAtmosphere(string spansh)
    {
        var words = spansh.Split([' ', '\t', '-'], StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 0 && words[0].ToLowerInvariant() is "hot" or "thin" or "thick") words.RemoveAt(0);
        var joined = string.Join(" ", words);
        if (joined.Length == 0 || joined.Equals("no atmosphere", StringComparison.OrdinalIgnoreCase) || joined.Equals("none", StringComparison.OrdinalIgnoreCase))
            return null;
        return string.Concat(words.Where(w => !w.Equals("and", StringComparison.OrdinalIgnoreCase))
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant()));
    }

    /// <summary>Spansh's star sub-type ("K (Yellow-Orange) Star", "White Dwarf (DA) Star") → the journal's StarType.</summary>
    public static string JournalStarType(string sub)
    {
        var s = sub.Trim();
        var lo = s.ToLowerInvariant();
        if (lo.StartsWith("supermassive black hole", StringComparison.Ordinal)) return "SupermassiveBlackHole";
        if (lo.Contains("black hole")) return "H";
        if (lo.Contains("neutron")) return "N";
        if (lo.Contains("t tauri")) return "TTS";
        if (lo.Contains("herbig")) return "AeBe";
        if (lo.StartsWith("white dwarf", StringComparison.Ordinal) && s.IndexOf('(') is var i and >= 0 && s.IndexOf(')') is var j && j > i)
            return s[(i + 1)..j].Trim();
        if (s.StartsWith("Wolf-Rayet", StringComparison.Ordinal))
            return "W" + string.Concat(s[10..].Replace("Star", "").Where(char.IsAsciiLetter));
        var head = string.Concat(s.TakeWhile(char.IsAsciiLetter));
        if (lo.Contains("giant"))
        {
            var giant = head switch
            {
                "M" when lo.Contains("super") => "M_RedSuperGiant",
                "M" => "M_RedGiant",
                "K" => "K_OrangeGiant",
                "A" => "A_BlueWhiteSuperGiant",
                "B" => "B_BlueWhiteSuperGiant",
                "F" => "F_WhiteSuperGiant",
                "G" => "G_WhiteSuperGiant",
                _ => "",
            };
            if (giant.Length > 0) return giant;
        }
        return head;
    }

    /// <summary>A parent's body id from Spansh's id64 (the body id sits in the top nine bits).</summary>
    private static int ParentBodyId(long id64) => id64 >= 1L << 55 ? (int)(id64 >> 55) : (int)id64;

    public List<(string Kind, int Id)> Parents =>
        [.. Items("parents").Where(p => Str(p, "type") is not null && Num(p, "id64") is not null)
            .Select(p => (Str(p, "type")!, ParentBodyId((long)Num(p, "id64")!.Value)))];

    /// <summary>The body as the prediction reads it.</summary>
    public ExoBody ToExoBody()
    {
        var atmosphere = Atmosphere?.Trim() is { Length: > 0 } a ? a : null;
        var volc = Str("volcanism_type")?.Trim();
        string? volcanism = volc is null ? null
            : volc.Length == 0 || volc.Equals("No volcanism", StringComparison.OrdinalIgnoreCase) ? ""
            : volc.ToLowerInvariant() + " volcanism";
        var solid = Items("solid_composition").ToList();
        double Share(string n) => solid.Where(s => string.Equals(Str(s, "name"), n, StringComparison.OrdinalIgnoreCase)).Select(s => (Num(s, "share") ?? 0) / 100).FirstOrDefault();
        var atmoType = atmosphere is null ? null : JournalAtmosphere(atmosphere);
        return new ExoBody
        {
            PlanetClass = Subtype is { } st ? JournalPlanetClass(st) : "",
            AtmosphereType = atmoType,
            Atmosphere = atmoType is null ? null : atmosphere!.ToLowerInvariant() + " atmosphere",
            AtmosphereComposition = [.. Items("atmosphere_composition")
                .Select(s => (JournalAtmosphere(Str(s, "name") ?? ""), Num(s, "share") ?? 0)).Where(x => x.Item1 is not null).Select(x => (x.Item1!, x.Item2))],
            Materials = [.. Items("materials").Select(m => ((Str(m, "name") ?? "").ToLowerInvariant(), Num(m, "share") ?? 0))],
            Composition = solid.Count > 0 ? [Share("Ice"), Share("Rock"), Share("Metal")] : null,
            GravityMs2 = Gravity * Exo.EarthG,
            TemperatureK = SurfaceTemperature,
            PressurePa = Num("surface_pressure") * Exo.AtmPa,
            Volcanism = volcanism,
            Landable = Bool("is_landable"),
            MassEm = Num("earth_masses"),
            RadiusM = Num("radius") * 1000,
            SemiMajorAxisM = Num("semi_major_axis") * Exo.AuM,
            Eccentricity = Num("orbital_eccentricity"),
            InclinationDeg = Num("orbital_inclination"),
            PeriapsisDeg = Num("arg_of_periapsis"),
            AscendingNodeDeg = Num("ascending_node"),
            MeanAnomalyDeg = Num("mean_anomaly"),
            OrbitalPeriodS = Num("orbital_period") * 86_400,
            RotationPeriodS = Num("rotational_period") * 86_400,
            TidalLock = Bool("is_rotational_period_tidally_locked"),
            TerraformState = Str("terraforming_state"),
            DistanceLs = DistanceToArrival,
            Parents = Parents,
        };
    }

    /// <summary>A star of the system as the context builder reads it; null when it is not a star.</summary>
    public SysRecord? ToStarRecord()
    {
        if (BodyId is not { } id || Subtype is not { } sub) return null;
        var spectral = Str("spectral_class");
        int? subclass = spectral?.FirstOrDefault(char.IsAsciiDigit) is { } d and not '\0' ? d - '0' : null;
        return new SysRecord
        {
            BodyId = id,
            Name = Name,
            StarType = JournalStarType(sub),
            Subclass = subclass,
            Luminosity = Str("luminosity_class"),
            StellarMass = Num("solar_masses"),
            RadiusM = Num("solar_radius") * 695_700_000.0,
            SurfaceTemperatureK = SurfaceTemperature,
            AbsoluteMagnitude = Num("absolute_magnitude"),
            DistanceLs = DistanceToArrival,
            SemiMajorAxisM = Num("semi_major_axis") * Exo.AuM,
            Parents = Parents,
        };
    }

    /// <summary>The system as the context builder reads it: its stars (from Spansh) and this body.</summary>
    public SystemInfo ToSystem(IEnumerable<SpanshBody> stars)
    {
        var records = stars.Select(s => s.ToStarRecord()).OfType<SysRecord>().ToList();
        if (BodyId is { } id)
            records.Add(new SysRecord
            {
                BodyId = id,
                Name = Name,
                DistanceLs = DistanceToArrival,
                SemiMajorAxisM = Num("semi_major_axis") * Exo.AuM,
                Parents = Parents,
                PlanetClass = Subtype is { } st ? JournalPlanetClass(st) : null,
            });
        return new SystemInfo
        {
            Name = SystemName,
            Address = SystemId64,
            Coords = SystemPosition is { } p ? [p.X, p.Y, p.Z] : null,
            Records = records,
        };
    }

    // ---- JSON ----

    private string? Str(string key) => Str(_o, key);
    private double? Num(string key) => Num(_o, key);
    private bool? Bool(string key) => _o[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
    private IEnumerable<JsonObject> Items(string key) => (_o[key] as JsonArray ?? []).OfType<JsonObject>();

    private static string? Str(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static double? Num(JsonObject o, string key) => o[key] is JsonValue v
        ? v.TryGetValue<double>(out var d) ? d
        : v.TryGetValue<string>(out var t) && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : null
        : null;
}
