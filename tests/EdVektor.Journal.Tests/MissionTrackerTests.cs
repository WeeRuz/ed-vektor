using System.Text.Json;

namespace EdVektor.Journal.Tests;

public class MissionTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private static void Feed(MissionTracker t, string json, int minutes = 0)
    {
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        t.Observe(e.GetProperty("event").GetString()!, T0.AddMinutes(minutes), e);
    }

    private static void Massacre(MissionTracker t, long id, string faction, int kills, int minutes, long reward = 10_000_000) =>
        Feed(t, $$"""
            { "event":"MissionAccepted", "Faction":"{{faction}}", "Name":"Mission_MassacreWing",
              "LocalisedName":"Kill Pirates", "TargetFaction":"Pirates", "KillCount":{{kills}}, "DestinationSystem":"Sys B",
              "Expiry":"2026-11-03T12:00:00Z", "Wing":true, "Reward":{{reward}}, "MissionID":{{id}} }
            """, minutes);

    private static void Kill(MissionTracker t, string victim = "Pirates") =>
        Feed(t, $$"""{ "event":"Bounty", "VictimFaction":"{{victim}}", "TotalReward":50000 }""");

    [Fact]
    public void Accepted_mission_keeps_what_the_journal_says()
    {
        var t = new MissionTracker();
        Feed(t, """{ "event":"Docked", "StarSystem":"Shinrarta Dezhra", "StationName":"Jameson Memorial" }""");
        Feed(t, """
            { "event":"MissionAccepted", "Faction":"Pilots' Federation", "Name":"Mission_Delivery_name",
              "LocalisedName":"Deliver 20 units of Gold", "Commodity":"$Gold_Name;", "Commodity_Localised":"Gold", "Count":20,
              "DestinationSystem":"Sol", "DestinationStation":"Abraham Lincoln", "Expiry":"2026-11-02T12:00:00Z",
              "Wing":false, "Influence":"++", "Reputation":"+", "Reward":1200000, "MissionID":42 }
            """);
        var m = t.Active[42];
        Assert.Equal("Deliver 20 units of Gold", m.Title);
        Assert.Equal("Pilots' Federation", m.Faction);
        Assert.Equal("Gold", m.Commodity);
        Assert.Equal(20, m.Count);
        Assert.Equal("Sol", m.DestinationSystem);
        Assert.Equal("Abraham Lincoln", m.DestinationStation);
        Assert.Equal("Jameson Memorial", m.SourceStation);
        Assert.Equal("Shinrarta Dezhra", m.SourceSystem);
        Assert.Equal(new DateTimeOffset(2026, 11, 2, 12, 0, 0, TimeSpan.Zero), m.Expiry);
        Assert.Equal(1_200_000, m.Reward);
        Assert.False(m.IsDone);
    }

    [Fact]
    public void Completed_mission_goes_to_history_with_rewards_and_effects()
    {
        var t = new MissionTracker();
        Feed(t, """{ "event":"MissionAccepted", "Faction":"Fed", "Name":"Mission_Courier", "LocalisedName":"Courier job", "Reward":100000, "MissionID":7 }""");
        Feed(t, """
            { "event":"MissionCompleted", "Faction":"Fed", "Name":"Mission_Courier_name", "LocalisedName":"Courier job done",
              "MissionID":7, "Reward":150000,
              "MaterialsReward":[ { "Name":"Iron", "Name_Localised":"Iron", "Category":"Raw", "Count":3 } ],
              "CommodityReward":[ { "Name":"Gold", "Count":2 } ],
              "FactionEffects":[ { "Faction":"Fed", "Effects":[], "Influence":[ { "SystemAddress":1, "Trend":"UpGood", "Influence":"+++" } ],
                                    "ReputationTrend":"UpGood", "Reputation":"++" } ] }
            """, 10);
        Assert.Empty(t.Active);
        var r = Assert.Single(t.History);
        Assert.Equal(MissionOutcome.Completed, r.Outcome);
        Assert.Equal(150_000, r.Reward);
        Assert.Equal("Courier job done", r.Title);
        Assert.Equal(["2 × Gold", "3 × Iron"], r.Extras);
        Assert.Equal("+++", r.Influence);
        Assert.Equal("++", r.Reputation);
    }

    [Fact]
    public void Failed_and_abandoned_are_recorded_once_with_the_fine()
    {
        var t = new MissionTracker();
        Feed(t, """{ "event":"MissionAccepted", "Faction":"A", "Name":"Mission_Collect", "LocalisedName":"Collect stuff", "MissionID":1 }""");
        Feed(t, """{ "event":"MissionAccepted", "Faction":"B", "Name":"Mission_Courier", "LocalisedName":"Courier", "MissionID":2 }""");
        Feed(t, """{ "event":"MissionFailed", "Name":"Mission_Collect_name", "MissionID":1, "Fine":5000 }""");
        Feed(t, """{ "event":"MissionAbandoned", "Name":"Mission_Courier_name", "MissionID":2 }""");
        // The start list repeats the fail.
        Feed(t, """{ "event":"Missions", "Active":[], "Failed":[ { "MissionID":1, "Name":"Mission_Collect_name", "PassengerMission":false, "Expires":0 } ], "Complete":[] }""");
        Assert.Equal(2, t.History.Count);
        Assert.Equal(MissionOutcome.Failed, t.History[0].Outcome);
        Assert.Equal(-5000, t.History[0].Reward);
        Assert.Equal("Collect stuff", t.History[0].Title);
        Assert.Equal("A", t.History[0].Faction);
        Assert.Equal(MissionOutcome.Abandoned, t.History[1].Outcome);
    }

    [Fact]
    public void Start_list_drops_gone_missions_and_adds_unknown_ones()
    {
        var t = new MissionTracker();
        Feed(t, """{ "event":"MissionAccepted", "Faction":"A", "Name":"Mission_Courier", "MissionID":1 }""");
        Feed(t, """{ "event":"MissionAccepted", "Faction":"A", "Name":"Mission_Courier", "MissionID":2 }""");
        Feed(t, """
            { "event":"Missions", "Active":[ { "MissionID":2, "Name":"Mission_Courier_name", "PassengerMission":false, "Expires":3600 },
                                             { "MissionID":3, "Name":"Mission_MassacreWing_name", "PassengerMission":false, "Expires":7200 } ],
              "Failed":[], "Complete":[ { "MissionID":4, "Name":"Mission_Delivery_name", "PassengerMission":false, "Expires":100 } ] }
            """, 60);
        Assert.Equal([2L, 3L, 4L], t.Active.Keys.Order());
        Assert.Equal(T0.AddMinutes(120), t.Active[2].Expiry);
        Assert.True(t.Active[3].DetailsUnknown);
        Assert.Equal("Massacre Wing", t.Active[3].Title);
        Assert.True(t.Active[4].IsDone);
    }

    [Fact]
    public void Kills_count_once_per_issuing_faction()
    {
        var t = new MissionTracker();
        Massacre(t, 1, "A", 2, 1);
        Massacre(t, 2, "A", 3, 2);
        Massacre(t, 3, "B", 4, 3);
        Kill(t);
        Assert.Equal(1, t.Active[1].Kills);
        Assert.Equal(0, t.Active[2].Kills); // the same faction's second mission waits
        Assert.Equal(1, t.Active[3].Kills);
        Kill(t, "Someone else");
        Assert.Equal(1, t.Active[3].Kills);
        Kill(t);
        var notices = t.TakeNotices();
        Assert.Contains(notices, n => n.Kind == MissionNoticeKind.MassacreMissionDone && n.Mission!.Id == 1);
        Kill(t);
        Assert.Equal(1, t.Active[2].Kills); // faction A moves on to its next mission

        var s = Assert.Single(t.MassacreStacks());
        Assert.Equal("Pirates", s.TargetFaction);
        Assert.Equal("Sys B", s.TargetSystem);
        Assert.Equal(5, s.KillsTotal);
        Assert.Equal(2, s.KillsRemaining);
        Assert.Equal(30_000_000, s.TotalReward);
        Assert.Equal(3, s.Missions);
        Assert.Equal("A", s.Givers[0].Faction);
        Assert.Equal(5, s.Givers[0].KillsNeeded);
        Assert.Equal(3, s.Givers[0].KillsDone);
        Assert.Equal(3, s.Givers[1].KillsDone);
        Assert.False(s.Givers[1].IsDone);

        Kill(t);
        Kill(t);
        notices = t.TakeNotices();
        Assert.Contains(notices, n => n.Kind == MissionNoticeKind.MassacreStackDone && n.Stack!.TargetFaction == "Pirates");
        Assert.True(t.MassacreStacks()[0].IsDone);
        Assert.True(t.Active.Values.All(m => m.IsDone));
    }

    [Fact]
    public void Redirect_marks_done_and_moves_the_destination()
    {
        var t = new MissionTracker();
        Feed(t, """{ "event":"MissionAccepted", "Faction":"A", "Name":"Mission_Assassinate", "LocalisedName":"Kill Bob", "Target":"Bob", "DestinationSystem":"X", "MissionID":9 }""");
        Feed(t, """{ "event":"MissionRedirected", "MissionID":9, "Name":"Mission_Assassinate", "NewDestinationStation":"Home Port", "NewDestinationSystem":"Home", "OldDestinationStation":"", "OldDestinationSystem":"X" }""");
        var m = t.Active[9];
        Assert.True(m.IsDone);
        Assert.Equal("Home", m.DestinationSystem);
        Assert.Equal("Home Port", m.DestinationStation);
        var n = Assert.Single(t.TakeNotices());
        Assert.Equal(MissionNoticeKind.ObjectiveDone, n.Kind);
        Assert.Empty(t.TakeNotices());
    }

    [Fact]
    public void Cargo_depot_counts_deliveries()
    {
        var t = new MissionTracker();
        Feed(t, """{ "event":"MissionAccepted", "Faction":"A", "Name":"Mission_DeliveryWing", "Commodity":"$Gold_Name;", "Count":100, "Wing":true, "MissionID":5 }""");
        Assert.Equal("Gold", t.Active[5].Commodity);
        Feed(t, """{ "event":"CargoDepot", "MissionID":5, "UpdateType":"Deliver", "CargoType":"Gold", "Count":40, "ItemsCollected":0, "ItemsDelivered":40, "TotalItemsToDeliver":100, "Progress":0.4 }""");
        Assert.Equal(40, t.Active[5].CargoDelivered);
        Assert.Equal(100, t.Active[5].CargoTotal);
    }

    [Theory]
    [InlineData("Mission_MassacreWing_name", "Massacre Wing")]
    [InlineData("Mission_Delivery", "Delivery")]
    [InlineData("Mission_OnFoot_Collect_MB_name", "On Foot Collect MB")]
    public void Symbols_are_made_readable(string symbol, string expected) =>
        Assert.Equal(expected, MissionTracker.Humanize(symbol));
}
