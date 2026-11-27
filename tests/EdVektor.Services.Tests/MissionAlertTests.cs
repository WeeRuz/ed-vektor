using System.Text.Json;
using EdVektor.Journal;
using EdVektor.Services.Alerts;

namespace EdVektor.Services.Tests;

public class MissionAlertTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 24, 20, 0, 0, TimeSpan.Zero);

    private static void Feed(MissionTracker t, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        t.Observe(e.GetProperty("event").GetString()!, Now, e);
    }

    private static void Massacre(MissionTracker t, long id, string faction, int kills) =>
        Feed(t, $$"""
            { "event":"MissionAccepted", "Faction":"{{faction}}", "Name":"Mission_Massacre", "LocalisedName":"Kill Pirates",
              "TargetFaction":"Pirates", "KillCount":{{kills}}, "Reward":5000000, "MissionID":{{id}} }
            """);

    private static void Kill(MissionTracker t) => Feed(t, """{ "event":"Bounty", "VictimFaction":"Pirates" }""");

    [Fact]
    public void Stack_done_gives_one_alert()
    {
        var t = new MissionTracker();
        Massacre(t, 1, "A", 1);
        Massacre(t, 2, "B", 1);
        Kill(t);
        var alerts = new MissionAlerts().From(t.TakeNotices(), _ => true, Now);
        var a = Assert.Single(alerts);
        Assert.Equal(AlertKind.MassacreDone, a.Kind);
        Assert.Equal("Massacre stack complete · Pirates", a.Title);
        Assert.Equal("Massacre stack complete. All 1 kills against Pirates done.", a.Speech);
        Assert.Equal(AlertTone.Gold, a.Tone);
    }

    [Fact]
    public void Missions_done_before_the_stack_are_told_together()
    {
        var t = new MissionTracker();
        Massacre(t, 1, "A", 1);
        Massacre(t, 2, "B", 1);
        Massacre(t, 3, "C", 3);
        Kill(t);
        var a = Assert.Single(new MissionAlerts().From(t.TakeNotices(), _ => true, Now));
        Assert.Equal("2 massacre missions complete · Pirates", a.Title);
        Assert.Equal("A, B", a.Text);
    }

    [Fact]
    public void Redirect_tells_where_to_hand_in_and_switches_are_kept()
    {
        var t = new MissionTracker();
        Feed(t, """{ "event":"MissionAccepted", "Faction":"Fed", "Name":"Mission_Assassinate", "LocalisedName":"Kill Bob", "Reward":800000, "MissionID":9 }""");
        Feed(t, """{ "event":"MissionRedirected", "MissionID":9, "NewDestinationStation":"Home Port", "NewDestinationSystem":"Home" }""");
        var notices = t.TakeNotices();
        Assert.Empty(new MissionAlerts().From(notices, _ => false, Now));
        var a = Assert.Single(new MissionAlerts().From(notices, _ => true, Now));
        Assert.Equal(AlertKind.MissionDone, a.Kind);
        Assert.Equal("Mission complete · Kill Bob", a.Title);
        Assert.Equal("Home Port · Home · Fed", a.Text);
        Assert.Equal("Mission complete. Hand it in at Home Port.", a.Speech);
    }

    [Fact]
    public void Expiry_within_the_hour_is_told_once()
    {
        var t = new MissionTracker();
        Feed(t, """{ "event":"MissionAccepted", "Faction":"Fed", "Name":"Mission_Delivery", "LocalisedName":"Deliver Gold", "Expiry":"2026-11-24T20:45:00Z", "MissionID":1 }""");
        Feed(t, """{ "event":"MissionAccepted", "Faction":"Fed", "Name":"Mission_Delivery", "LocalisedName":"Later", "Expiry":"2026-11-24T23:00:00Z", "MissionID":2 }""");
        var alerts = new MissionAlerts();
        var a = Assert.Single(alerts.Expiring(t.Active.Values, _ => true, Now));
        Assert.Equal("Expires in 45 minutes · Deliver Gold", a.Title);
        Assert.Equal("Mission expires in 45 minutes. Deliver Gold.", a.Speech);
        Assert.Empty(alerts.Expiring(t.Active.Values, _ => true, Now.AddMinutes(1)));
    }

    [Fact]
    public void Mission_kinds_are_listed_with_test_samples()
    {
        Assert.Contains(AlertKind.MissionDone, AlertKind.All);
        Assert.Contains(AlertKind.MassacreDone, AlertKind.All);
        Assert.Contains(AlertKind.MissionExpiring, AlertKind.All);
        Assert.Equal(AlertKind.All.Count, AlertKind.All.Select(k => k.Key).Distinct().Count());
    }
}
