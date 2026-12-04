using System.Text.Json;
using EdVektor.Journal.Exo;

namespace EdVektor.Journal.Tests;

public class ExoRarityTests
{
    private static readonly (double, double, double) Sol = (0, 0, 0);

    [Fact]
    public void Gives_every_known_species_a_tier_and_a_letter()
    {
        Assert.Equal(RarityTier.Common, ExoRarity.Of("Stratum Tectonicas", null));
        Assert.Equal(RarityTier.Common, ExoRarity.Of("stratum_stratum_tectonicas", null));
        Assert.NotNull(ExoRarity.Of("Fonticulua Fluctus", Sol));
        Assert.Null(ExoRarity.Of("Not a plant", Sol));
        Assert.Equal("L", ExoRarity.Letter(RarityTier.Legendary));
        Assert.Equal("U", ExoRarity.Letter(RarityTier.Uncommon));
    }

    [Fact]
    public void Uses_the_regions_tier_where_the_species_grows_there()
    {
        var db = ExoDb.Instance;
        var region = db.RegionIndex(0, 0)!.Value;
        Assert.Equal("Inner Orion Spur", ExoRarity.Region(Sol));
        // Some species are rarer (or commoner) in a region than galaxy-wide; the region wins when it has one.
        var differs = db.RegionRarity[region].First(kv => db.Rarity.TryGetValue(kv.Key, out var g) && g != kv.Value);
        Assert.Equal(ExoRarity.Parse(differs.Value), ExoRarity.Of(differs.Key, Sol));
    }

    [Fact]
    public void Knows_which_species_are_in_your_codex_per_region()
    {
        var t = new ExobiologyTracker();
        using var doc = JsonDocument.Parse("""{"event":"CodexEntry","EntryID":2420404,"Name":"$Codex_Ent_Stratum_07_K_Name;","Name_Localised":"Stratum Tectonicas - Lime","SubCategory_Localised":"Organic structures","Category_Localised":"Biological and Geological","Region_Localised":"Inner Orion Spur","System":"Sol","SystemAddress":10,"IsNewEntry":true}""");
        t.Observe("CodexEntry", DateTimeOffset.UnixEpoch, doc.RootElement);
        Assert.True(t.InCodex("Stratum Tectonicas", "Inner Orion Spur"));
        Assert.False(t.InCodex("Stratum Tectonicas", "Norma Arm"));
        Assert.False(t.InCodex("Bacterium Aurasus", "Inner Orion Spur"));
    }
}
