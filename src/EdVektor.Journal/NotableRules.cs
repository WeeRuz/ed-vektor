namespace EdVektor.Journal;

/// <summary>Why a body is notable.</summary>
public enum NotableReason
{
    EarthLike,
    WaterWorld,
    AmmoniaWorld,
    GasGiantLife,
    Terraformable,
    HighValue,
    BioSignals,
    BlackHole,
    NeutronStar,
    WhiteDwarf,
    WolfRayet,
}

/// <summary>
/// Which bodies are worth telling the commander about: one rule for the Notable bodies overlay (and later the alerts).
/// The rule WeeRuz worked out for Elite Nexus, kept as it was: the valuable world classes, terraformables, gas giants
/// with life, high value (the app's own limit, Settings › High value bodies), biological signals (known from the honk,
/// before the body is scanned), black holes and neutron stars; white dwarfs and Wolf-Rayet stars off by default.
/// </summary>
public sealed class NotableRules
{
    public bool HighValue { get; set; } = true;
    public bool EarthLike { get; set; } = true;
    public bool WaterWorld { get; set; } = true;
    public bool AmmoniaWorld { get; set; } = true;
    public bool Terraformable { get; set; } = true;
    public bool GasGiantLife { get; set; } = true;

    /// <summary>Planets and moons with biological signals.</summary>
    public bool BioSignals { get; set; } = true;
    public bool BlackHole { get; set; } = true;
    public bool NeutronStar { get; set; } = true;
    public bool WhiteDwarf { get; set; }
    public bool WolfRayet { get; set; }

    /// <summary>
    /// Leave a planet off the list once nothing is left to do on it (Settings › To-do says what counts). Stars stay.
    /// </summary>
    public bool HideWhenDone { get; set; }

    /// <summary>
    /// The reasons <paramref name="b"/> is notable, in a fixed order; empty when it is not (or is not scanned yet).
    /// <paramref name="highValueAt"/> is the high value limit: a planet worth at least that in all (scan, mapping and
    /// exobiology, <see cref="ScannedBody.TotalValue"/>) counts.
    /// </summary>
    public IReadOnlyList<NotableReason> Reasons(ScannedBody b, long highValueAt)
    {
        var r = new List<NotableReason>();
        if (b.IsScanned)
        {
            switch (b.PlanetClass)
            {
                case "Earthlike body" when EarthLike: r.Add(NotableReason.EarthLike); break;
                case "Water world" when WaterWorld: r.Add(NotableReason.WaterWorld); break;
                case "Ammonia world" when AmmoniaWorld: r.Add(NotableReason.AmmoniaWorld); break;
                case "Gas giant with water based life" or "Gas giant with ammonia based life" or "Water giant with life" when GasGiantLife:
                    r.Add(NotableReason.GasGiantLife);
                    break;
            }
            if (Terraformable && b.IsPlanet && b.Terraformable) r.Add(NotableReason.Terraformable);
            if (HighValue && b.IsPlanet && b.TotalValue >= highValueAt) r.Add(NotableReason.HighValue);
            if (b.StarType is { } t)
            {
                if (BlackHole && t is "H" or "SupermassiveBlackHole") r.Add(NotableReason.BlackHole);
                else if (NeutronStar && t == "N") r.Add(NotableReason.NeutronStar);
                else if (WhiteDwarf && t.StartsWith('D')) r.Add(NotableReason.WhiteDwarf);
                else if (WolfRayet && t.StartsWith('W')) r.Add(NotableReason.WolfRayet);
            }
        }
        // The signals are known before the body is scanned (the honk comes first).
        if (BioSignals && b.BioSignals > 0) r.Add(NotableReason.BioSignals);
        return r;
    }

    public static string Label(NotableReason reason) => reason switch
    {
        NotableReason.EarthLike => "Earth-like world",
        NotableReason.WaterWorld => "Water world",
        NotableReason.AmmoniaWorld => "Ammonia world",
        NotableReason.GasGiantLife => "Gas giant with life",
        NotableReason.Terraformable => "Terraformable",
        NotableReason.HighValue => "High value",
        NotableReason.BioSignals => "Biological signals",
        NotableReason.BlackHole => "Black hole",
        NotableReason.NeutronStar => "Neutron star",
        NotableReason.WhiteDwarf => "White dwarf",
        NotableReason.WolfRayet => "Wolf-Rayet star",
        _ => reason.ToString(),
    };
}
