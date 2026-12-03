using System.Text.Json;

namespace EdVektor.Journal.Tests;

public class SystemScanTests
{
    private const string Sys = "Pro Aec WO-P c19-39";
    private const long Address = 10807647;

    private static bool Feed(SystemScanTracker t, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        return t.Observe(root.GetProperty("event").GetString()!, root.GetProperty("timestamp").GetDateTimeOffset(), root);
    }

    private static string Jump(string name = Sys, long address = Address, string ev = "FSDJump") =>
        $$"""{ "timestamp":"2026-10-27T21:21:42Z", "event":"{{ev}}", "StarSystem":"{{name}}", "SystemAddress":{{address}}, "StarPos":[1.5,-2,3] }""";

    private static string Star(int id, string name, string type, string parents = """[{"Null":0}]""", double ls = 0, bool discovered = true) =>
        $$"""{ "timestamp":"2026-10-27T21:22:00Z", "event":"Scan", "ScanType":"AutoScan", "BodyName":"{{name}}", "BodyID":{{id}}, "Parents":{{parents}}, "StarSystem":"{{Sys}}", "SystemAddress":{{Address}}, "DistanceFromArrivalLS":{{ls}}, "StarType":"{{type}}", "Subclass":2, "StellarMass":0.8, "Radius":600000000.0, "SurfaceTemperature":4765.0, "Luminosity":"Va", "WasDiscovered":{{(discovered ? "true" : "false")}}, "WasMapped":false }""";

    private static string Planet(int id, string name, string cls, string parents, double ls = 16, bool discovered = true, bool mapped = false,
        string terraform = "", bool landable = true) =>
        $$"""{ "timestamp":"2026-10-27T21:23:00Z", "event":"Scan", "ScanType":"Detailed", "BodyName":"{{name}}", "BodyID":{{id}}, "Parents":{{parents}}, "StarSystem":"{{Sys}}", "SystemAddress":{{Address}}, "DistanceFromArrivalLS":{{ls}}, "TidalLock":true, "TerraformState":"{{terraform}}", "PlanetClass":"{{cls}}", "Atmosphere":"thin sulphur dioxide atmosphere", "Volcanism":"", "MassEM":0.5, "Radius":3500000.0, "SurfaceGravity":5.88399, "SurfaceTemperature":250.0, "SurfacePressure":101325.0, "Landable":{{(landable ? "true" : "false")}}, "SemiMajorAxis":2997924580.0, "OrbitalPeriod":864000.0, "RotationPeriod":-86400.0, "Rings":[ { "Name":"{{name}} A Ring", "RingClass":"eRingClass_Icy", "MassMT":1, "InnerRad":1.0e7, "OuterRad":2.0e7 } ], "WasDiscovered":{{(discovered ? "true" : "false")}}, "WasMapped":{{(mapped ? "true" : "false")}}, "WasFootfalled":false }""";

    [Fact]
    public void Arrival_starts_a_new_system_and_loading_the_game_keeps_it()
    {
        var t = new SystemScanTracker();
        Assert.Null(t.Current);
        Assert.True(Feed(t, Jump()));
        Assert.Equal(Sys, t.Current!.Name);
        Assert.Equal(Address, t.Current.Address);
        Assert.Equal((1.5, -2.0, 3.0), t.Current.Position);

        Feed(t, Star(3, Sys + " A", "K"));
        Assert.False(Feed(t, Jump(ev: "Location")));
        Assert.Single(t.Current.Bodies);

        Assert.True(Feed(t, Jump("Somewhere Else", 42)));
        Assert.Empty(t.Current.Bodies);
    }

    [Fact]
    public void Counts_bodies_from_the_discovery_scan()
    {
        var t = new SystemScanTracker();
        Feed(t, Jump());
        Feed(t, $$"""{ "timestamp":"2026-10-27T21:22:00Z", "event":"FSSDiscoveryScan", "Progress":0.3, "BodyCount":40, "NonBodyCount":6, "SystemName":"{{Sys}}", "SystemAddress":{{Address}} }""");
        Assert.Equal(40, t.Current!.BodyCount);
        Assert.Equal(6, t.Current.NonBodyCount);
        Assert.Equal(0.3, t.Current.HonkProgress);
        Assert.False(t.Current.AllBodiesFound);
        Feed(t, $$"""{ "timestamp":"2026-10-27T21:30:00Z", "event":"FSSAllBodiesFound", "SystemName":"{{Sys}}", "SystemAddress":{{Address}}, "Count":40 }""");
        Assert.True(t.Current.AllBodiesFound);
    }

