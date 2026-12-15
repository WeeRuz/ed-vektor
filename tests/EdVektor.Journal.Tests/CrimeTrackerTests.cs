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
        Assert.Equal(JurisdictionKind.Faction, s.Kind);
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

        // No Wanted field (as in 4.5 journals) says nothing: the bounty stays.
        Feed(t, JumpShinrarta, 4);
        Assert.Null(t.WantedHere);
        Assert.Equal(5000, t.OutstandingBounties);

        Feed(t, JumpShinrarta.Replace("\"FSDJump\",", "\"FSDJump\", \"Wanted\":false,"), 5);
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

    [Fact]
    public void Law_and_disorder_crimes_are_held_by_faction_and_power()
    {
        var t = new CrimeTracker();
        Feed(t, """{ "event":"FSDJump", "StarSystem":"Santy", "SystemAddress":7230678110938, "ControllingPower":"Aisling Duval" }""");
        Feed(t, """
            { "event":"CommitCrime", "CrimeType":"assault", "Victim":"Twan Verschure", "Jurisdictions":[
              { "Type":"Faction", "Name":"The Dark Wheel", "FactionID":36032729296442074, "Bounty":4000, "Confirmed":false, "Hostile":true },
              { "Type":"Power", "Name":"Aisling Duval", "PowerID":200020, "Bounty":1000, "Confirmed":false, "Hostile":false } ] }
            """, 1);
        Feed(t, """
            { "event":"CommitCrime", "CrimeType":"assault", "Victim":"Retrocosm", "Jurisdictions":[
              { "Type":"Faction", "Name":"The Dark Wheel", "Bounty":4000, "Confirmed":true, "Hostile":true },
              { "Type":"Power", "Name":"Aisling Duval", "Bounty":1000, "Confirmed":true, "Hostile":false } ] }
            """, 2);

        Assert.Equal(4, t.Crimes.Count);
        Assert.Equal(10000, t.OutstandingBounties);
        Assert.Equal(5000, t.OutstandingUnconfirmed);
        var standings = t.Outstanding();
        Assert.Equal(2, standings.Count);
        Assert.Equal(("The Dark Wheel", JurisdictionKind.Faction, 8000L, 4000L), (standings[0].Name, standings[0].Kind, standings[0].Bounty, standings[0].Unconfirmed));
        Assert.Equal(("Aisling Duval", JurisdictionKind.Power, 2000L), (standings[1].Name, standings[1].Kind, standings[1].Bounty));
        Assert.Equal(t.Crimes[0].CrimeId, t.Crimes[1].CrimeId);
        Assert.NotEqual(t.Crimes[1].CrimeId, t.Crimes[2].CrimeId);
    }

    [Fact]
    public void Destroyed_then_woken_at_a_prison_ship_is_a_prison_stay()
    {
        var t = new CrimeTracker();
        Feed(t, """{ "event":"FSDJump", "StarSystem":"Santy", "SystemAddress":7230678110938 }""");
        Feed(t, """{ "event":"CommitCrime", "CrimeType":"assault", "Jurisdictions":[ { "Type":"Faction", "Name":"The Dark Wheel", "Bounty":8000, "Confirmed":false } ] }""");
        Feed(t, """{ "event":"Died", "KillerName":"Charles Kelly", "KillerShip":"viper", "KillerRank":"Dangerous" }""", 1);
        Feed(t, """
            { "event":"Location", "Docked":true, "StationName":"The Pillar of Fortitude", "StationType":"MegaShip",
              "StationGovernment":"$government_Prison;", "StarSystem":"SPF-LF 1", "SystemAddress":22661187052961,
              "SystemGovernment":"$government_Prison;" }
            """, 2);

        Assert.Equal("The Pillar of Fortitude", t.Prison);
        Assert.Equal(2, t.Incidents.Count);
        Assert.Equal("Destroyed by Charles Kelly (Viper, Dangerous)", t.Incidents[0].Text);
        Assert.Equal(("Prison", "SPF-LF 1"), (t.Incidents[1].Kind, t.Incidents[1].System));
        Assert.Equal(0, t.OutstandingBounties);
        Assert.Equal("Served in prison", t.Crimes[0].SettledHow);

        Feed(t, """{ "event":"Undocked", "StationName":"The Pillar of Fortitude" }""", 3);
        Assert.Null(t.Prison);
    }

    [Fact]
    public void Clean_legal_state_clears_confirmed_bounties_in_this_system_only()
    {
        var t = new CrimeTracker();
        Feed(t, JumpShinrarta);
        Feed(t, """{ "event":"CommitCrime", "CrimeType":"assault", "Jurisdictions":[ { "Type":"Faction", "Name":"A", "Bounty":4000, "Confirmed":true } ] }""", 1);
        Feed(t, """{ "event":"CommitCrime", "CrimeType":"assault", "Jurisdictions":[ { "Type":"Faction", "Name":"A", "Bounty":8000, "Confirmed":false } ] }""", 2);

        Assert.False(t.ConfirmLegalState("Wanted", T0.AddMinutes(10)));
        Assert.False(t.ConfirmLegalState("Clean", T0.AddMinutes(1.5)));   // too soon after the crime
        Assert.True(t.ConfirmLegalState("Clean", T0.AddMinutes(10)));
        Assert.Equal(8000, t.OutstandingBounties);                       // the unconfirmed one stays
        Assert.Equal("Clean here (game)", t.Crimes[0].SettledHow);
    }

    [Fact]
    public void Outstanding_is_summed_per_faction_and_power_over_systems()
    {
        var t = new CrimeTracker();
        Feed(t, JumpShinrarta);
        Feed(t, """{ "event":"CommitCrime", "CrimeType":"assault", "Jurisdictions":[ { "Type":"Faction", "Name":"A", "Bounty":4000, "Confirmed":true, "Hostile":true }, { "Type":"Power", "Name":"P", "Bounty":1000, "Confirmed":true } ] }""", 1);
        Feed(t, """{ "event":"FSDJump", "StarSystem":"Sol", "SystemAddress":10477373803, "Wanted":true }""", 2);
        Feed(t, """{ "event":"CommitCrime", "CrimeType":"assault", "Jurisdictions":[ { "Type":"Faction", "Name":"A", "Bounty":2000, "Confirmed":false } ] }""", 3);

        var all = t.OutstandingByJurisdiction();
        Assert.Equal(2, all.Count);
        Assert.Equal(("A", 6000L, 2000L, true, 2), (all[0].Name, all[0].Bounty, all[0].Unconfirmed, all[0].Hostile, all[0].Crimes));
        Assert.Equal(["Shinrarta Dezhra", "Sol"], all[0].Systems);
        Assert.Equal((JurisdictionKind.Power, 1000L), (all[1].Kind, all[1].Bounty));
    }
}
