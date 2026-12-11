using System.Text.Json;
using EdVektor.Journal.Crime;

namespace EdVektor.Journal.Tests;

public class CrimeTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    private static bool Feed(CrimeTracker t, string json, int minutes = 0)
    {
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        return t.Observe(e.GetProperty("event").GetString()!, T0.AddMinutes(minutes), e);
    }

    private const string JumpShinrarta = """
        { "event":"FSDJump", "StarSystem":"Shinrarta Dezhra", "SystemAddress":3932277478106, "ControllingPower":"Felicia Winters" }
        """;

    [Fact]
    public void Crimes_are_kept_per_system_and_faction()
    {
        var t = new CrimeTracker();
        Feed(t, JumpShinrarta);
        Feed(t, """{ "event":"CommitCrime", "CrimeType":"assault", "Faction":"Pilots Federation Local Branch", "Victim":"Bob", "Bounty":400 }""", 1);
        Feed(t, """{ "event":"CommitCrime", "CrimeType":"fireInNoFireZone", "Faction":"Pilots Federation Local Branch", "Fine":100 }""", 2);

        var s = Assert.Single(t.Outstanding());
        Assert.Equal("Shinrarta Dezhra", s.System);
        Assert.Equal("Felicia Winters", s.Power);
        Assert.Equal(2, s.Crimes);
        Assert.Equal(400, s.Bounty);
        Assert.Equal(100, s.Fine);
        Assert.Equal("Assault, Fire in no fire zone", s.CrimeTypes);
        Assert.Equal(400, t.OutstandingBounties);
        Assert.Equal(100, t.OutstandingFines);
    }

    [Fact]
    public void Paying_a_faction_settles_only_that_faction()
    {
        var t = new CrimeTracker();
        Feed(t, JumpShinrarta);
        Feed(t, """{ "event":"CommitCrime", "CrimeType":"assault", "Faction":"A", "Bounty":400 }""", 1);
        Feed(t, """{ "event":"CommitCrime", "CrimeType":"assault", "Faction":"B", "Bounty":300 }""", 2);
        Feed(t, """{ "event":"CommitCrime", "CrimeType":"dockingMinorTresspass", "Faction":"A", "Fine":50 }""", 3);
        Feed(t, """{ "event":"PayBounties", "Amount":400, "AllFines":false, "Faction":"A", "ShipID":1 }""", 4);

        Assert.Equal(300, t.OutstandingBounties);
        Assert.Equal(50, t.OutstandingFines);
        Feed(t, """{ "event":"PayFines", "Amount":50, "AllFines":true, "ShipID":1 }""", 5);
        Assert.Equal(0, t.OutstandingFines);
        Assert.Equal(2, t.Payments.Count);
        Assert.Null(t.Payments[1].Faction);
        Assert.Equal("Docking minor trespass", t.Crimes[2].CrimeText);
    }

    [Fact]
    public void Not_wanted_on_arrival_clears_earlier_bounties_there()
    {
        var t = new CrimeTracker();
        Feed(t, JumpShinrarta);
        Feed(t, """{ "event":"CommitCrime", "CrimeType":"murder", "Faction":"A", "Bounty":5000 }""", 1);
        Feed(t, """{ "event":"FSDJump", "StarSystem":"Sol", "SystemAddress":10477373803 }""", 2);
        Assert.Equal(5000, t.OutstandingBounties);

        Feed(t, JumpShinrarta.Replace("\"FSDJump\",", "\"FSDJump\", \"Wanted\":true,"), 3);
        Assert.True(t.WantedHere);
        Assert.Equal(5000, t.OutstandingBounties);

        Feed(t, JumpShinrarta, 4);
        Assert.False(t.WantedHere);
        Assert.Equal(0, t.OutstandingBounties);
        Assert.Equal("Not wanted on arrival", t.Crimes[0].SettledHow);
    }

    [Fact]
    public void Statistics_keep_the_game_keys_new_and_old()
    {
        var t = new CrimeTracker();
        Feed(t, """
            { "event":"Statistics",
              "Crime":{ "Fines":4, "Total_Fines":255417, "pfb_received":0, "Piracy_Demands_Total":0 },
              "Smuggling":{ "Black_Markets_Traded_With":1, "stolenGoods_Profits":68920 } }
            """);
        Assert.Equal(["Fines", "Total_Fines", "pfb_received", "Piracy_Demands_Total"], t.CrimeStats.Select(s => s.Key));
        Assert.Equal(68920, t.SmugglingStats[1].Value);
        Assert.NotNull(t.StatsTime);
    }
}