    [Fact]
    public void Reads_a_planet_scan()
    {
        var t = new SystemScanTracker();
        Feed(t, Jump());
        Feed(t, Planet(9, Sys + " AB 3", "High metal content body", """[{"Null":2},{"Null":1},{"Null":0}]""", terraform: "Terraformable", discovered: false));
        var b = t.Current!.Bodies[9];
        Assert.True(b.IsScanned);
        Assert.True(b.IsPlanet);
        Assert.Equal(0.6, b.Gravity!.Value, 3);
        Assert.Equal(3500, b.RadiusKm);
        Assert.Equal(1.0, b.PressureAtm!.Value, 6);
        Assert.Equal(10, b.SemiMajorAxisLs!.Value, 6);
        Assert.Equal(10, b.OrbitalPeriodDays!.Value, 6);
        Assert.True(b.TidalLock);
        Assert.True(b.Terraformable);
        Assert.True(b.FirstDiscovery);
        Assert.Equal(false, b.WasFootfalled);
        Assert.Equal([("Null", 2), ("Null", 1), ("Null", 0)], b.Parents);
        var ring = Assert.Single(b.Rings);
        Assert.Equal("Icy", ring.Class);
        Assert.False(ring.IsBelt);
        Assert.Equal(20000, ring.OuterKm);
        Assert.True(b.MappedValue > b.Value);
    }

    [Fact]
    public void Keeps_what_the_first_scan_said_about_discovery()
    {
        var t = new SystemScanTracker();
        Feed(t, Jump());
        Feed(t, Planet(7, Sys + " AB 1", "Metal rich body", """[{"Null":2}]""", discovered: false, mapped: false));
        // After mapping, the game writes the scan again and already counts you.
        Feed(t, Planet(7, Sys + " AB 1", "Metal rich body", """[{"Null":2}]""", discovered: true, mapped: true));
        var b = t.Current!.Bodies[7];
        Assert.True(b.FirstDiscovery);
        Assert.True(b.FirstMapping);
    }

    [Fact]
    public void Mapping_raises_the_value()
    {
        var t = new SystemScanTracker();
        Feed(t, Jump());
        Feed(t, Planet(7, Sys + " AB 1", "Metal rich body", """[{"Null":2}]"""));
        var before = t.Current!.Bodies[7].Value;
        var promised = t.Current.Bodies[7].MappedValue;
        Feed(t, $$"""{ "timestamp":"2026-10-27T21:40:00Z", "event":"SAAScanComplete", "BodyName":"{{Sys}} AB 1", "SystemAddress":{{Address}}, "BodyID":7, "ProbesUsed":4, "EfficiencyTarget":6 }""");
        var b = t.Current.Bodies[7];
        Assert.True(b.Mapped);
        Assert.True(b.MappedEfficiently);
        Assert.True(b.Value > before);
        Assert.Equal(promised, b.Value);
    }

    [Fact]
    public void Signals_before_the_scan_make_a_stub_and_genera_come_with_mapping()
    {
        var t = new SystemScanTracker();
        Feed(t, Jump());
        Feed(t, $$"""{ "timestamp":"2026-10-27T21:24:00Z", "event":"FSSBodySignals", "BodyName":"{{Sys}} AB 3", "BodyID":9, "SystemAddress":{{Address}}, "Signals":[ { "Type":"$SAA_SignalType_Biological;", "Type_Localised":"Biological", "Count":3 }, { "Type":"$SAA_SignalType_Geological;", "Type_Localised":"Geological", "Count":2 } ] }""");
        var b = t.Current!.Bodies[9];
        Assert.False(b.IsScanned);
        Assert.Equal(3, b.BioSignals);
        Assert.Equal(2, b.GeoSignals);
        Assert.Equal(0, t.Current.ScannedCount);

        Feed(t, Planet(9, Sys + " AB 3", "High metal content body", """[{"Null":2}]"""));
        Assert.True(b.IsScanned);
        Assert.Equal(3, b.BioSignals);

        Feed(t, $$"""{ "timestamp":"2026-10-27T21:40:00Z", "event":"SAASignalsFound", "BodyName":"{{Sys}} AB 3", "SystemAddress":{{Address}}, "BodyID":9, "Signals":[ { "Type":"$SAA_SignalType_Biological;", "Type_Localised":"Biological", "Count":3 } ], "Genuses":[ { "Genus":"$Codex_Ent_Bacterial_Genus_Name;", "Genus_Localised":"Bacterium" }, { "Genus":"$Codex_Ent_Stratum_Genus_Name;", "Genus_Localised":"Stratum" } ] }""");
        Assert.Equal(["Bacterium", "Stratum"], b.Genuses);
        // The mapping scan lists only what it saw; geology from the FSS is replaced.
        Assert.Equal(0, b.GeoSignals);
    }

