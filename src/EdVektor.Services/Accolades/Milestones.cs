namespace EdVektor.Services.Accolades;

/// <summary>What only ever grows, counted over the whole journal.</summary>
public sealed class RecordTotals
{
    public long Jumps { get; internal set; }
    public double LightYears { get; internal set; }
    public long NeutronBoosts { get; internal set; }
    public long WhiteDwarfBoosts { get; internal set; }
    public long Injections { get; internal set; }
    public double FuelScooped { get; internal set; }
    public long Landings { get; internal set; }
    public long FirstFootfalls { get; internal set; }
    public long BodiesScanned { get; internal set; }
    public long FirstDiscoveries { get; internal set; }
    public long PlanetsMapped { get; internal set; }
    public long EfficientMaps { get; internal set; }
    public long EarthLikes { get; internal set; }
    public long WaterWorlds { get; internal set; }
    public long AmmoniaWorlds { get; internal set; }
    public long NeutronStars { get; internal set; }
    public long BlackHoles { get; internal set; }
    public long WhiteDwarfs { get; internal set; }
    public long SpeciesAnalysed { get; internal set; }
    public long DistinctSpecies { get; internal set; }
    public double BioSold { get; internal set; }
    public double DataSold { get; internal set; }
}

/// <summary>Which part of the game a milestone is about (its card on the page).</summary>
public enum MilestoneGroup { Travel, Exploration, Exobiology, Earnings }

/// <summary>
/// A milestone: a count with five tiers (I to V). Reaching a tier is an accolade. New milestones only need a line in
/// <see cref="Milestones.All"/>.
/// </summary>
/// <param name="Key">Stable id ("jumps"), part of each tier's accolade key.</param>
/// <param name="Title">"Jumps", "Earth-like worlds scanned".</param>
/// <param name="Group">Its card on the page.</param>
/// <param name="Value">What it counts.</param>
/// <param name="Tiers">The five thresholds, smallest first.</param>
/// <param name="Unit">After the number: " ly", " t", " CR"; empty for a count.</param>
/// <param name="Noun">The thing counted, for the accolade's title ("jumps" in "1,000 jumps").</param>
/// <param name="First">The title of a first tier of 1 ("First Earth-like world"); null when tier I is more than one.</param>
public sealed record Milestone(string Key, string Title, MilestoneGroup Group, Func<RecordTotals, double> Value, double[] Tiers,
    string Unit, string Noun, string? First = null)
{
    /// <summary>The tier reached (0 to 5).</summary>
    public int TierOf(RecordTotals t)
    {
        var v = Value(t);
        var n = 0;
        while (n < Tiers.Length && v >= Tiers[n]) n++;
        return n;
    }

    /// <summary>"1,000 jumps", "10K ly travelled", "1B CR from exploration data".</summary>
    public string TierTitle(int tier) =>
        tier == 1 && Tiers[0] == 1 && First is { } first ? first : Milestones.Amount(Tiers[tier - 1], Unit) + " " + Noun;
}

public static class Milestones
{
    public const int TierCount = 5;

    public static readonly IReadOnlyList<Milestone> All =
    [
        new("jumps", "Jumps", MilestoneGroup.Travel, t => t.Jumps, [100, 1_000, 5_000, 10_000, 25_000], "", "jumps"),
        new("light_years", "Light years travelled", MilestoneGroup.Travel, t => t.LightYears,
            [1_000, 10_000, 50_000, 100_000, 250_000], " ly", "travelled"),
        new("neutron_boosts", "Neutron boosts", MilestoneGroup.Travel, t => t.NeutronBoosts, [1, 10, 100, 1_000, 5_000], "", "neutron boosts", "First neutron boost"),
        new("fuel_scooped", "Fuel scooped", MilestoneGroup.Travel, t => t.FuelScooped, [100, 1_000, 10_000, 50_000, 100_000], " t", "of fuel scooped"),
        new("landings", "Landings", MilestoneGroup.Travel, t => t.Landings, [10, 100, 500, 1_000, 2_500], "", "landings"),

        new("bodies", "Bodies scanned", MilestoneGroup.Exploration, t => t.BodiesScanned, [100, 1_000, 5_000, 10_000, 25_000], "", "bodies scanned"),
        new("first_discoveries", "First discoveries", MilestoneGroup.Exploration, t => t.FirstDiscoveries,
            [10, 100, 1_000, 5_000, 10_000], "", "first discoveries"),
        new("mapped", "Planets mapped", MilestoneGroup.Exploration, t => t.PlanetsMapped, [10, 100, 500, 1_000, 2_500], "", "planets mapped"),
        new("efficient_maps", "Efficient maps", MilestoneGroup.Exploration, t => t.EfficientMaps, [10, 100, 500, 1_000, 2_500], "", "efficient maps"),
        new("earth_likes", "Earth-like worlds", MilestoneGroup.Exploration, t => t.EarthLikes, [1, 10, 50, 100, 250], "", "Earth-like worlds", "First Earth-like world"),
        new("water_worlds", "Water worlds", MilestoneGroup.Exploration, t => t.WaterWorlds, [1, 10, 50, 100, 250], "", "water worlds", "First water world"),
        new("ammonia_worlds", "Ammonia worlds", MilestoneGroup.Exploration, t => t.AmmoniaWorlds, [1, 10, 25, 50, 100], "", "ammonia worlds", "First ammonia world"),
        new("neutron_stars", "Neutron stars", MilestoneGroup.Exploration, t => t.NeutronStars, [1, 10, 100, 500, 1_000], "", "neutron stars", "First neutron star"),
        new("white_dwarfs", "White dwarfs", MilestoneGroup.Exploration, t => t.WhiteDwarfs, [1, 10, 100, 500, 1_000], "", "white dwarfs", "First white dwarf"),
        new("black_holes", "Black holes", MilestoneGroup.Exploration, t => t.BlackHoles, [1, 10, 50, 100, 250], "", "black holes", "First black hole"),

        new("species", "Species analysed", MilestoneGroup.Exobiology, t => t.SpeciesAnalysed, [1, 10, 50, 100, 500], "", "species analysed", "First species analysed"),
        new("distinct_species", "Different species", MilestoneGroup.Exobiology, t => t.DistinctSpecies, [5, 25, 50, 100, 150], "", "different species"),
        new("first_footfalls", "First footfalls", MilestoneGroup.Exobiology, t => t.FirstFootfalls, [1, 10, 50, 100, 250], "", "first footfalls", "Your first footfall"),

        new("data_sold", "Exploration data sold", MilestoneGroup.Earnings, t => t.DataSold,
            [10e6, 100e6, 1e9, 5e9, 10e9], " CR", "from exploration data"),
        new("bio_sold", "Exobiology sold", MilestoneGroup.Earnings, t => t.BioSold, [10e6, 100e6, 1e9, 5e9, 10e9], " CR", "from exobiology"),
    ];

    /// <summary>Every tier of every milestone.</summary>
    public static int TierTotal => All.Count * TierCount;

    /// <summary>"I", "II"... "V".</summary>
    public static string Roman(int tier) => tier switch { 1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V", _ => "" };

    /// <summary>"1,000", "10K ly", "1B CR": round thresholds as people say them.</summary>
    public static string Amount(double v, string unit)
    {
        if (unit == " CR")
            return (v >= 1e9 ? (v / 1e9).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "B"
                : (v / 1e6).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "M") + unit;
        return RecordKinds.Group(v) + unit;
    }
}
