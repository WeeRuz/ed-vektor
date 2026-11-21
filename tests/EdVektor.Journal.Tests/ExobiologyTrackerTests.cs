using System.Text.Json;

namespace EdVektor.Journal.Tests;

public class ExobiologyTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private static void Feed(ExobiologyTracker t, params string[] lines)
    {
        var i = 0;
        foreach (var line in lines)
        {
            using var doc = JsonDocument.Parse(line);
            var name = doc.RootElement.GetProperty("event").GetString()!;
            if (ExobiologyTracker.Events.Contains(name)) t.Observe(name, T0.AddMinutes(i++), doc.RootElement);
        }
    }

    private const string Jump = """{"event":"FSDJump","StarSystem":"Bleia AB-C d1","SystemAddress":10}""";
    private const string ScanUnlanded = """{"event":"Scan","BodyName":"Bleia AB-C d1 3 a","BodyID":5,"SystemAddress":10,"PlanetClass":"Rocky body","WasFootfalled":false}""";
    private const string Analyse = """{"event":"ScanOrganic","ScanType":"Analyse","Genus_Localised":"Stratum","Species_Localised":"Stratum Tectonicas","Variant_Localised":"Stratum Tectonicas - Lime","SystemAddress":10,"Body":5}""";

    [Fact]
    public void Analysed_species_get_system_body_colour_and_first_footfall()
    {
        var t = new ExobiologyTracker();
        Feed(t, Jump, ScanUnlanded, Analyse,
            """{"event":"ScanOrganic","ScanType":"Sample","Species_Localised":"Bacterium Acies","SystemAddress":10,"Body":5}""");

        var r = Assert.Single(t.Analysed);
        Assert.Equal("Stratum", r.Genus);
        Assert.Equal("Lime", r.Colour);
        Assert.Equal("Bleia AB-C d1", r.System);
        Assert.Equal("Bleia AB-C d1 3 a", r.Body);
        Assert.True(r.FirstFootfall);
        Assert.Equal(19_010_800L * 5, r.Payout);
        Assert.Equal(BioStatus.Unsold, r.Status);
    }

    [Fact]
    public void A_sale_marks_the_matching_species_sold_with_what_was_paid()
    {
        var t = new ExobiologyTracker();
        Feed(t, Jump, ScanUnlanded, Analyse,
            """{"event":"SellOrganicData","BioData":[{"Genus_Localised":"Stratum","Species_Localised":"Stratum Tectonicas","Variant_Localised":"Stratum Tectonicas - Lime","Value":19010800,"Bonus":76043200},{"Genus_Localised":"Tussock","Species_Localised":"Tussock Ventusa","Value":3227700,"Bonus":0}]}""");

        var r = Assert.Single(t.Analysed);
        Assert.Equal(BioStatus.Sold, r.Status);
        Assert.Equal(19_010_800L + 76_043_200, r.Payout);
        Assert.Equal(2, t.Sales.Count); // the Tussock was analysed before the journal began
    }

    [Fact]
    public void Dying_loses_what_is_unsold()
    {
        var t = new ExobiologyTracker();
        Feed(t, Jump, Analyse, """{"event":"Died"}""");
        Assert.Equal(BioStatus.Lost, Assert.Single(t.Analysed).Status);
        Assert.False(t.Analysed[0].FirstFootfall); // no Scan of the body: no bonus counted
    }

    [Fact]
    public void Codex_entries_keep_whether_they_were_new()
    {
        var t = new ExobiologyTracker();
        Feed(t, Jump, ScanUnlanded,
            """{"event":"CodexEntry","EntryID":2370205,"Name":"$Codex_Ent_Fonticulus_02_G_Name;","Name_Localised":"Fonticulua Campestris - Teal","SubCategory":"$Codex_SubCategory_Organic_Structures;","SubCategory_Localised":"Organic structures","Category_Localised":"Biological and Geological","Region_Localised":"Inner Orion Spur","System":"Bleia AB-C d1","SystemAddress":10,"BodyID":5,"Latitude":-21.6,"Longitude":-146.7,"IsNewEntry":true,"VoucherAmount":50000}""",
            """{"event":"CodexEntry","EntryID":1100701,"Name_Localised":"M Type Star","SubCategory":"$Codex_SubCategory_Stars;","SubCategory_Localised":"Stars","Region_Localised":"Inner Orion Spur","System":"Bleia AB-C d1","SystemAddress":10,"BodyID":0}""");

        Assert.Equal(2, t.Codex.Count);
        Assert.True(t.Codex[0].IsNew);
        Assert.Equal("Bleia AB-C d1 3 a", t.Codex[0].Body);
        Assert.Equal(50000, t.Codex[0].Voucher);
        Assert.False(t.Codex[1].IsNew);
        Assert.Null(t.Codex[1].Body);
    }

    [Theory]
    [InlineData("Stratum Tectonicas", "Stratum")]
    [InlineData("Roseum Bioluminescent Anemone", "Anemone")]
    [InlineData("Bark Mound", "Bark Mound")]
    public void Genus_from_species(string species, string genus) => Assert.Equal(genus, ExobiologyValue.GenusOf(species));
}
