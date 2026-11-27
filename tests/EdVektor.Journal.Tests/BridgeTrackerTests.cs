using System.Text.Json;

namespace EdVektor.Journal.Tests;

public class BridgeTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private static bool Feed(BridgeTracker t, string json, int minutes = 0)
    {
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        return t.Observe(e.GetProperty("event").GetString()!, T0.AddMinutes(minutes), e);
    }

    [Fact]
    public void Ranks_progress_and_promotions()
    {
        var t = new BridgeTracker();
        Feed(t, """{ "event":"Rank", "Combat":1, "Trade":4, "Explore":6, "Soldier":0, "Exobiologist":2, "Empire":7, "Federation":1, "CQC":0 }""");
        Feed(t, """{ "event":"Progress", "Combat":30, "Trade":40, "Explore":75, "Soldier":0, "Exobiologist":12, "Empire":20, "Federation":100, "CQC":0 }""");
        Assert.True(t.HasRanks);
        Assert.Equal("Ranger", Ranks.Name(RankKind.Explore, t.Rank(RankKind.Explore)));
        Assert.Equal(75, t.Progress(RankKind.Explore));
        Assert.Equal("Baron", Ranks.Name(RankKind.Empire, t.Rank(RankKind.Empire)));

        Feed(t, """{ "event":"Promotion", "Explore":7 }""");
        Assert.Equal("Pioneer", Ranks.Name(RankKind.Explore, t.Rank(RankKind.Explore)));
        Assert.Equal(0, t.Progress(RankKind.Explore));
        Assert.Equal("Elite V", Ranks.Name(RankKind.Combat, Ranks.Max(RankKind.Combat)));
        Assert.Equal("Admiral", Ranks.Name(RankKind.Federation, Ranks.Max(RankKind.Federation)));
        Assert.Equal("Exploration", RankKind.Explore.Label());
        Assert.Equal("Mercenary", RankKind.Soldier.Label());
    }

    [Fact]
    public void Situation_follows_docking_flight_and_landing()
    {
        var t = new BridgeTracker();
        Assert.Equal(Situation.Unknown, t.Situation);

        Feed(t, """
            { "event":"Location", "Docked":true, "StationName":"Jameson Memorial", "StationType":"Orbis", "StarSystem":"Shinrarta Dezhra",
              "SystemAddress":3932277478106, "StarPos":[55.71875,17.59375,27.15625], "Body":"Jameson Memorial", "BodyType":"Station",
              "StationServices":["dock","commodities","shipyard","outfitting"], "StationEconomy_Localised":"High Tech", "DistFromStarLS":347.6,
              "StationFaction":{ "Name":"The Pilots Federation" }, "LandingPads":{ "Small":4, "Medium":8, "Large":6 } }
            """);
        Assert.Equal(Situation.Docked, t.Situation);
        Assert.Equal("Docked at Jameson Memorial", t.SituationText);
        Assert.True(t.Station!.Has("shipyard"));
        Assert.Equal(6, t.Station.PadsLarge);
        Assert.Equal("High Tech", t.Station.Economy);

        Feed(t, """{ "event":"Undocked", "StationName":"Jameson Memorial" }""");
        Assert.Equal(Situation.NormalSpace, t.Situation);
        Assert.Null(t.Station);

        Feed(t, """{ "event":"SupercruiseEntry", "StarSystem":"Shinrarta Dezhra" }""");
        Feed(t, """{ "event":"ApproachBody", "Body":"Shinrarta Dezhra A 1" }""");
        Assert.Equal("In supercruise near Shinrarta Dezhra A 1", t.SituationText);
        Feed(t, """{ "event":"SupercruiseExit", "Body":"Shinrarta Dezhra A 1", "BodyType":"Planet" }""");
        Feed(t, """{ "event":"Touchdown", "PlayerControlled":true, "Body":"Shinrarta Dezhra A 1" }""");
        Assert.Equal("Landed on Shinrarta Dezhra A 1", t.SituationText);
        Feed(t, """{ "event":"LaunchSRV", "PlayerControlled":true }""");
        Assert.Equal(Situation.InSrv, t.Situation);
        Feed(t, """{ "event":"DockSRV" }""");
        Feed(t, """{ "event":"Disembark", "SRV":false, "OnPlanet":true, "Body":"Shinrarta Dezhra A 1" }""");
        Assert.Equal("On foot on Shinrarta Dezhra A 1", t.SituationText);
        Feed(t, """{ "event":"Embark", "SRV":false }""");
        Feed(t, """{ "event":"Liftoff", "PlayerControlled":true }""");
        Feed(t, """{ "event":"LeaveBody", "Body":"Shinrarta Dezhra A 1" }""");
        Assert.Equal("In normal space", t.SituationText);

        Feed(t, """{ "event":"FSDJump", "StarSystem":"Sol", "SystemAddress":10477373803, "StarPos":[0,0,0], "JumpDist":59.3, "FuelLevel":28.5 }""");
        Assert.Equal("In supercruise", t.SituationText);
        Assert.Equal("Sol", t.System);
        Assert.Equal(28.5, t.Fuel);
    }

    [Fact]
    public void Sessions_count_what_you_did()
    {
        var t = new BridgeTracker();
        Feed(t, """{ "event":"LoadGame", "Commander":"Vektor", "Ship":"explorer_nx", "ShipName":"Far Horizon", "GameMode":"Solo", "Odyssey":true, "Credits":1000000 }""");
        Feed(t, """{ "event":"Location", "StarSystem":"Sol", "StarPos":[0,0,0], "Docked":false }""", 1);
        Feed(t, """{ "event":"FSDJump", "StarSystem":"Alpha Centauri", "StarPos":[3.03,-0.09,3.16], "JumpDist":4.38 }""", 2);
        Feed(t, """{ "event":"Scan", "ScanType":"AutoScan", "BodyName":"Alpha Centauri A", "StarType":"G", "WasDiscovered":true }""", 3);
        Feed(t, """{ "event":"Scan", "ScanType":"Detailed", "BodyName":"Alpha Centauri A", "StarType":"G", "WasDiscovered":true }""", 3);
        Feed(t, """{ "event":"Scan", "ScanType":"Detailed", "BodyName":"Alpha Centauri A 1", "PlanetClass":"Icy body", "WasDiscovered":false }""", 4);
        Feed(t, """{ "event":"Scan", "ScanType":"Detailed", "BodyName":"Alpha Centauri A Belt Cluster 1" }""", 4);
        Feed(t, """{ "event":"SAAScanComplete", "BodyName":"Alpha Centauri A 1", "ProbesUsed":5, "EfficiencyTarget":6 }""", 5);
        Feed(t, """{ "event":"ScanOrganic", "ScanType":"Analyse", "Species_Localised":"Bacterium Aurasus" }""", 6);
        Feed(t, """{ "event":"SellOrganicData", "BioData":[{ "Value":1000000, "Bonus":4000000 }] }""", 7);
        Feed(t, """{ "event":"MarketSell", "Count":10, "AvgPricePaid":100, "TotalSale":1500 }""", 8);
        Feed(t, """{ "event":"MissionCompleted", "Reward":20000 }""", 9);
        Feed(t, """{ "event":"Shutdown" }""", 60);
        Feed(t, """{ "event":"Scan", "ScanType":"Detailed", "BodyName":"Outside A", "StarType":"M" }""", 61);

        var s = Assert.Single(t.Sessions);
        Assert.True(s.Closed);
        Assert.Equal("Far Horizon", s.Ship);
        Assert.Equal("Solo", s.Mode);
        Assert.Equal(1, s.Jumps);
        Assert.Equal(4.38, s.DistanceLy, 2);
        Assert.Equal(2, s.BodiesScanned);
        Assert.Equal(1, s.FirstDiscoveries);
        Assert.Equal(1, s.BodiesMapped);
        Assert.Equal(1, s.OrganicsAnalysed);
        Assert.Equal(1, s.MissionsCompleted);
        Assert.Equal(5_000_000 + 500 + 20_000, s.Earned);
        Assert.Equal(TimeSpan.FromMinutes(60), s.Duration);
        Assert.Equal("Sol", s.StartSystem);
        Assert.Equal("Alpha Centauri", s.EndSystem);
        Assert.True(t.Odyssey);

        Feed(t, """{ "event":"LoadGame", "Commander":"Vektor", "Ship":"explorer_nx", "GameMode":"Group", "Group":"Explorers", "Credits":6020500 }""", 120);
        Assert.Equal(2, t.Sessions.Count);
        Assert.Equal(6_020_500, t.Sessions[0].EndCredits);
        Assert.Equal("Group · Explorers", t.LastSession!.Mode);
        Assert.False(t.LastSession.Closed);
    }

    [Fact]
    public void Squadron_and_engineers()
    {
        var t = new BridgeTracker();
        Feed(t, """{ "event":"SquadronStartup", "SquadronName":"DEEP SPACE", "CurrentRank":2, "CurrentRankName":"Pilot" }""");
        Feed(t, """{ "event":"EngineerProgress", "Engineers":[ { "Engineer":"Felicity Farseer", "Progress":"Unlocked", "Rank":5 }, { "Engineer":"Elvira Martuuk", "Progress":"Invited" } ] }""");
        Feed(t, """{ "event":"EngineerProgress", "Engineer":"Elvira Martuuk", "Progress":"Unlocked", "Rank":1 }""");
        Assert.Equal("DEEP SPACE", t.Squadron);
        Assert.Equal("Pilot", t.SquadronRank);
        Assert.Equal(2, t.EngineersUnlocked);
        Feed(t, """{ "event":"LeftSquadron", "SquadronName":"DEEP SPACE" }""");
        Assert.Null(t.Squadron);
    }

    [Fact]
    public void Status_file_gives_fuel_cargo_and_legal_state()
    {
        using var doc = JsonDocument.Parse("""{ "Flags":16842765, "Fuel":{ "FuelMain":25.5, "FuelReservoir":0.6 }, "Cargo":4.0, "LegalState":"Speeding" }""");
        var s = StatusFile.ParseShip(doc.RootElement)!;
        Assert.Equal(25.5, s.FuelMain);
        Assert.Equal(4.0, s.Cargo);
        Assert.Equal("Speeding", s.LegalState);
        using var empty = JsonDocument.Parse("""{ "Flags":0 }""");
        Assert.Null(StatusFile.ParseShip(empty.RootElement));
    }

    [Fact]
    public void A_session_without_shutdown_ends_at_its_last_line_and_srv_loads_keep_the_ship()
    {
        var t = new BridgeTracker();
        Feed(t, """{ "event":"LoadGame", "Commander":"Vektor", "Ship":"explorer_nx", "ShipName":"", "GameMode":"Solo", "Credits":10 }""");
        Feed(t, """{ "event":"FSDJump", "StarSystem":"A", "StarPos":[0,0,0], "JumpDist":10 }""", 30);
        // The game crashed; two days later a new journal file starts:
        Feed(t, """{ "event":"Commander", "Name":"Vektor" }""", 2880);
        Feed(t, """{ "event":"Rank", "Explore":7 }""", 2880);
        Feed(t, """{ "event":"EngineerProgress", "Engineers":[] }""", 2880);
        Feed(t, """{ "event":"LoadGame", "Commander":"Vektor", "Ship":"testbuggy", "Ship_Localised":"SRV Scarab", "GameMode":"Solo", "Credits":10 }""", 2880);
        Assert.Equal(TimeSpan.FromMinutes(30), t.Sessions[0].Duration);
        Assert.Equal("Caspian Explorer", t.Sessions[0].Ship);
        Assert.Equal("Caspian Explorer", t.Sessions[1].Ship);
    }

    [Fact]
    public void Sessions_last_until_their_last_journal_line_of_any_kind()
    {
        var t = new BridgeTracker();
        Feed(t, """{ "event":"LoadGame", "Commander":"Vektor", "Ship":"explorer_nx", "GameMode":"Solo" }""");
        Feed(t, """{ "event":"FSDJump", "StarSystem":"A", "StarPos":[0,0,0], "JumpDist":10 }""", 10);
        Feed(t, """{ "event":"LoadGame", "Commander":"Vektor", "Ship":"explorer_nx", "GameMode":"Solo" }""", 600);
        t.ApplyEnds(
        [
            (T0, "Fileheader"), (T0, "LoadGame"), (T0.AddMinutes(10), "FSDJump"), (T0.AddMinutes(95), "FSSDiscoveryScan"),
            (T0.AddMinutes(600), "Fileheader"), (T0.AddMinutes(600), "Commander"), (T0.AddMinutes(600), "LoadGame"),
            (T0.AddMinutes(640), "Music"),
        ]);
        Assert.Equal(TimeSpan.FromMinutes(95), t.Sessions[0].Duration);
        Assert.Equal(TimeSpan.FromMinutes(40), t.Sessions[1].Duration);
        t.Seen(T0.AddMinutes(700), "Scanned");
        Assert.Equal(TimeSpan.FromMinutes(100), t.Sessions[1].Duration);
    }

    [Fact]
    public void The_latest_session_keeps_its_details()
    {
        var t = new BridgeTracker();
        Feed(t, """{ "event":"LoadGame", "Commander":"Vektor", "Ship":"explorer_nx", "GameMode":"Solo" }""");
        Feed(t, """{ "event":"StartJump", "JumpType":"Hyperspace", "StarSystem":"Far", "StarClass":"K" }""", 4);
        Feed(t, """{ "event":"FSDJump", "StarSystem":"Far", "StarPos":[0,0,30000], "JumpDist":70.5 }""", 5);
        Feed(t, """{ "event":"FuelScoop", "Scooped":12.5, "Total":64 }""", 6);
        Feed(t, """{ "event":"Scan", "ScanType":"Detailed", "BodyName":"Far A", "StarType":"K", "StellarMass":0.8, "WasDiscovered":false }""", 7);
        Feed(t, """{ "event":"Scan", "ScanType":"Detailed", "BodyName":"Far A 1", "PlanetClass":"Earthlike body", "MassEM":1.1, "WasDiscovered":false, "WasMapped":false }""", 8);
        Feed(t, """{ "event":"CodexEntry", "IsNewEntry":true }""", 9);
        Feed(t, """{ "event":"ScanOrganic", "ScanType":"Analyse", "Species_Localised":"Bacterium Aurasus" }""", 10);

        var d = t.LastSession!.Details!;
        var visit = Assert.Single(d.Visits);
        Assert.Equal("Far", visit.System);
        Assert.Equal("K", visit.StarClass);
        Assert.Equal(2, visit.Scanned);
        Assert.Equal(2, visit.FirstDiscoveries);
        Assert.Equal(12.5, d.FuelScooped);
        Assert.Equal(1, d.Worlds);
        Assert.Equal(1, d.CodexNew);
        Assert.Equal("Far A 1", d.Finds[0].Body); // the Earth-like world pays most
        Assert.True(d.Finds[0].Value > 1_000_000);
        Assert.Single(d.Organics);
        Assert.Equal(30000, d.FarthestFromSol!.Value, 0);

        Feed(t, """{ "event":"LoadGame", "Commander":"Vektor", "Ship":"explorer_nx", "GameMode":"Solo" }""", 100);
        Assert.Null(t.Sessions[0].Details);
        Assert.NotNull(t.LastSession!.Details);
    }
}