    [Fact]
    public void Follows_organic_samples()
    {
        var t = new SystemScanTracker();
        Feed(t, Jump());
        Feed(t, Planet(9, Sys + " AB 3", "High metal content body", """[{"Null":2}]"""));
        string Organic(string type) =>
            $$"""{ "timestamp":"2026-10-27T21:50:00Z", "event":"ScanOrganic", "ScanType":"{{type}}", "Genus":"$Codex_Ent_Bacterial_Genus_Name;", "Genus_Localised":"Bacterium", "Species":"$Codex_Ent_Bacterial_04_Name;", "Species_Localised":"Bacterium Acies", "SystemAddress":{{Address}}, "Body":9 }""";
        Feed(t, Organic("Log"));
        Assert.Equal(1, t.Current!.Bodies[9].Organics["Bacterium Acies"].Stage);
        Feed(t, Organic("Sample"));
        Feed(t, Organic("Sample"));
        Assert.Equal(2, t.Current.Bodies[9].Organics["Bacterium Acies"].Stage);
        Feed(t, Organic("Analyse"));
        Assert.Equal(3, t.Current.Bodies[9].Organics["Bacterium Acies"].Stage);
    }

    [Fact]
    public void History_keeps_every_system_and_what_became_of_its_data()
    {
        var t = new SystemScanTracker { Known = [] };
        Feed(t, Jump());
        Feed(t, Star(1, Sys + " A", "K"));
        Assert.Equal(DataStatus.Unsold, t.Current!.Status);

        // Somewhere else, then back: the first system keeps its scans.
        Feed(t, Jump("Elsewhere", 99));
        Feed(t, """{ "timestamp":"2026-10-27T23:00:00Z", "event":"Scan", "ScanType":"AutoScan", "BodyName":"Elsewhere", "BodyID":0, "StarSystem":"Elsewhere", "SystemAddress":99, "DistanceFromArrivalLS":0, "StarType":"M", "StellarMass":0.4, "Radius":300000000.0, "WasDiscovered":true, "WasMapped":false }""");
        Feed(t, Jump());
        Assert.Single(t.Current.Bodies);
        Assert.Equal(2, t.Known.Count);

        // Selling one system's data, then dying with the other unsold.
        Feed(t, $$"""{ "timestamp":"2026-10-28T10:00:00Z", "event":"SellExplorationData", "Systems":[ "{{Sys}}" ], "Discovered":[], "BaseValue":1000, "Bonus":0, "TotalEarnings":1000 }""");
        Assert.Equal(DataStatus.Sold, t.Known[Address].Status);
        Assert.Equal(DataStatus.Unsold, t.Known[99].Status);
        Feed(t, """{ "timestamp":"2026-10-28T11:00:00Z", "event":"Died" }""");
        Assert.Equal(DataStatus.Lost, t.Known[99].Status);
        Assert.Equal(DataStatus.Sold, t.Known[Address].Status);

        // The multi-sell lists systems by name.
        Feed(t, Jump("Elsewhere", 99));
        Feed(t, """{ "timestamp":"2026-10-28T12:00:00Z", "event":"Scan", "ScanType":"Detailed", "BodyName":"Elsewhere 1", "BodyID":1, "StarSystem":"Elsewhere", "SystemAddress":99, "DistanceFromArrivalLS":20, "PlanetClass":"Icy body", "MassEM":0.1, "WasDiscovered":true, "WasMapped":false }""");
        Assert.Equal(DataStatus.Unsold, t.Known[99].Status);
        Feed(t, """{ "timestamp":"2026-10-28T13:00:00Z", "event":"MultiSellExplorationData", "Discovered":[ { "SystemName":"Elsewhere", "NumBodies":2 } ], "BaseValue":500, "Bonus":0, "TotalEarnings":500 }""");
        Assert.Equal(DataStatus.Sold, t.Known[99].Status);
    }

