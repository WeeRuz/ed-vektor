namespace EdVektor.Journal;

/// <summary>The groups the space signals of a system are filed under (the Signals tab's filters, notable signals).</summary>
public enum SignalCategory
{
    /// <summary>Notable stellar phenomena (the game's "Codex" signals): life clouds, lagrange clouds, crystals…</summary>
    Phenomenon,

    /// <summary>Tourist beacons.</summary>
    TouristBeacon,

    /// <summary>Megaships.</summary>
    Megaship,

    /// <summary>Installations: relays, outposts in space that do not dock, research stations…</summary>
    Installation,

    /// <summary>Unidentified signal sources.</summary>
    Uss,

    /// <summary>Conflict zones.</summary>
    ConflictZone,

    /// <summary>Resource extraction sites.</summary>
    ExtractionSite,

    /// <summary>Nav beacons.</summary>
    NavBeacon,

    /// <summary>Stations and outposts you can dock at.</summary>
    Station,

    /// <summary>Fleet and squadron carriers.</summary>
    Carrier,

    /// <summary>Everything else.</summary>
    Other,
}

/// <summary>Files the game's signal types under <see cref="SignalCategory"/> and names them.</summary>
public static class SignalCategories
{
    /// <summary>Every group, in the order the filters list them.</summary>
    public static readonly IReadOnlyList<SignalCategory> All = Enum.GetValues<SignalCategory>();

    /// <summary>The group of a signal type from FSSSignalDiscovered ("USS", "Codex", "StationCoriolis"…).</summary>
    public static SignalCategory Of(string type) => type switch
    {
        "Codex" => SignalCategory.Phenomenon,
        "TouristBeacon" => SignalCategory.TouristBeacon,
        "Megaship" or "StationMegaShip" or "Titan" => SignalCategory.Megaship,
        "Installation" => SignalCategory.Installation,
        "USS" => SignalCategory.Uss,
        "Combat" or "AXCombat" => SignalCategory.ConflictZone,
        "ResourceExtraction" => SignalCategory.ExtractionSite,
        "NavBeacon" => SignalCategory.NavBeacon,
        "FleetCarrier" or "SquadronCarrier" => SignalCategory.Carrier,
        "Outpost" or "AsteroidBase" or "Dock" or "Station" => SignalCategory.Station,
        _ when type.StartsWith("Station", StringComparison.Ordinal) => SignalCategory.Station,
        _ => SignalCategory.Other,
    };

    /// <summary>The group's name in the singular ("Phenomenon", "USS").</summary>
    public static string Name(SignalCategory category) => category switch
    {
        SignalCategory.Phenomenon => "Phenomenon",
        SignalCategory.TouristBeacon => "Tourist beacon",
        SignalCategory.Megaship => "Megaship",
        SignalCategory.Installation => "Installation",
        SignalCategory.Uss => "USS",
        SignalCategory.ConflictZone => "Conflict zone",
        SignalCategory.ExtractionSite => "Extraction site",
        SignalCategory.NavBeacon => "Nav beacon",
        SignalCategory.Station => "Station",
        SignalCategory.Carrier => "Carrier",
        _ => "Other",
    };

    /// <summary>The group's name in the plural, for filters and settings ("Phenomena", "Tourist beacons").</summary>
    public static string Plural(SignalCategory category) => category switch
    {
        SignalCategory.Phenomenon => "Phenomena",
        SignalCategory.Uss => "USS",
        SignalCategory.Other => "Other",
        _ => Name(category) + "s",
    };

    /// <summary>
    /// A readable name for a notable stellar phenomenon from the game's own name ("$Fixed_Event_Life_Cloud;" gives
    /// "Life cloud"); null for other signals.
    /// </summary>
    public static string? Phenomenon(string rawName)
    {
        const string prefix = "$Fixed_Event_";
        if (!rawName.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var words = rawName[prefix.Length..].TrimEnd(';').Split('_', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return null;
        var text = string.Join(' ', words).ToLowerInvariant();
        return char.ToUpperInvariant(text[0]) + text[1..];
    }
}
