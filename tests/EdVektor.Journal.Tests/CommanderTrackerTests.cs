using System.Text.Json;

namespace EdVektor.Journal.Tests;

public class CommanderTrackerTests
{
    private static void Feed(CommanderTracker t, params string[] lines)
    {
        foreach (var line in lines)
        {
            using var doc = JsonDocument.Parse(line);
            var name = doc.RootElement.GetProperty("event").GetString()!;
            if (t.Wants(name)) t.Observe(name, DateTimeOffset.UtcNow, doc.RootElement);
        }
    }

    [Fact]
    public void Credits_start_at_LoadGame_and_follow_trades()
    {
        var t = new CommanderTracker();
        Feed(t,
            """{"event":"LoadGame","Commander":"Ruz","Credits":1000000}""",
            """{"event":"MarketBuy","TotalCost":250000}""",
            """{"event":"MarketSell","TotalSale":400000}""",
            """{"event":"RefuelAll","Cost":1200}""");
        Assert.Equal(1_148_800, t.Snapshot.Credits);
        Assert.Equal("Ruz", t.Snapshot.Commander);

        t.ApplyBalance(5);
        Assert.Equal(5, t.Snapshot.Credits);
    }

    [Fact]
    public void Credits_unknown_before_LoadGame()
    {
        var t = new CommanderTracker();
        Feed(t, """{"event":"MarketSell","TotalSale":400000}""");
        Assert.Null(t.Snapshot.Credits);
    }

    [Fact]
    public void Unsold_cartographic_data_adds_up_and_clears_when_sold()
    {
        var t = new CommanderTracker();
        Feed(t,
            """{"event":"FSDJump","StarSystem":"A"}""",
            """{"event":"Scan","ScanType":"AutoScan","BodyName":"A","StarSystem":"A","StarType":"K","StellarMass":0.8,"WasDiscovered":true,"WasMapped":false}""",
            """{"event":"Scan","ScanType":"Detailed","BodyName":"A 1","StarSystem":"A","PlanetClass":"Earthlike body","MassEM":1.0,"TerraformState":"","WasDiscovered":true,"WasMapped":true}""",
            """{"event":"Scan","ScanType":"Detailed","BodyName":"A 1","StarSystem":"A","PlanetClass":"Earthlike body","MassEM":1.0,"TerraformState":"","WasDiscovered":true,"WasMapped":true}""",
            """{"event":"FSDJump","StarSystem":"B"}""",
            """{"event":"Scan","ScanType":"Detailed","BodyName":"B 2","PlanetClass":"Icy body","MassEM":0.1,"WasDiscovered":true,"WasMapped":true}""",
            """{"event":"Scan","ScanType":"NavBeaconDetail","BodyName":"B 3","PlanetClass":"Icy body","MassEM":0.1}""");

        var s = t.Snapshot;
        Assert.Equal(3, s.CartographicBodies);
        Assert.Equal(2, s.CartographicSystems);
        var expected = ExplorationValue.Star("K", 0.8, false)
            + ExplorationValue.Planet("Earthlike body", false, 1.0, false, false, false, false)
            + ExplorationValue.Planet("Icy body", false, 0.1, false, false, false, false);
        Assert.Equal(expected, s.CartographicValue);

        Feed(t, """{"event":"SellExplorationData","Systems":["A"],"TotalEarnings":1000}""");
        Assert.Equal(1, t.Snapshot.CartographicBodies);

        Feed(t, """{"event":"MultiSellExplorationData","Discovered":[{"SystemName":"B","NumBodies":1}],"TotalEarnings":10}""");
        Assert.Equal(0, t.Snapshot.CartographicValue);
    }

    [Fact]
    public void Mapping_raises_the_value()
    {
        var t = new CommanderTracker();
        Feed(t, """{"event":"Scan","BodyName":"C 1","StarSystem":"C","PlanetClass":"Water world","MassEM":0.5,"WasDiscovered":true,"WasMapped":true}""");
        var before = t.Snapshot.CartographicValue;
        Feed(t, """{"event":"SAAScanComplete","BodyName":"C 1","ProbesUsed":4,"EfficiencyTarget":6}""");
        Assert.True(t.Snapshot.CartographicValue > before * 3);
    }

    [Fact]
    public void Exobiology_counts_analysed_samples_until_sold_or_died()
    {
        var t = new CommanderTracker();
        Feed(t,
            """{"event":"ScanOrganic","ScanType":"Log","Species_Localised":"Stratum Tectonicas"}""",
            """{"event":"ScanOrganic","ScanType":"Analyse","Species_Localised":"Stratum Tectonicas"}""",
            """{"event":"ScanOrganic","ScanType":"Analyse","Species_Localised":"Bacterium Vesicula"}""");
        Assert.Equal(2, t.Snapshot.ExobiologySamples);
        Assert.Equal(20_010_800, t.Snapshot.ExobiologyValue);

        Feed(t, """{"event":"Died"}""");
        Assert.Equal(0, t.Snapshot.ExobiologySamples);

        Feed(t, """{"event":"ScanOrganic","ScanType":"Analyse","Species_Localised":"Tussock Virgam"}""",
                """{"event":"SellOrganicData","BioData":[]}""");
        Assert.Equal(0, t.Snapshot.ExobiologyValue);
    }

    [Fact]
    public void Reader_feeds_the_observer()
    {
        using var dir = new TempFolder();
        File.WriteAllText(dir.File("Journal.2026-11-20T170000.01.log"),
            """{ "timestamp":"2026-11-20T17:00:00Z", "event":"LoadGame", "Commander":"Ruz", "Credits":42 }""" + "\n" +
            """{ "timestamp":"2026-11-20T17:00:01Z", "event":"Music", "MusicTrack":"x" }""" + "\n");
        var tracker = new CommanderTracker();
        var entries = new JournalReader(dir.Path) { Observer = tracker }.ReadNew();
        Assert.Equal(2, entries.Count);
        Assert.Equal(42, tracker.Snapshot.Credits);
    }
}

public class ExplorationValueTests
{
    [Fact]
    public void Earthlike_first_discovered_and_mapped_is_worth_millions()
    {
        var v = ExplorationValue.Planet("Earthlike body", false, 1.0, true, true, true, true);
        Assert.InRange(v, 3_500_000, 5_500_000);
    }

    [Fact]
    public void Small_icy_body_has_the_minimum()
    {
        Assert.Equal(500, ExplorationValue.Planet("Icy body", false, 0.01, false, false, false, false));
    }

    [Fact]
    public void Neutron_stars_are_worth_more_than_main_sequence()
    {
        Assert.True(ExplorationValue.Star("N", 1.2, false) > ExplorationValue.Star("K", 1.2, false) * 10);
    }
}