    [Fact]
    public void Follows_the_ship_from_body_to_body()
    {
        var t = new SystemScanTracker();
        Feed(t, $$"""{ "timestamp":"2026-10-27T21:21:42Z", "event":"FSDJump", "StarSystem":"{{Sys}}", "SystemAddress":{{Address}}, "StarPos":[1,2,3], "Body":"{{Sys}} A", "BodyID":1, "BodyType":"Star" }""");
        Assert.Equal(1, t.Current!.ShipBodyId);
        Assert.True(Feed(t, $$"""{ "timestamp":"2026-10-27T21:30:00Z", "event":"SupercruiseExit", "StarSystem":"{{Sys}}", "SystemAddress":{{Address}}, "Body":"{{Sys}} AB 3", "BodyID":9, "BodyType":"Planet" }"""));
        Assert.Equal(9, t.Current.ShipBodyId);
        // A station is not drawn: the ship stays at the last body.
        Assert.False(Feed(t, $$"""{ "timestamp":"2026-10-27T21:40:00Z", "event":"SupercruiseExit", "StarSystem":"{{Sys}}", "SystemAddress":{{Address}}, "Body":"Some Port", "BodyID":40, "BodyType":"Station" }"""));
        Assert.Equal(9, t.Current.ShipBodyId);
        Feed(t, $$"""{ "timestamp":"2026-10-27T21:50:00Z", "event":"Touchdown", "SystemAddress":{{Address}}, "Body":"{{Sys}} AB 4", "BodyID":10, "Latitude":1, "Longitude":2 }""");
        Assert.Equal(10, t.Current.ShipBodyId);
        // Loading the game where you are moves it too.
        Assert.True(Feed(t, $$"""{ "timestamp":"2026-10-27T22:00:00Z", "event":"Location", "StarSystem":"{{Sys}}", "SystemAddress":{{Address}}, "StarPos":[1,2,3], "Body":"{{Sys}} A", "BodyID":1, "BodyType":"Star" }"""));
        Assert.Equal(1, t.Current.ShipBodyId);
    }

    [Fact]
    public void Total_value_adds_mapping_and_exobiology()
    {
        var t = new SystemScanTracker();
        Feed(t, Jump());
        Feed(t, Planet(9, Sys + " AB 3", "High metal content body", """[{"Null":2}]"""));
        var b = t.Current!.Bodies[9];
        // Not mapped yet: worth what it will be once mapped.
        Assert.Equal(b.MappedValue, b.TotalValue);
        Assert.Equal(0, b.BioValue);

        Feed(t, $$"""{ "timestamp":"2026-10-27T21:50:00Z", "event":"ScanOrganic", "ScanType":"Log", "Genus_Localised":"Bacterium", "Species_Localised":"Bacterium Acies", "SystemAddress":{{Address}}, "Body":9 }""");
        // Nobody had set foot there: the first footfall bonus, five times the base value.
        Assert.Equal(5 * 1_000_000, b.BioValue);
        b.BioEstimate = 2_000_000;
        Assert.Equal(b.MappedValue + 5_000_000 + 2_000_000, b.TotalValue);
    }

    [Fact]
    public void Leaves_out_events_of_another_system_and_keeps_signals_once()
    {
        var t = new SystemScanTracker();
        Feed(t, Jump());
        Assert.False(Feed(t, """{ "timestamp":"2026-10-27T21:22:00Z", "event":"FSSDiscoveryScan", "Progress":0.3, "BodyCount":9, "NonBodyCount":0, "SystemName":"Elsewhere", "SystemAddress":1 }"""));
        Assert.Null(t.Current!.BodyCount);

        var signal = $$"""{ "timestamp":"2026-10-27T21:22:00Z", "event":"FSSSignalDiscovered", "SystemAddress":{{Address}}, "SignalName":"FAKE CARRIER X9Z-12A", "SignalType":"FleetCarrier" }""";
        Assert.True(Feed(t, signal));
        Assert.False(Feed(t, signal));
        Assert.Equal("FleetCarrier", Assert.Single(t.Current.Signals).Type);
    }

