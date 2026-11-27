using System.Text.Json;
using EdVektor.Journal.Factions;

namespace EdVektor.Journal.Tests;

public class FactionsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);

    private static bool Feed(FactionsTracker t, string json, DateTimeOffset? at = null)
    {
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        return t.Observe(e.GetProperty("event").GetString()!, at ?? T0, e);
    }

    private const string Jump = """
        { "event":"FSDJump", "StarSystem":"Ross 128", "SystemAddress":1234, "SystemAllegiance":"Federation",
          "SystemGovernment":"$government_Democracy;", "SystemGovernment_Localised":"Democracy",
          "SystemEconomy":"$economy_Industrial;", "SystemEconomy_Localised":"Industrial",
          "SystemSecurity":"$SYSTEM_SECURITY_high;", "SystemSecurity_Localised":"High Security", "Population":5000000,
          "Factions":[
            { "Name":"Ross Union", "FactionState":"Boom", "Government":"Democracy", "Influence":0.55, "Allegiance":"Federation",
              "Happiness":"$Faction_HappinessBand2;", "Happiness_Localised":"Happy", "MyReputation":42.5,
              "ActiveStates":[{"State":"Boom"}], "PendingStates":[{"State":"Expansion","Trend":0}] },
            { "Name":"Ross Mafia", "FactionState":"War", "Government":"Anarchy", "Influence":0.30, "Allegiance":"Independent",
              "Happiness":"", "MyReputation":-95.0, "ActiveStates":[{"State":"War"}] },
            { "Name":"FleetCarrier", "FactionState":"None", "Government":"Carrier", "Influence":0.0, "Allegiance":"Independent" }
          ],
          "SystemFaction":{ "Name":"Ross Union", "FactionState":"Boom" },
          "Conflicts":[ { "WarType":"war", "Status":"active",
            "Faction1":{ "Name":"Ross Mafia", "Stake":"Ross Port", "WonDays":1 },
            "Faction2":{ "Name":"Ross Free", "Stake":"", "WonDays":2 } } ],
          "ControllingPower":"Felicia Winters", "Powers":["Felicia Winters","Zachary Hudson"], "PowerplayState":"Fortified",
          "PowerplayStateControlProgress":0.42, "PowerplayStateReinforcement":1200, "PowerplayStateUndermining":300 }
        """;

    [Fact]
    public void Arrival_reads_factions_conflicts_and_powerplay()
    {
        var t = new FactionsTracker();
        Feed(t, Jump);
        var c = t.Current!;
        Assert.Equal("Ross 128", c.System);
        Assert.Equal("Democracy", c.Government);
        Assert.Equal("Ross Union", c.ControllingFaction);
        Assert.Equal(2, c.Factions.Count); // the FleetCarrier pseudo-faction is left out
        Assert.Equal(0.55, c.Factions[0].Influence, 3);
        Assert.Equal(["Boom"], c.Factions[0].ActiveStates);
        Assert.Equal("Expansion", c.Factions[0].PendingStates[0].State);
        Assert.Equal("Happy", c.Factions[0].Happiness);
        Assert.Single(c.Conflicts);
        Assert.Equal(2, c.Conflicts[0].Faction2.WonDays);
        Assert.Equal("Fortified", c.PowerplayState);
        Assert.Equal(0.42, c.ControlProgress!.Value, 3);
        Assert.Equal(2, c.Powers.Count);
        var union = t.KnownFactions.Single(f => f.Name == "Ross Union");
        Assert.Equal(42.5, union.Reputation);
        Assert.Equal("Ross 128", union.LastSystem);
    }

    [Fact]
    public void Missions_vouchers_trade_and_data_count_for_the_right_faction()
    {
        var t = new FactionsTracker();
        Feed(t, Jump);
        Feed(t, """{ "event":"Docked", "StationName":"Ross Port", "StationFaction":{ "Name":"Ross Union" } }""");
        Feed(t, """{ "event":"MissionAccepted", "MissionID":7, "Faction":"Ross Mafia" }""");
        Feed(t, """
            { "event":"MissionCompleted", "MissionID":8, "Faction":"Ross Union", "FactionEffects":[
              { "Faction":"Ross Union", "Influence":[ { "SystemAddress":1234, "Trend":"UpGood", "Influence":"+++" } ] },
              { "Faction":"Ross Mafia", "Influence":[ { "SystemAddress":1234, "Trend":"DownBad", "Influence":"+" } ] },
              { "Faction":"Elsewhere Inc", "Influence":[ { "SystemAddress":999, "Trend":"UpGood", "Influence":"++" } ] } ] }
            """);
        Feed(t, """{ "event":"MissionFailed", "MissionID":7 }""");
        Feed(t, """{ "event":"RedeemVoucher", "Type":"bounty", "Amount":3000, "Factions":[ { "Faction":"Ross Union", "Amount":2000 }, { "Faction":"Ross Free", "Amount":1000 } ] }""");
        Feed(t, """{ "event":"RedeemVoucher", "Type":"CombatBond", "Amount":50000, "Faction":"Ross Free" }""");
        Feed(t, """{ "event":"MarketSell", "Type":"gold", "Count":10, "SellPrice":9000, "TotalSale":90000, "AvgPricePaid":8000 }""");
        Feed(t, """{ "event":"MarketSell", "Type":"slaves", "Count":1, "TotalSale":5000, "AvgPricePaid":1000, "BlackMarket":true }""");
        Feed(t, """{ "event":"MultiSellExplorationData", "TotalEarnings":1500000 }""");
        Feed(t, """{ "event":"SellOrganicData", "BioData":[ { "Value":1000000, "Bonus":4000000 } ] }""");
        Feed(t, """{ "event":"CommitCrime", "CrimeType":"murder", "Faction":"Ross Mafia" }""");
        Feed(t, """{ "event":"Undocked" }""");
        // Not docked any more: a sale (which cannot happen) is not attributed.
        Assert.False(Feed(t, """{ "event":"MultiSellExplorationData", "TotalEarnings":1 }"""));

        var work = BgsSummary.Since(t.Actions, DateTimeOffset.MinValue);
        var ross = work.Single(w => w.System == "Ross 128");
        var union = ross.Factions.Single(f => f.Faction == "Ross Union");
        Assert.Equal(3, union.Influence);
        Assert.Equal(2000, union.Totals[BgsKind.Bounty].Amount);
        Assert.Equal(10000, union.Totals[BgsKind.Trade].Amount);
        Assert.Equal(4000, union.Totals[BgsKind.BlackMarket].Amount);
        Assert.Equal(1500000, union.Totals[BgsKind.Exploration].Amount);
        Assert.Equal(5000000, union.Totals[BgsKind.Exobiology].Amount);
        Assert.Equal(1, union.Harm);
        var mafia = ross.Factions.Single(f => f.Faction == "Ross Mafia");
        Assert.Equal(-1, mafia.Influence);
        Assert.Equal(1, mafia.Totals[BgsKind.MissionFailed].Times);
        Assert.Equal(1, mafia.Totals[BgsKind.Murder].Times);
        Assert.Equal(50000, ross.Factions.Single(f => f.Faction == "Ross Free").Totals[BgsKind.CombatBond].Amount);
        Assert.Equal("Unknown system", work.Single(w => w.SystemAddress == 999).System);
    }

    [Fact]
    public void Fleet_carriers_are_outside_the_bgs()
    {
        var t = new FactionsTracker();
        Feed(t, Jump);
        Feed(t, """{ "event":"Docked", "StationName":"X9X-99X", "StationFaction":{ "Name":"FleetCarrier" } }""");
        Feed(t, """{ "event":"MultiSellExplorationData", "TotalEarnings":1500000 }""");
        Assert.Empty(t.Actions);
    }

    [Fact]
    public void Influence_change_compares_with_the_visit_before_the_period()
    {
        var t = new FactionsTracker();
        Feed(t, Jump, T0);
        Feed(t, Jump.Replace("0.55", "0.58"), T0.AddDays(2));
        Feed(t, Jump.Replace("0.55", "0.61"), T0.AddDays(3));
        var since = T0.AddDays(1);
        var (latest, change) = t.InfluenceOf(1234, "Ross Union", since)!.Value;
        Assert.Equal(0.61, latest, 3);
        Assert.Equal(0.06, change!.Value, 3);
        // A later period compares with the visit just before it.
        Assert.Equal(0.03, t.InfluenceOf(1234, "Ross Union", T0.AddHours(60))!.Value.Change!.Value, 3);
        // With nothing before the period, the first visit in it is the baseline.
        Assert.Equal(0.06, t.InfluenceOf(1234, "Ross Union", T0.AddDays(-1))!.Value.Change!.Value, 3);
        Assert.Null(t.InfluenceOf(1234, "Nobody", since));
    }

    [Fact]
    public void Powerplay_pledge_and_merits()
    {
        var t = new FactionsTracker();
        Feed(t, Jump);
        Feed(t, """{ "event":"Powerplay", "Power":"Felicia Winters", "Rank":12, "Merits":4500, "TimePledged":864000 }""");
        Feed(t, """{ "event":"PowerplayMerits", "Power":"Felicia Winters", "MeritsGained":150, "TotalMerits":4650 }""", T0.AddHours(1));
        Feed(t, """{ "event":"PowerplayRank", "Power":"Felicia Winters", "Rank":13 }""");
        Assert.Equal(13, t.Pledge!.Rank);
        Assert.Equal(4650, t.Pledge.Merits);
        Assert.Equal("Ross 128", t.Merits[0].System);
        var days = BgsSummary.MeritsPerDay(t.Merits, T0.AddDays(-2), T0);
        Assert.Equal(3, days.Count);
        Assert.Equal(150, days[^1].Merits);
        Feed(t, """{ "event":"PowerplayLeave", "Power":"Felicia Winters" }""");
        Assert.Null(t.Pledge);
    }

    [Fact]
    public void Superpowers_and_standings()
    {
        var t = new FactionsTracker();
        Feed(t, """{ "event":"Reputation", "Empire":12.5, "Federation":-40.0, "Alliance":91.0 }""");
        Assert.Equal(-40.0, t.Superpowers!.Federation);
        Assert.Null(t.Superpowers.Independent);
        Assert.Equal("Hostile", BgsTime.Standing(-95));
        Assert.Equal("Unfriendly", BgsTime.Standing(-40));
        Assert.Equal("Neutral", BgsTime.Standing(0));
        Assert.Equal("Cordial", BgsTime.Standing(12.5));
        Assert.Equal("Friendly", BgsTime.Standing(42.5));
        Assert.Equal("Allied", BgsTime.Standing(91));
    }

    [Fact]
    public void Tick_and_powerplay_cycle()
    {
        var now = new DateTimeOffset(2026, 11, 26, 10, 0, 0, TimeSpan.Zero); // a Thursday
        Assert.Equal(new DateTimeOffset(2026, 11, 26, 8, 0, 0, TimeSpan.Zero), BgsTime.LastTick(now, 8));
        Assert.Equal(new DateTimeOffset(2026, 11, 25, 14, 0, 0, TimeSpan.Zero), BgsTime.LastTick(now, 14));
        Assert.Equal(new DateTimeOffset(2026, 11, 26, 7, 0, 0, TimeSpan.Zero), BgsTime.CycleStart(now));
        Assert.Equal(new DateTimeOffset(2026, 11, 19, 7, 0, 0, TimeSpan.Zero), BgsTime.CycleStart(now.AddHours(-4)));
        Assert.Equal(new DateTimeOffset(2026, 11, 26, 7, 0, 0, TimeSpan.Zero), BgsTime.CycleStart(now.AddDays(5)));
    }
}
