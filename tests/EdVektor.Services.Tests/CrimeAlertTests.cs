using System.Text.Json;
using EdVektor.Journal.Crime;
using EdVektor.Services.Alerts;

namespace EdVektor.Services.Tests;

public class CrimeAlertTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    private static void Feed(CrimeTracker t, string json, int minutes = 0)
    {
        using var doc = JsonDocument.Parse(json);
        t.Observe(doc.RootElement.GetProperty("event").GetString()!, T0.AddMinutes(minutes), doc.RootElement);
    }

    private static CrimeTracker WithBounty()
    {
        var t = new CrimeTracker();
        Feed(t, """{ "event":"FSDJump", "StarSystem":"Santy", "SystemAddress":1, "ControllingPower":"Aisling Duval", "Factions":[ { "Name":"The Dark Wheel" } ] }""");
        Feed(t, """
            { "event":"CommitCrime", "CrimeType":"assault", "Jurisdictions":[
              { "Type":"Faction", "Name":"The Dark Wheel", "Bounty":4000, "Confirmed":true, "Hostile":true },
              { "Type":"Power", "Name":"Aisling Duval", "Bounty":1000, "Confirmed":true } ] }
            """, 1);
        return t;
    }

    [Fact]
    public void Arriving_where_a_faction_holds_a_bounty_warns()
    {
        var t = WithBounty();
        Feed(t, """{ "event":"FSDJump", "StarSystem":"Elsewhere", "SystemAddress":2, "Factions":[ { "Name":"The Dark Wheel" } ] }""", 5);
        var a = CrimeAlerts.Arrived(t, _ => true, T0);
        Assert.NotNull(a);
        Assert.Equal("Wanted here · Elsewhere", a.Title);
        Assert.Equal("The Dark Wheel 4,000 CR (hostile)", a.Text);
        Assert.Equal(AlertTone.Bad, a.Tone);
    }

    [Fact]
    public void Arriving_in_a_system_the_power_controls_warns()
    {
        var t = WithBounty();
        Feed(t, """{ "event":"FSDJump", "StarSystem":"Duval space", "SystemAddress":3, "ControllingPower":"Aisling Duval", "Factions":[ { "Name":"Others" } ] }""", 5);
        Assert.Equal("Warning. Wanted in Duval space by Aisling Duval.", CrimeAlerts.Arrived(t, _ => true, T0)?.Speech);
    }

    [Fact]
    public void Clean_systems_unconfirmed_bounties_and_switched_off_say_nothing()
    {
        var t = WithBounty();
        Feed(t, """{ "event":"FSDJump", "StarSystem":"Sol", "SystemAddress":4, "Factions":[ { "Name":"Mother Gaia" } ] }""", 5);
        Assert.Null(CrimeAlerts.Arrived(t, _ => true, T0));

        var u = new CrimeTracker();
        Feed(u, """{ "event":"FSDJump", "StarSystem":"Santy", "SystemAddress":1, "Factions":[ { "Name":"A" } ] }""");
        Feed(u, """{ "event":"CommitCrime", "CrimeType":"assault", "Jurisdictions":[ { "Type":"Faction", "Name":"A", "Bounty":4000, "Confirmed":false } ] }""", 1);
        Assert.Null(CrimeAlerts.Arrived(u, _ => true, T0));

        Feed(t, """{ "event":"FSDJump", "StarSystem":"Santy", "SystemAddress":1, "ControllingPower":"Aisling Duval", "Factions":[ { "Name":"The Dark Wheel" } ] }""", 6);
        Assert.Null(CrimeAlerts.Arrived(t, _ => false, T0));
    }
}
