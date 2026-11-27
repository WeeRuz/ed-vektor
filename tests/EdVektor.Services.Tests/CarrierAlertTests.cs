using System.Text.Json;
using EdVektor.Journal.Carriers;
using EdVektor.Services.Alerts;

namespace EdVektor.Services.Tests;

public class CarrierAlertTests
{
    private static readonly DateTimeOffset Departs = new(2026, 11, 20, 12, 25, 0, TimeSpan.Zero);

    private static void Feed(CarrierTracker t, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        t.Observe(e.GetProperty("event").GetString()!, DateTimeOffset.Parse(e.GetProperty("timestamp").GetString()!), e);
    }

    private static CarrierTracker Scheduled()
    {
        var t = new CarrierTracker();
        Feed(t, """{ "timestamp":"2026-11-20T12:00:00Z", "event":"CarrierStats", "CarrierID":7, "CarrierType":"FleetCarrier", "Callsign":"KFK-L3V", "Name":"VEKTOR HAVEN", "FuelLevel":800 }""");
        Feed(t, """{ "timestamp":"2026-11-20T12:10:00Z", "event":"CarrierJumpRequest", "CarrierType":"FleetCarrier", "CarrierID":7, "SystemName":"Colonia", "SystemAddress":99, "DepartureTime":"2026-11-20T12:25:00Z" }""");
        return t;
    }

    [Fact]
    public void Jump_soon_is_told_once_five_minutes_before()
    {
        var t = Scheduled();
        var alerts = new CarrierAlerts();
        Assert.Empty(alerts.Check(t.Active(Departs), _ => true, Departs.AddMinutes(-6)));
        var soon = Assert.Single(alerts.Check(t.Active(Departs), _ => true, Departs.AddMinutes(-5)));
        Assert.Equal(AlertKind.CarrierJumpSoon, soon.Kind);
        Assert.Equal("Carrier jumps to Colonia in 5 minutes. Lockdown soon.", soon.Speech);
        Assert.Empty(alerts.Check(t.Active(Departs), _ => true, Departs.AddMinutes(-4)));
    }

    [Fact]
    public void Arrival_aboard_then_ready_after_the_cooldown()
    {
        var t = Scheduled();
        var alerts = new CarrierAlerts();
        alerts.Check(t.Active(Departs), _ => true, Departs.AddMinutes(-5));
        Feed(t, """{ "timestamp":"2026-11-20T12:25:40Z", "event":"CarrierJump", "Docked":true, "MarketID":7, "StarSystem":"Colonia", "SystemAddress":99 }""");
        var arrived = Departs.AddSeconds(40);
        var a = Assert.Single(alerts.Check(t.Active(arrived), _ => true, arrived));
        Assert.Equal(AlertKind.CarrierArrived, a.Kind);
        Assert.Empty(alerts.Check(t.Active(arrived), _ => true, arrived.AddMinutes(4)));
        var ready = Assert.Single(alerts.Check(t.Active(arrived), _ => true, arrived + CarrierTiming.Cooldown));
        Assert.Equal(AlertKind.CarrierReady, ready.Kind);
        Assert.Empty(alerts.Check(t.Active(arrived), _ => true, arrived + CarrierTiming.Cooldown + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Quiet_first_look_and_switched_off_kinds_say_nothing()
    {
        var t = Scheduled();
        var alerts = new CarrierAlerts();
        Assert.Empty(alerts.Check(t.Active(Departs), _ => true, Departs.AddMinutes(-3), quiet: true));
        Assert.Empty(alerts.Check(t.Active(Departs), _ => true, Departs.AddMinutes(-2)));
        var other = new CarrierAlerts();
        Assert.Empty(other.Check(t.Active(Departs), k => k != AlertKind.CarrierJumpSoon, Departs.AddMinutes(-2)));
    }
}
