namespace EdVektor.Journal.Engineering;

/// <summary>Which engineering module type a journal item is ("int_hyperdrive_size5_class5" → "Frame Shift Drive").</summary>
public static class ModuleType
{
    // Item prefixes, the more specific first where they nest (pulselaserburst before pulselaser).
    private static readonly (string Prefix, string Type)[] Prefixes =
    [
        ("int_hyperdrive", "Frame Shift Drive"),
        ("int_engine", "Thrusters"),
        ("int_powerplant", "Power Plant"),
        ("int_powerdistributor", "Power Distributor"),
        ("int_lifesupport", "Life Support"),
        ("int_sensors", "Sensors"),
        ("int_shieldgenerator", "Shield Generator"),
        ("int_shieldcellbank", "Shield Cell Bank"),
        ("int_hullreinforcement", "Hull Reinforcement Package"),
        ("int_fuelscoop", "Fuel Scoop"),
        ("int_refinery", "Refinery"),
        ("int_repairer", "Auto Field-Maintenance Unit"),
        ("int_fsdinterdictor", "Frame Shift Drive Interdictor"),
        ("int_detailedsurfacescanner", "Detailed Surface Scanner"),
        ("int_dronecontrol_collection", "Collector Limpet Controller"),
        ("int_dronecontrol_fueltransfer", "Fuel Transfer Limpet Controller"),
        ("int_dronecontrol_resourcesiphon", "Hatch Breaker Limpet Controller"),
        ("int_dronecontrol_prospector", "Prospector Limpet Controller"),
        ("hpt_shieldbooster", "Shield Booster"),
        ("hpt_chafflauncher", "Chaff Launcher"),
        ("hpt_electroniccountermeasure", "Electronic Countermeasure"),
        ("hpt_heatsinklauncher", "Heat Sink Launcher"),
        ("hpt_plasmapointdefence", "Point Defence"),
        ("hpt_cargoscanner", "Manifest Scanner"),
        ("hpt_cloudscanner", "Frame Shift Wake Scanner"),
        ("hpt_crimescanner", "Kill Warrant Scanner"),
        ("hpt_beamlaser", "Beam Laser"),
        ("hpt_pulselaserburst", "Burst Laser"),
        ("hpt_pulselaser", "Pulse Laser"),
        ("hpt_cannon", "Cannon"),
        ("hpt_slugshot", "Fragment Cannon"),
        ("hpt_multicannon", "Multi-cannon"),
        ("hpt_plasmaaccelerator", "Plasma Accelerator"),
        ("hpt_railgun", "Rail Gun"),
        ("hpt_basicmissilerack", "Seeker Missile Rack"),
        ("hpt_dumbfiremissilerack", "Missile Rack"),
        ("hpt_minelauncher", "Mine Launcher"),
        ("hpt_advancedtorppylon", "Torpedo Pylon"),
    ];

    /// <summary>The module type of a journal item; null for a module that cannot be engineered.</summary>
    public static string? Of(string? item)
    {
        if (string.IsNullOrWhiteSpace(item)) return null;
        var s = item.Trim().ToLowerInvariant();
        if (s.Contains("_armour_", StringComparison.Ordinal)) return "Armour";
        foreach (var (prefix, type) in Prefixes)
            if (s.StartsWith(prefix, StringComparison.Ordinal)) return type;
        return null;
    }

    /// <summary>"5A" from "int_hyperdrive_overcharge_size5_class5"; null when the item says no size and class.</summary>
    public static string? Rating(string? item)
    {
        if (string.IsNullOrWhiteSpace(item)) return null;
        var s = item.ToLowerInvariant();
        var size = Number(s, "_size");
        var cls = Number(s, "_class");
        if (size is null || cls is null || cls < 1 || cls > 5) return null;
        return $"{size}{"EDCBA"[cls.Value - 1]}";
    }

    private static int? Number(string s, string tag)
    {
        var i = s.IndexOf(tag, StringComparison.Ordinal);
        if (i < 0) return null;
        i += tag.Length;
        var j = i;
        while (j < s.Length && char.IsAsciiDigit(s[j])) j++;
        return j > i && int.TryParse(s.AsSpan(i, j - i), out var n) ? n : null;
    }
}