    [Fact]
    public void Reads_the_details_of_space_signals_and_keeps_each_uss()
    {
        var t = new SystemScanTracker();
        Feed(t, Jump());
        string Uss(string time, string faction, double left) => $$"""{ "timestamp":"{{time}}", "event":"FSSSignalDiscovered", "SystemAddress":{{Address}}, "SignalName":"$USS_HighGradeEmissions;", "SignalName_Localised":"Unidentified signal source", "SignalType":"USS", "USSType":"$USS_Type_ValuableSalvage;", "USSType_Localised":"Encoded emissions", "SpawningState":"", "SpawningFaction":"{{faction}}", "ThreatLevel":2, "TimeRemaining":{{left}} }""";
        Assert.True(Feed(t, Uss("2026-10-27T21:22:00Z", "The Azure Dragons", 600)));
        // The same one, read again a minute later: it still runs out at the same time.
        Assert.False(Feed(t, Uss("2026-10-27T21:23:00Z", "The Azure Dragons", 540.5)));
        // Another of the same kind.
        Assert.True(Feed(t, Uss("2026-10-27T21:23:00Z", "Emperor's Will", 1200)));
        Assert.True(Feed(t, $$"""{ "timestamp":"2026-10-27T21:24:00Z", "event":"FSSSignalDiscovered", "SystemAddress":{{Address}}, "SignalName":"$Fixed_Event_Life_Cloud;", "SignalName_Localised":"Notable stellar phenomena", "SignalType":"Codex" }"""));

        var signals = t.Current!.Signals;
        Assert.Equal(3, signals.Count);
        var uss = signals[0];
        Assert.Equal(SignalCategory.Uss, uss.Category);
        Assert.Equal("Encoded emissions", uss.Detail);
        Assert.Equal(2, uss.ThreatLevel);
        Assert.Equal("The Azure Dragons", uss.Faction);
        Assert.Null(uss.State);
        Assert.Equal(DateTimeOffset.Parse("2026-10-27T21:32:00Z"), uss.ExpiresAt);
        Assert.True(uss.IsExpired(DateTimeOffset.Parse("2026-10-27T21:40:00Z")));
        Assert.Equal(SignalCategory.Phenomenon, signals[2].Category);
        Assert.Equal("Life cloud", signals[2].Detail);
    }

    [Theory]
    [InlineData("StationCoriolis", SignalCategory.Station)]
    [InlineData("Outpost", SignalCategory.Station)]
    [InlineData("StationMegaShip", SignalCategory.Megaship)]
    [InlineData("SquadronCarrier", SignalCategory.Carrier)]
    [InlineData("TouristBeacon", SignalCategory.TouristBeacon)]
    [InlineData("Combat", SignalCategory.ConflictZone)]
    [InlineData("Generic", SignalCategory.Other)]
    public void Files_signal_types_under_their_group(string type, SignalCategory category) =>
        Assert.Equal(category, SignalCategories.Of(type));

    [Fact]
    public void Sums_the_value_with_the_all_bodies_bonus()
    {
        var t = new SystemScanTracker();
        Feed(t, Jump());
        Feed(t, Star(3, Sys + " A", "K", discovered: false));
        Feed(t, $$"""{ "timestamp":"2026-10-27T21:30:00Z", "event":"FSSAllBodiesFound", "SystemName":"{{Sys}}", "SystemAddress":{{Address}}, "Count":1 }""");
        Assert.Equal(ExplorationValue.Star("K", 0.8, true) + 1000, t.Current!.Value);
    }

