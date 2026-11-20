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
    public void First_footfall_samples_count_five_times()
    {
        var t = new CommanderTracker();
        Feed(t,
            """{"event":"Scan","BodyName":"D 1","StarSystem":"D","SystemAddress":77,"BodyID":5,"PlanetClass":"Rocky body","MassEM":0.2,"WasDiscovered":true,"WasMapped":true,"WasFootfalled":false}""",
            """{"event":"Scan","BodyName":"D 2","StarSystem":"D","SystemAddress":77,"BodyID":6,"PlanetClass":"Rocky body","MassEM":0.2,"WasDiscovered":true,"WasMapped":true,"WasFootfalled":true}""",
            """{"event":"ScanOrganic","ScanType":"Analyse","SystemAddress":77,"Body":5,"Species_Localised":"Bacterium Vesicula"}""",
            """{"event":"ScanOrganic","ScanType":"Analyse","SystemAddress":77,"Body":6,"Species_Localised":"Bacterium Vesicula"}""",
            """{"event":"ScanOrganic","ScanType":"Analyse","SystemAddress":99,"Body":1,"Species_Localised":"Bacterium Vesicula"}""");
        var s = t.Snapshot;
        Assert.Equal(3, s.ExobiologySamples);
        Assert.Equal(1, s.ExobiologyFirstFootfall);
        Assert.Equal(5_000_000 + 1_000_000 + 1_000_000, s.ExobiologyValue);
    }

    [Fact]
    public void Counts_first_discoveries_and_first_maps()
    {
        var t = new CommanderTracker();
        Feed(t,
            """{"event":"Scan","BodyName":"E 1","StarSystem":"E","PlanetClass":"Water world","MassEM":0.5,"WasDiscovered":false,"WasMapped":false}""",
            """{"event":"Scan","BodyName":"E 2","StarSystem":"E","PlanetClass":"Water world","MassEM":0.5,"WasDiscovered":true,"WasMapped":false}""",
            """{"event":"Scan","BodyName":"E 3","StarSystem":"E","PlanetClass":"Water world","MassEM":0.5,"WasDiscovered":true,"WasMapped":true}""",
            """{"event":"SAAScanComplete","BodyName":"E 2","ProbesUsed":9,"EfficiencyTarget":6}""",
            """{"event":"SAAScanComplete","BodyName":"E 3","ProbesUsed":9,"EfficiencyTarget":6}""");
        var s = t.Snapshot;
        Assert.Equal(1, s.CartographicFirstDiscovered);
        Assert.Equal(1, s.CartographicFirstMapped);
        // First mapped pays more than mapping a body someone else mapped.
        Assert.True(ExplorationValue.Planet("Water world", false, 0.5, false, true, true, false)
                    > ExplorationValue.Planet("Water world", false, 0.5, false, true, false, false) * 2);
    }

    [Fact]
    public void Undiscovered_body_mapped_before_its_scan_counts_as_first_mapped()
    {
        // The game writes WasMapped true in a Scan that follows your own mapping.
        var t = new CommanderTracker();
        Feed(t,
            """{"event":"SAAScanComplete","BodyName":"F 1","ProbesUsed":5,"EfficiencyTarget":6}""",
            """{"event":"Scan","BodyName":"F 1","StarSystem":"F","PlanetClass":"Rocky body","MassEM":0.3,"WasDiscovered":false,"WasMapped":true}""");
        Assert.Equal(1, t.Snapshot.CartographicFirstMapped);
    }

    [Fact]
    public void Fully_scanned_system_adds_1000_per_body_until_sold()
    {
        var t = new CommanderTracker();
        Feed(t, """{"event":"Scan","BodyName":"G 1","StarSystem":"G","PlanetClass":"Icy body","MassEM":0.1,"WasDiscovered":true,"WasMapped":true}""");
        var before = t.Snapshot.CartographicValue;
        Feed(t, """{"event":"FSSAllBodiesFound","SystemName":"G","Count":7}""");
        Assert.Equal(before + 7000, t.Snapshot.CartographicValue);
        Feed(t, """{"event":"MultiSellExplorationData","Discovered":[{"SystemName":"G","NumBodies":1}],"TotalEarnings":1}""");
        Assert.Equal(0, t.Snapshot.CartographicValue);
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
