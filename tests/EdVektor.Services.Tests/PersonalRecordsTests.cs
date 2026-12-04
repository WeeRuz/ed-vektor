using System.Text.Json;
using EdVektor.Services.Accolades;

namespace EdVektor.Services.Tests;

public class PersonalRecordsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 18, 0, 0, TimeSpan.Zero);
    private int _minute;

    private void Feed(PersonalRecords r, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        r.Observe(e.GetProperty("event").GetString()!, T0.AddMinutes(_minute++), e);
    }

    private void Jump(PersonalRecords r, string system, long address, double dist, double x = 0, double fuel = 20) =>
        Feed(r, $$"""{ "event":"FSDJump", "StarSystem":"{{system}}", "SystemAddress":{{address}}, "StarPos":[{{x}},0,0], "JumpDist":{{dist}}, "FuelLevel":{{fuel}} }""");

    private void Planet(PersonalRecords r, string system, long address, int id, string name, string cls, double radiusKm,
        string parents = """[{"Star":0}]""", bool discovered = true, string extra = "") =>
        Feed(r, $$"""
            { "event":"Scan", "ScanType":"Detailed", "StarSystem":"{{system}}", "SystemAddress":{{address}}, "BodyID":{{id}}, "BodyName":"{{name}}",
              "Parents":{{parents}}, "PlanetClass":"{{cls}}", "Radius":{{radiusKm * 1000}}, "MassEM":1.0, "SurfaceGravity":9.81,
              "SurfaceTemperature":300, "WasDiscovered":{{(discovered ? "true" : "false")}}, "WasMapped":false {{extra}} }
            """);

    [Fact]
    public void The_first_of_a_class_is_quiet_and_beating_it_is_an_accolade()
    {
        var r = new PersonalRecords();
        Jump(r, "A", 1, 10);
        Planet(r, "A", 1, 1, "A 1", "Icy body", 2000);
        Assert.DoesNotContain(r.TakeNews(), a => a.Kind == AccoladeKind.Record && a.Key.StartsWith("record:Icy body:Largest"));
        Jump(r, "B", 2, 10);
        Planet(r, "B", 2, 1, "B 1", "Icy body", 4212);
        var news = r.TakeNews();
        var a = Assert.Single(news, a => a.Key == "record:Icy body:Largest");
        Assert.Equal("Largest icy body", a.Title);
        Assert.Equal("4,212 km", a.Value);
        Assert.Equal("was 2,000 km", a.Was);
        Assert.Equal("B 1", a.Detail);
        Assert.Equal("B 1", r.Best[("Icy body", BodyStat.Largest)].Body);
    }

    [Fact]
    public void A_rescan_of_the_holder_is_no_news()
    {
        var r = new PersonalRecords();
        Jump(r, "A", 1, 10);
        Planet(r, "A", 1, 1, "A 1", "Rocky body", 2000);
        Planet(r, "A", 1, 1, "A 1", "Rocky body", 2000);
        Assert.Equal(1, r.Totals.BodiesScanned);
        Assert.DoesNotContain(r.TakeNews(), a => a.Kind == AccoladeKind.Record);
    }

    [Fact]
    public void Rare_finds_are_made_once()
    {
        var r = new PersonalRecords();
        Jump(r, "A", 1, 10);
        Planet(r, "A", 1, 1, "A 1", "Rocky body", 3000);
        Planet(r, "A", 1, 2, "A 1 a", "Icy body", 500, """[{"Planet":1},{"Star":0}]""");
        Planet(r, "A", 1, 3, "A 1 a a", "Icy body", 100, """[{"Planet":2},{"Planet":1},{"Star":0}]""");
        var news = r.TakeNews();
        var find = Assert.Single(news, a => a.Kind == AccoladeKind.Find);
        Assert.Equal("A moon of a moon", find.Title);
        Assert.Equal(AccoladePoints.Find, find.Points);
        Assert.True(r.Found.ContainsKey(RareFind.MoonOfMoon));
        Planet(r, "A", 1, 4, "A 1 a a a", "Icy body", 50, """[{"Planet":3},{"Planet":2},{"Star":0}]""");
        Assert.DoesNotContain(r.TakeNews(), a => a.Kind == AccoladeKind.Find);
    }

    [Fact]
    public void An_earth_like_world_nobody_found_is_a_find_and_a_milestone()
    {
        var r = new PersonalRecords();
        Jump(r, "A", 1, 10);
        Planet(r, "A", 1, 1, "A 1", "Earthlike body", 6000, discovered: false);
        var news = r.TakeNews();
        Assert.Contains(news, a => a.Key == "find:FirstDiscoveredElw");
        var m = Assert.Single(news, a => a.Key == "milestone:earth_likes:1");
        Assert.Equal("First Earth-like world", m.Title);
        Assert.Equal(1, m.Tier);
        Assert.Equal(1, r.Totals.FirstDiscoveries);
    }

    [Fact]
    public void Jumps_reach_milestones_and_boosts_count_apart()
    {
        var r = new PersonalRecords();
        for (var i = 0; i < 100; i++) Jump(r, "S" + i, i + 1, 40, x: i * 40);
        var news = r.TakeNews();
        Assert.Contains(news, a => a.Key == "milestone:jumps:1");
        Assert.Contains(news, a => a.Key == "milestone:light_years:1");
        Assert.Equal(100, r.Totals.Jumps);
        // Farther from Sol each jump, but only each new 1,000 ly is news.
        Assert.Equal(3, news.Count(a => a.Key == "feat:FarthestFromSol"));

        Feed(r, """{ "event":"JetConeBoost", "BoostValue":4.0 }""");
        Jump(r, "N", 999, 160);
        Assert.Equal(1, r.Totals.NeutronBoosts);
        Assert.Equal(160, r.Feats[Feat.LongestNeutronJump].Value);
        Assert.Equal(40, r.Feats[Feat.LongestJump].Value);
    }

    [Fact]
    public void Scooping_and_low_fuel_are_feats()
    {
        var r = new PersonalRecords();
        Jump(r, "A", 1, 10, fuel: 8);
        Feed(r, """{ "event":"FuelScoop", "Scooped":5.5, "Total":13.5 }""");
        Feed(r, """{ "event":"FuelScoop", "Scooped":2.0, "Total":15.5 }""");
        Jump(r, "B", 2, 10, fuel: 3);
        Assert.Equal(7.5, r.Feats[Feat.BiggestScoop].Value);
        Assert.Equal("A", r.Feats[Feat.BiggestScoop].What);
        var low = Assert.Single(r.TakeNews(), a => a.Key == "feat:LowestFuel");
        Assert.Equal("3.00 t", low.Value);
    }

    [Fact]
    public void Species_and_sales_count()
    {
        var r = new PersonalRecords();
        Jump(r, "A", 1, 10);
        Planet(r, "A", 1, 5, "A 5", "Rocky body", 1500);
        Feed(r, """{ "event":"ScanOrganic", "ScanType":"Analyse", "Genus_Localised":"Stratum", "Species_Localised":"Stratum Tectonicas", "SystemAddress":1, "Body":5 }""");
        Feed(r, """{ "event":"SellOrganicData", "BioData":[ { "Value":19010800, "Bonus":0 } ] }""");
        Feed(r, """{ "event":"MultiSellExplorationData", "TotalEarnings":12000000 }""");
        Assert.Equal(1, r.Totals.SpeciesAnalysed);
        Assert.Equal(1, r.Totals.DistinctSpecies);
        Assert.Equal(19010800, r.Totals.BioSold);
        Assert.Equal(12000000, r.Totals.DataSold);
        Assert.Equal("Stratum Tectonicas on A 5", r.Feats[Feat.DearestSpecies].What);
        var news = r.TakeNews();
        Assert.Contains(news, a => a.Key == "milestone:species:1");
        Assert.Contains(news, a => a.Key == "milestone:data_sold:1");
        Assert.Contains(news, a => a.Key == "milestone:bio_sold:1");
    }

    [Fact]
    public void Score_and_level_add_up()
    {
        Assert.Equal(1, AccoladePoints.Level(0));
        Assert.Equal(2, AccoladePoints.Level(25));
        Assert.Equal(3, AccoladePoints.Level(100));
        Assert.Equal(10, AccoladePoints.Level(2025));
        Assert.Equal(160, AccoladePoints.Milestone(5));
        var r = new PersonalRecords();
        Jump(r, "A", 1, 10);
        Planet(r, "A", 1, 1, "A 1", "Earthlike body", 6000, discovered: false);
        Assert.Equal(r.TakeNews().Sum(a => a.Points), r.Score);
    }

    [Fact]
    public void Extremely_rare_finds_say_to_report_them()
    {
        var r = new PersonalRecords();
        Jump(r, "A", 1, 10);
        Planet(r, "A", 1, 1, "A 1", "Helium gas giant", 60000);
        Planet(r, "A", 1, 2, "A 2", "Helium rich gas giant", 60000);
        var news = r.TakeNews();
        var he = Assert.Single(news, a => a.Key == "find:HeliumGasGiant");
        Assert.Equal("EXTREMELY RARE FIND", he.Caption);
        Assert.Equal(AccoladePoints.ExtremelyRareFind, he.Points);
        Assert.Contains("explorer groups", he.Was);
        var rich = Assert.Single(news, a => a.Key == "find:HeliumRichGasGiant");
        Assert.Equal("RARE FIND", rich.Caption);
        Assert.Equal(Rarity.ExtremelyRare, RecordKinds.RarityOf("Helium gas giant"));
        Assert.Equal(Rarity.VeryCommon, RecordKinds.RarityOf("Icy body"));
    }

    [Fact]
    public void Landable_planets_with_rare_thin_atmospheres_are_finds()
    {
        var r = new PersonalRecords();
        Jump(r, "A", 1, 10);
        Planet(r, "A", 1, 1, "A 1", "Rocky body", 1500, extra: """, "Landable":true, "Atmosphere":"thin ammonia rich atmosphere", "AtmosphereType":"AmmoniaRich" """);
        Planet(r, "A", 1, 2, "A 2", "Rocky body", 1500, extra: """, "Landable":false, "Atmosphere":"thin oxygen atmosphere", "AtmosphereType":"Oxygen" """);
        var news = r.TakeNews();
        Assert.Contains(news, a => a.Key == "find:LandableAmmoniaRichAtmosphere" && a.Tier == 1);
        Assert.DoesNotContain(news, a => a.Key == "find:LandableOxygenAtmosphere");
    }

    [Fact]
    public void Nav_beacon_scans_do_not_count()
    {
        var r = new PersonalRecords();
        Jump(r, "A", 1, 10);
        Feed(r, """{ "event":"Scan", "ScanType":"NavBeaconDetail", "StarSystem":"A", "SystemAddress":1, "BodyID":1, "BodyName":"A 1", "PlanetClass":"Icy body", "Radius":1000000 }""");
        Assert.Equal(0, r.Totals.BodiesScanned);
        Assert.Empty(r.Best);
    }

    /// <summary>A whole journal folder, when RECORDS_JOURNALS names one (a local check against real journals).</summary>
    [Fact]
    public void A_real_journal_folder_reads_without_errors()
    {
        var dir = Environment.GetEnvironmentVariable("RECORDS_JOURNALS");
        if (dir is null || !Directory.Exists(dir)) return;
        var r = new PersonalRecords();
        foreach (var file in Directory.GetFiles(dir, "Journal.*.log").Order())
            foreach (var line in File.ReadLines(file))
            {
                if (line.Length == 0) continue;
                using var doc = JsonDocument.Parse(line);
                var e = doc.RootElement;
                var name = e.GetProperty("event").GetString()!;
                if (r.Wants(name)) r.Observe(name, e.GetProperty("timestamp").GetDateTimeOffset(), e);
            }
        var news = r.TakeNews();
        Console.WriteLine($"jumps {r.Totals.Jumps} bodies {r.Totals.BodiesScanned} records {r.Best.Count} beaten {r.RecordsBeaten} finds {r.Found.Count} score {r.Score} level {r.Level} accolades {r.Earned}");
        foreach (var a in news.TakeLast(25)) Console.WriteLine($"{a.Time:yyyy-MM-dd} {a.Caption} {a.Title} | {a.Detail} | {a.Value} {a.Was} +{a.Points}");
        Assert.True(r.Totals.Jumps > 0);
    }
}
