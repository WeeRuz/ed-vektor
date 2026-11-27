using System.Text.Json;

namespace EdVektor.Journal.Tests;

public class MiningTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private static bool Feed(MiningTracker t, string json, double minutes = 0, SurfacePosition? here = null)
    {
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        return t.Observe(e.GetProperty("event").GetString()!, T0.AddMinutes(minutes), e, here);
    }

    private const string Jump = """
        { "event":"FSDJump", "StarSystem":"Hip 21991", "SystemAddress":1000, "StarPos":[10.0, 0.0, 0.0] }
        """;

    private const string ToRing = """
        { "event":"SupercruiseExit", "StarSystem":"Hip 21991", "SystemAddress":1000, "Body":"Hip 21991 2 A Ring", "BodyID":5, "BodyType":"PlanetaryRing" }
        """;

    private static string Prospect(string content, double platinum, double remaining = 100, string? motherlode = null) => $$"""
        { "event":"ProspectedAsteroid", "Materials":[
            { "Name":"Platinum", "Proportion":{{platinum.ToString(System.Globalization.CultureInfo.InvariantCulture)}} },
            { "Name":"Bertrandite", "Proportion":8.5 },
            { "Name":"LowTemperatureDiamond", "Name_Localised":"Low Temperature Diamonds", "Proportion":3.25 } ],
          "Content":"$AsteroidMaterialContent_{{content}};", "Content_Localised":"Material Content: {{content}}",
          {{(motherlode is null ? "" : $"\"MotherlodeMaterial\":\"{motherlode}\", \"MotherlodeMaterial_Localised\":\"Void Opal\",")}}
          "Remaining":{{remaining.ToString(System.Globalization.CultureInfo.InvariantCulture)}} }
        """;

    private const string Refine = """{ "event":"MiningRefined", "Type":"$platinum_name;", "Type_Localised":"Platinum" }""";

    [Fact]
    public void A_session_counts_prospects_refined_tonnes_cores_and_limpets()
    {
        var t = new MiningTracker();
        Feed(t, Jump);
        Feed(t, ToRing);
        Feed(t, """{ "event":"LaunchDrone", "Type":"Prospector" }""", 1);
        Feed(t, Prospect("High", 32.5), 1.2);
        Feed(t, """{ "event":"LaunchDrone", "Type":"Collection" }""", 2);
        Feed(t, Prospect("Low", 5, 80), 5);
        Feed(t, Prospect("Medium", 12, 100, "Opal"), 7);
        Feed(t, """{ "event":"AsteroidCracked", "Body":"Hip 21991 2 A Ring" }""", 8);
        for (var i = 0; i < 30; i++) Feed(t, Refine, 10 + i);

        var s = t.Session!;
        Assert.Equal("Hip 21991", s.System);
        Assert.Equal("Hip 21991 2 A Ring", s.Body);
        Assert.Equal(3, s.Prospected);
        Assert.Equal(1, s.Count(ProspectContent.High));
        Assert.Equal(1, s.Count(ProspectContent.Medium));
        Assert.Equal(1, s.Count(ProspectContent.Low));
        Assert.Equal(30, s.Refined["platinum"]);
        Assert.Equal("Platinum", s.NameOf("platinum"));
        Assert.Equal(1, s.Cracked);
        Assert.Equal(1, s.Limpets["Prospector"]);
        Assert.Equal(1, s.Limpets["Collection"]);
        Assert.Equal(1, s.Motherlodes["Void Opal"]);
        Assert.Equal(32.5, s.Best["Platinum"]);
        Assert.Equal("Low Temperature Diamonds", s.Prospects[0].Materials[2].Name);
        Assert.Equal("platinum", s.Prospects[0].Materials[0].Symbol);
        Assert.Equal(TimeSpan.FromMinutes(38), s.Duration);
        Assert.Equal(30 / (38 / 60.0), s.TonsPerHour, 6);
        Assert.True(t.IsLive(T0.AddMinutes(60)));
        Assert.False(t.IsLive(T0.AddMinutes(39 + 60)));
    }

    [Fact]
    public void Jumping_or_docking_ends_the_session_and_keeps_it_in_the_history()
    {
        var t = new MiningTracker();
        Feed(t, Jump);
        Feed(t, ToRing);
        Feed(t, Prospect("High", 30), 1);
        Feed(t, Refine, 2);
        Feed(t, """{ "event":"Docked", "StationName":"Ore Hub", "StarSystem":"Hip 21991" }""", 30);
        Assert.Null(t.Session);
        Assert.Single(t.History);
        Feed(t, Jump, 40);
        Feed(t, Refine, 50);
        Feed(t, """{ "event":"FSDJump", "StarSystem":"Elsewhere", "SystemAddress":2000, "StarPos":[0,0,0] }""", 60);
        Assert.Equal(2, t.History.Count);
        Assert.Equal(["Elsewhere"], t.Positions.Keys.Where(k => k == "Elsewhere"));
        // Newest first.
        Assert.Equal(T0.AddMinutes(50), t.AllSessions().First().Start);
    }

    [Fact]
    public void Limpets_alone_are_no_session_and_an_hour_away_starts_a_new_one()
    {
        var t = new MiningTracker();
        Feed(t, Jump);
        Feed(t, """{ "event":"LaunchDrone", "Type":"Prospector" }""", 1);
        Feed(t, """{ "event":"Docked", "StationName":"Ore Hub" }""", 2);
        Assert.Empty(t.History);

        Feed(t, Jump, 3);
        Feed(t, Refine, 5);
        Feed(t, Refine, 5 + 61);
        Assert.Single(t.History);
        Assert.Equal(1, t.Session!.TotalRefined);
    }

    [Fact]
    public void Repair_limpets_count_only_inside_a_session()
    {
        var t = new MiningTracker();
        Feed(t, Jump);
        Assert.False(Feed(t, """{ "event":"LaunchDrone", "Type":"Repair" }"""));
        Assert.Null(t.Session);
        Feed(t, Prospect("Low", 2), 1);
        Feed(t, """{ "event":"LaunchDrone", "Type":"Repair" }""", 2);
        Assert.Equal(1, t.Session!.Limpets["Repair"]);
    }

    [Fact]
    public void Motherlodes_and_targets_give_notices_but_mined_asteroids_do_not()
    {
        var t = new MiningTracker { Targets = [new ProspectTarget("platinum", 25)] };
        Feed(t, Jump);
        Feed(t, ToRing);
        Feed(t, Prospect("High", 32), 1);
        Feed(t, Prospect("High", 40, 60), 2); // already mined
        Feed(t, Prospect("Low", 10), 3);
        Feed(t, Prospect("Medium", 5, 100, "Opal"), 4);
        var n = t.TakeNotices();
        Assert.Equal([MiningNoticeKind.Prospect, MiningNoticeKind.Motherlode], n.Select(x => x.Kind));
        Assert.Equal("Hip 21991 2 A Ring", n[0].Where);
        Assert.Equal("Void Opal", n[1].Prospect!.Motherlode);
        Assert.Empty(t.TakeNotices());
    }

    [Fact]
    public void A_full_hold_while_mining_is_told_once()
    {
        var t = new MiningTracker();
        Feed(t, """{ "event":"Loadout", "Ship":"python", "CargoCapacity":64 }""");
        Feed(t, Jump);
        Feed(t, """{ "event":"Cargo", "Vessel":"Ship", "Count":20 }""");
        Feed(t, Refine, 1);
        Feed(t, """{ "event":"Cargo", "Vessel":"Ship", "Count":64 }""", 2);
        Feed(t, """{ "event":"Cargo", "Vessel":"Ship", "Count":64 }""", 3);
        Feed(t, """{ "event":"Cargo", "Vessel":"SRV", "Count":2 }""", 3);
        var n = t.TakeNotices();
        Assert.Single(n);
        Assert.Equal((64L, 64L), (n[0].Cargo, n[0].Capacity));
        // Filling the hold at a market is not mining.
        Feed(t, """{ "event":"Docked", "StationName":"Hub" }""", 4);
        Feed(t, """{ "event":"Cargo", "Vessel":"Ship", "Count":0 }""", 5);
        Feed(t, """{ "event":"Cargo", "Vessel":"Ship", "Count":64 }""", 6);
        Assert.Empty(t.TakeNotices());
    }

    [Fact]
    public void Ring_hotspots_from_the_dss_with_the_ring_type_and_reserves_from_the_scan()
    {
        var t = new MiningTracker();
        Feed(t, Jump);
        Feed(t, """
            { "event":"Scan", "BodyName":"Hip 21991 2", "BodyID":4, "SystemAddress":1000, "DistanceFromArrivalLS":1234.5,
              "ReserveLevel":"PristineResources",
              "Rings":[ { "Name":"Hip 21991 2 A Ring", "RingClass":"eRingClass_MetalRich", "MassMT":1e10, "InnerRad":1e7, "OuterRad":2e7 } ] }
            """);
        Assert.True(Feed(t, """
            { "event":"SAASignalsFound", "BodyName":"Hip 21991 2 A Ring", "SystemAddress":1000, "BodyID":5,
              "Signals":[ { "Type":"Platinum", "Count":2 }, { "Type":"LowTemperatureDiamond", "Type_Localised":"Low Temperature Diamonds", "Count":1 } ] }
            """, 1));
        var h = Assert.Single(t.Hotspots);
        Assert.Equal("Hip 21991", h.System);
        Assert.Equal("Metal Rich", h.RingClass);
        Assert.Equal("Pristine", h.Reserve);
        Assert.Equal(1234.5, h.DistanceLs);
        Assert.Equal(("Platinum", 2), (h.Signals[0].Name, h.Signals[0].Count));
        Assert.Equal("Low Temperature Diamonds", h.Signals[1].Name);
        Assert.Equal(3, h.Total);
    }

    [Fact]
    public void Planet_signals_are_no_hotspots_but_mining_locations_are_counted()
    {
        var t = new MiningTracker();
        Feed(t, Jump);
        Feed(t, """
            { "event":"FSSBodySignals", "BodyName":"Hip 21991 3", "SystemAddress":1000, "BodyID":7,
              "Signals":[ { "Type":"$SAA_SignalType_Geological;", "Count":3 }, { "Type":"$PlanetaryMiningLocation_Name;", "Type_Localised":"Planetary Mining Location", "Count":13 } ] }
            """);
        Assert.Empty(t.Hotspots);
        Assert.Equal(13, t.MiningLocations(1000, 7));
    }

    [Theory]
    [InlineData("$SAA_Unknown_Signal:#type=$PlanetaryMiningLocation_Name;:#index=4;", 4)]
    [InlineData("$SAA_Unknown_Signal:#type=$PlanetaryMiningLocation_Name;:#index=15;", 15)]
    [InlineData("$SAA_Unknown_Signal:#type=$SAA_SignalType_Geological;:#index=9;", null)]
    [InlineData("Uutoni Extraction Platform", null)]
    [InlineData("", null)]
    [InlineData("$SAA_Unknown_Signal:#type=$PlanetaryMiningLocation_Name;:#index=;", null)]
    public void Mining_location_number(string name, int? expected) => Assert.Equal(expected, MiningTracker.LocationNumber(name));

    private const string Land = """
        { "event":"Touchdown", "PlayerControlled":true, "Latitude":10.0, "Longitude":20.0, "NearestDestination":"$SAA_Unknown_Signal:#type=$PlanetaryMiningLocation_Name;:#index=4;",
          "StarSystem":"Hip 21991", "SystemAddress":1000, "Body":"Hip 21991 3", "BodyID":7, "OnStation":false, "OnPlanet":true }
        """;

    private static SurfacePosition At(double lat, double lon) => new(lat, lon, 90, 1_000_000, "Hip 21991 3");

    [Fact]
    public void Rhino_mining_is_kept_by_mining_location_with_deposits_from_status()
    {
        var t = new MiningTracker();
        Feed(t, Jump);
        Feed(t, Land, 1);
        Feed(t, """{ "event":"LaunchSRV", "Loadout":"starter", "ID":53 }""", 2);
        Feed(t, """{ "event":"MiningRefined", "Type":"$iridium_name;", "Type_Localised":"Iridium" }""", 3, At(10.01, 20.0));
        Feed(t, """{ "event":"MiningRefined", "Type":"$platinum_name;", "Type_Localised":"Platinum" }""", 4, At(10.0101, 20.0)); // same deposit
        Feed(t, """{ "event":"MiningRefined", "Type":"$iridium_name;", "Type_Localised":"Iridium" }""", 5, At(10.05, 20.0)); // ~700 m away
        Feed(t, """{ "event":"MiningRefined", "Type":"$iridium_name;", "Type_Localised":"Iridium" }""", 6); // history: no position

        var key = new SiteKey(1000, 7, 4);
        var site = t.Sites[key];
        Assert.Equal(3, site.Refined["Iridium"]);
        Assert.Equal(1, site.Refined["Platinum"]);
        Assert.Equal(1, site.Visits);
        Assert.Equal("3", site.ShortBody);
        Assert.Equal([(10.0, 20.0)], site.Landings);
        Assert.True(t.Session!.OnSurface);
        Assert.Equal([key], t.Session.Sites);
        Assert.Equal(2, t.Deposits.Count);
        Assert.Equal(["Iridium", "Platinum"], t.Deposits[0].Commodities);
        Assert.Equal(4, t.Deposits[0].Location);
        Assert.True(t.DepositsRevision >= 2);
    }

    [Fact]
    public void Refining_in_the_ship_is_not_surface_mining()
    {
        var t = new MiningTracker();
        Feed(t, Jump);
        Feed(t, Land, 1);
        Feed(t, Refine, 2, At(10, 20));
        Assert.Empty(t.Sites);
        Assert.Empty(t.Deposits);
    }

    [Fact]
    public void A_later_session_at_the_same_location_is_a_second_visit_and_saved_deposits_come_back()
    {
        var t = new MiningTracker();
        t.RestoreDeposits([new Deposit(1000, 7, 4, 10.0, 20.0, 1_000_000, ["Iridium"], T0.AddDays(-3))]);
        Feed(t, Jump);
        Feed(t, Land, 1);
        Feed(t, """{ "event":"LaunchSRV" }""", 2);
        Feed(t, """{ "event":"MiningRefined", "Type":"$iridium_name;" }""", 3);
        Feed(t, """{ "event":"DockSRV" }""", 4);
        Feed(t, """{ "event":"Liftoff", "SystemAddress":1000, "BodyID":7, "NearestDestination":"" }""", 5);
        Feed(t, """{ "event":"SupercruiseEntry", "StarSystem":"Hip 21991" }""", 6);
        Feed(t, Jump, 10);
        Feed(t, Land, 200);
        Feed(t, """{ "event":"LaunchSRV" }""", 201);
        Feed(t, """{ "event":"MiningRefined", "Type":"$iridium_name;" }""", 202, At(10.0005, 20.0));
        var site = t.Sites[new SiteKey(1000, 7, 4)];
        Assert.Equal(2, site.Visits);
        Assert.Single(t.Deposits);
        Assert.Equal(0, t.DepositsRevision); // nothing new at the restored deposit
    }

    [Fact]
    public void Distances_and_bearings_on_a_body()
    {
        // 1° of latitude on a 1,000 km body is 17.45 km, due north.
        Assert.Equal(17_453, MiningTracker.Distance(0, 0, 1, 0, 1_000_000), 0);
        Assert.Equal(0, MiningTracker.Bearing(0, 0, 1, 0), 3);
        Assert.Equal(90, MiningTracker.Bearing(0, 0, 0, 1), 3);
        Assert.Equal(180, MiningTracker.Bearing(1, 0, 0, 0), 3);
    }

    [Theory]
    [InlineData("eRingClass_MetalRich", "Metal Rich")]
    [InlineData("eRingClass_Metalic", "Metallic")]
    [InlineData("eRingClass_Icy", "Icy")]
    [InlineData("eRingClass_Rocky", "Rocky")]
    public void Ring_classes(string raw, string shown) => Assert.Equal(shown, MiningTracker.RingClass(raw));
}