    [Theory]
    [InlineData("Pro Aec WO-P c19-39", "", null, "", true)]
    [InlineData("Pro Aec WO-P c19-39 A", "A", null, "", true)]
    [InlineData("Pro Aec WO-P c19-39 AB 3", "AB", 3, "", true)]
    [InlineData("Pro Aec WO-P c19-39 ABC 2 a", "ABC", 2, "a", true)]
    [InlineData("Pro Aec WO-P c19-39 7 b a", "", 7, "b a", true)]
    [InlineData("Pro Aec WO-P c19-39 C A Belt Cluster 1", "", null, "", false)]
    [InlineData("Earth", "", null, "", false)]
    public void Reads_where_a_body_is_from_its_name(string name, string stars, int? planet, string moons, bool parsed)
    {
        var d = Designation.Parse(Sys, name);
        Assert.Equal(parsed, d.Parsed);
        Assert.Equal(stars, d.Stars);
        Assert.Equal(planet, d.Planet);
        Assert.Equal(moons, string.Join(" ", d.Moons));
    }

    [Fact]
    public void Orders_bodies_as_the_system_map_does()
    {
        var t = new SystemScanTracker();
        Feed(t, Jump());
        var bary = """[{"Null":2},{"Null":1},{"Null":0}]""";
        Feed(t, Planet(11, Sys + " ABC 4", "Sudarsky class I gas giant", """[{"Null":1}]""", ls: 3294));
        Feed(t, Star(6, Sys + " D", "M", ls: 29026));
        Feed(t, Planet(10, Sys + " AB 3 a", "Rocky body", """[{"Planet":9}]""", ls: 34));
        Feed(t, Planet(9, Sys + " AB 3", "High metal content body", bary, ls: 34));
        Feed(t, Star(3, Sys + " A", "K"));
        Feed(t, Planet(19, Sys + " C 1", "High metal content body", """[{"Star":5}]""", ls: 866));
        Feed(t, Star(4, Sys + " B", "K", ls: 6));
        Feed(t, Planet(7, Sys + " AB 1", "Metal rich body", bary, ls: 16));
        Feed(t, Star(5, Sys + " C", "M", ls: 856));
        Feed(t, Planet(56, Sys + " D 1", "High metal content body", """[{"Star":6}]""", ls: 29075));

        var order = BodyOrder.Of(t.Current!);
        Assert.Equal(["A", "B", "AB 1", "AB 3", "AB 3 a", "C", "C 1", "ABC 4", "D", "D 1"],
            order.Select(o => o.Body.Name[(Sys.Length + 1)..]));
        Assert.Equal([0, 0, 1, 1, 2, 0, 1, 1, 0, 1], order.Select(o => o.Depth));
    }

    [Fact]
    public void Orbits_are_read_and_move_on_with_time()
    {
        var t = new SystemScanTracker();
        Feed(t, Jump());
        Feed(t, """{ "timestamp":"2026-10-27T21:23:00Z", "event":"Scan", "ScanType":"Detailed", "BodyName":"X 1", "BodyID":5, "Parents":[{"Star":1}], "StarSystem":"Pro Aec WO-P c19-39", "SystemAddress":10807647, "PlanetClass":"Icy body", "SemiMajorAxis":2997924580.0, "OrbitalPeriod":864000.0, "Eccentricity":0.1, "Periapsis":30.0, "AscendingNode":20.0, "MeanAnomaly":10.0 }""");
        Feed(t, """{ "timestamp":"2026-10-27T21:24:00Z", "event":"ScanBaryCentre", "StarSystem":"Pro Aec WO-P c19-39", "SystemAddress":10807647, "BodyID":2, "SemiMajorAxis":5.0e9, "Eccentricity":0.0, "OrbitalInclination":0.0, "Periapsis":0.0, "OrbitalPeriod":1.0e7, "AscendingNode":0.0, "MeanAnomaly":90.0 }""");

        var orbit = t.Current!.Bodies[5].Orbit!;
        Assert.Equal(10, orbit.SemiMajorAxisLs, 3);
        Assert.Equal(10, orbit.PeriodDays, 6);
        Assert.Equal(60, orbit.AngleAt(orbit.Epoch), 6);
        // A quarter of the period later it has gone a quarter round.
        Assert.Equal(150, orbit.AngleAt(orbit.Epoch.AddDays(2.5)), 6);
        Assert.Equal(90, t.Current.Barycentres[2].MeanAnomaly);
    }
}
