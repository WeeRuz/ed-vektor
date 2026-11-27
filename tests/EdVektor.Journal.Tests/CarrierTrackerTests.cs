using System.Text.Json;
using EdVektor.Journal.Carriers;

namespace EdVektor.Journal.Tests;

/// <summary>Made-up journal lines in the game's format (no carrier events are in the sample journals).</summary>
public class CarrierTrackerTests
{
    private const long Id = 3_716_323_840;
    private const long SquadId = 3_700_000_001;
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);

    private static bool Feed(CarrierTracker t, string json, DateTimeOffset? at = null)
    {
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        var ts = at ?? (e.TryGetProperty("timestamp", out var s) ? DateTimeOffset.Parse(s.GetString()!) : T0);
        return t.Observe(e.GetProperty("event").GetString()!, ts, e);
    }

    private const string Stats = """
        { "timestamp":"2026-11-20T12:00:00Z", "event":"CarrierStats", "CarrierID":3716323840, "CarrierType":"FleetCarrier", "Callsign":"KFK-L3V",
          "Name":"VEKTOR HAVEN", "DockingAccess":"squadronfriends", "AllowNotorious":false, "FuelLevel":812, "JumpRangeCurr":500.0,
          "JumpRangeMax":500.0, "PendingDecommission":false,
          "SpaceUsage":{ "TotalCapacity":25000, "Crew":1170, "Cargo":2400, "CargoSpaceReserved":300, "ShipPacks":0, "ModulePacks":4680, "FreeSpace":16450 },
          "Finance":{ "CarrierBalance":2815000000, "ReserveBalance":500000000, "AvailableBalance":2315000000, "ReservePercent":18,
            "TaxRate_rearm":10, "TaxRate_refuel":5, "TaxRate_repair":10, "TaxRate":0 },
          "Crew":[
            { "CrewRole":"Captain", "Activated":true, "Enabled":true, "CrewName":"Raphael Mendez" },
            { "CrewRole":"Refuel", "Activated":true, "Enabled":true, "CrewName":"Earnest Bender" },
            { "CrewRole":"Repair", "Activated":true, "Enabled":false, "CrewName":"Rolland Sparks" },
            { "CrewRole":"VistaGenomics", "Activated":false },
            { "CrewRole":"BlackMarket", "Activated":false } ],
          "ShipPacks":[], "ModulePacks":[ { "PackTheme":"Zorgon Peterson - Core Internals", "PackTier":1 } ] }
        """;

    private static string Request(string departs) =>
        $$"""{ "timestamp":"2026-11-20T12:10:00Z", "event":"CarrierJumpRequest", "CarrierType":"FleetCarrier", "CarrierID":3716323840, "SystemName":"Colonia", "Body":"Colonia 2", "SystemAddress":3238296097059, "BodyID":5, "DepartureTime":"{{departs}}" }""";

    private static CarrierTracker WithCarrier()
    {
        var t = new CarrierTracker();
        Feed(t, """{ "timestamp":"2026-11-20T11:59:00Z", "event":"Docked", "StationName":"KFK-L3V", "StationType":"FleetCarrier", "StarSystem":"Brestla", "SystemAddress":2415659059555, "MarketID":3716323840 }""");
        Feed(t, Stats);
        Feed(t, """{ "timestamp":"2026-11-20T12:00:01Z", "event":"Location", "Docked":true, "StationName":"KFK-L3V", "StationType":"FleetCarrier", "StarSystem":"Brestla", "SystemAddress":2415659059555, "MarketID":3716323840 }""");
        return t;
    }

    [Fact]
    public void Carrier_management_fills_in_everything()
    {
        var t = WithCarrier();
        var c = t.Personal!;
        Assert.Equal(CarrierKind.Personal, c.Kind);
        Assert.Equal("VEKTOR HAVEN", c.Title);
        Assert.Equal("KFK-L3V", c.Callsign);
        Assert.Equal(812, c.Fuel);
        Assert.Equal("Brestla", c.System);
        Assert.Equal("Squadron and friends", CarrierNames.Docking(c.DockingAccess));
        Assert.Equal(25000, c.Space.Total);
        Assert.Equal(8550, c.Space.Used);
        Assert.Equal(2_815_000_000, c.Bank.Balance);
        Assert.Equal(18, c.Bank.ReservePercent);
        Assert.Equal(5, c.Bank.Tariffs["refuel"]);
        Assert.Equal(0, c.Bank.Tariffs["general"]);
        Assert.Equal(5, c.Services.Count);
        Assert.True(c.Services.Single(s => s.Role == "Repair").Suspended);
        Assert.Equal("Vista Genomics", c.Services.Single(s => s.Role == "VistaGenomics").Name);
        Assert.Equal("Secure warehouse", c.Services.Single(s => s.Role == "BlackMarket").Name);
        Assert.Single(c.Packs);
        Assert.Null(t.Squadron);
        Assert.Empty(c.Jumps);
    }

    [Fact]
    public void Countdown_then_lockdown_then_arrival_aboard_then_cooldown()
    {
        var t = WithCarrier();
        Feed(t, Request("2026-11-20T12:25:00Z"));
        var c = t.Personal!;
        var notices = t.TakeNotices();
        Assert.Single(notices);
        Assert.Contains("Colonia", notices[0].Text);

        var at = new DateTimeOffset(2026, 11, 20, 12, 11, 0, TimeSpan.Zero);
        var timer = c.Timer(at)!;
        Assert.Equal(CarrierPhase.Countdown, timer.Phase);
        Assert.Equal("Colonia", timer.System);
        Assert.Equal("Colonia 2", timer.Body);
        Assert.Equal(TimeSpan.FromMinutes(14), timer.Left(at));
        Assert.Equal(1.0 / 15, timer.Progress(at), 3);

        Assert.Equal(CarrierPhase.Lockdown, c.Timer(new DateTimeOffset(2026, 11, 20, 12, 22, 0, TimeSpan.Zero))!.Phase);

        // Docked aboard: the journal writes CarrierJump when it arrives.
        Feed(t, """{ "timestamp":"2026-11-20T12:25:40Z", "event":"CarrierJump", "Docked":true, "StationName":"KFK-L3V", "StationType":"FleetCarrier", "MarketID":3716323840, "StarSystem":"Colonia", "SystemAddress":3238296097059, "Body":"Colonia 2", "BodyID":5 }""");
        Assert.Equal("Colonia", c.System);
        Assert.Null(c.PendingJump);
        var arrived = new DateTimeOffset(2026, 11, 20, 12, 25, 40, TimeSpan.Zero);
        var cool = c.Timer(arrived.AddSeconds(10))!;
        Assert.Equal(CarrierPhase.Cooldown, cool.Phase);
        Assert.False(cool.Estimated);
        Assert.Equal(arrived + CarrierTiming.Cooldown, cool.Ends);
        Assert.Null(c.Timer(arrived + CarrierTiming.Cooldown));

        var jump = Assert.Single(c.Jumps);
        Assert.Equal("Brestla", jump.From);
        Assert.Equal("Colonia 2", jump.Body);
        Assert.Single(t.TakeNotices());
    }

    [Fact]
    public void A_jump_not_seen_arriving_settles_from_its_departure()
    {
        var t = WithCarrier();
        Feed(t, Request("2026-11-20T12:25:00Z"));
        var c = t.Personal!;
        var departs = new DateTimeOffset(2026, 11, 20, 12, 25, 0, TimeSpan.Zero);
        var est = c.Timer(departs.AddSeconds(30))!;
        Assert.Equal(CarrierPhase.Cooldown, est.Phase);
        Assert.True(est.Estimated);

        t.Tick(departs + CarrierTiming.Cooldown + TimeSpan.FromSeconds(1));
        Assert.Equal("Colonia", c.System);
        Assert.Single(c.Jumps);
        Assert.Null(c.Timer(departs + CarrierTiming.Cooldown + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Cancelled_jump_leaves_nothing_to_count()
    {
        var t = WithCarrier();
        Feed(t, Request("2026-11-20T12:25:00Z"));
        Assert.True(Feed(t, """{ "timestamp":"2026-11-20T12:12:00Z", "event":"CarrierJumpCancelled", "CarrierType":"FleetCarrier", "CarrierID":3716323840 }"""));
        Assert.Null(t.Personal!.Timer(new DateTimeOffset(2026, 11, 20, 12, 13, 0, TimeSpan.Zero)));
        Assert.Contains(t.Personal.Log, l => l.Kind == CarrierLogKind.JumpCancelled);
    }

    [Fact]
    public void Carrier_location_in_the_new_system_marks_the_arrival()
    {
        var t = WithCarrier();
        Feed(t, Request("2026-11-20T12:25:00Z"));
        Feed(t, """{ "timestamp":"2026-11-20T12:26:00Z", "event":"CarrierLocation", "CarrierType":"FleetCarrier", "CarrierID":3716323840, "StarSystem":"Colonia", "SystemAddress":3238296097059, "BodyID":5 }""");
        var c = t.Personal!;
        Assert.Equal("Colonia", c.System);
        var timer = c.Timer(new DateTimeOffset(2026, 11, 20, 12, 27, 0, TimeSpan.Zero))!;
        Assert.Equal(CarrierPhase.Cooldown, timer.Phase);
        Assert.False(timer.Estimated);
    }

    [Fact]
    public void Money_tritium_orders_services_and_names_are_followed()
    {
        var t = WithCarrier();
        Feed(t, """{ "timestamp":"2026-11-20T12:30:00Z", "event":"CarrierBankTransfer", "CarrierType":"FleetCarrier", "CarrierID":3716323840, "Deposit":100000000, "PlayerBalance":5000000000, "CarrierBalance":2915000000 }""");
        Feed(t, """{ "timestamp":"2026-11-20T12:31:00Z", "event":"CarrierDepositFuel", "CarrierType":"FleetCarrier", "CarrierID":3716323840, "Amount":150, "Total":962 }""");
        Feed(t, """{ "timestamp":"2026-11-20T12:32:00Z", "event":"CarrierTradeOrder", "CarrierType":"FleetCarrier", "CarrierID":3716323840, "BlackMarket":false, "Commodity":"tritium", "PurchaseOrder":500, "Price":51000 }""");
        Feed(t, """{ "timestamp":"2026-11-20T12:33:00Z", "event":"CarrierTradeOrder", "CarrierType":"FleetCarrier", "CarrierID":3716323840, "BlackMarket":false, "Commodity":"gold", "Commodity_Localised":"Gold", "SaleOrder":200, "Price":48000 }""");
        Feed(t, """{ "timestamp":"2026-11-20T12:34:00Z", "event":"CarrierTradeOrder", "CarrierType":"FleetCarrier", "CarrierID":3716323840, "BlackMarket":false, "Commodity":"gold", "Commodity_Localised":"Gold", "CancelTrade":true }""");
        Feed(t, """{ "timestamp":"2026-11-20T12:35:00Z", "event":"CarrierCrewServices", "CarrierType":"FleetCarrier", "CarrierID":3716323840, "CrewRole":"VistaGenomics", "Operation":"Activate", "CrewName":"Dana Holt" }""");
        Feed(t, """{ "timestamp":"2026-11-20T12:36:00Z", "event":"CarrierCrewServices", "CarrierType":"FleetCarrier", "CarrierID":3716323840, "CrewRole":"Repair", "Operation":"Resume" }""");
        Feed(t, """{ "timestamp":"2026-11-20T12:37:00Z", "event":"CarrierDockingPermission", "CarrierType":"FleetCarrier", "CarrierID":3716323840, "DockingAccess":"all", "AllowNotorious":true }""");
        Feed(t, """{ "timestamp":"2026-11-20T12:38:00Z", "event":"CarrierNameChange", "CarrierType":"FleetCarrier", "CarrierID":3716323840, "Name":"FAR HORIZON", "Callsign":"KFK-L3V" }""");

        var c = t.Personal!;
        Assert.Equal(2_915_000_000, c.Bank.Balance);
        Assert.Equal(962, c.Fuel);
        var order = Assert.Single(c.Orders);
        Assert.Equal("Tritium", order.Name);
        Assert.Equal(500, order.Buying);
        Assert.Equal(51000, order.Price);
        Assert.True(c.Services.Single(s => s.Role == "VistaGenomics") is { Activated: true, Suspended: false, CrewName: "Dana Holt" });
        Assert.False(c.Services.Single(s => s.Role == "Repair").Suspended);
        Assert.Equal("all", c.DockingAccess);
        Assert.True(c.AllowNotorious);
        Assert.Equal("FAR HORIZON", c.Title);

        Assert.Contains(c.Log, l => l.Kind == CarrierLogKind.Bank && l.Credits == 100_000_000);
        Assert.Contains(c.Log, l => l.Kind == CarrierLogKind.Tritium && l.Text.Contains("150 t"));
        Assert.Contains(c.Log, l => l.Text == "Order for Gold cancelled");
        Assert.Contains(c.Log, l => l.Text == "Vista Genomics installed · Dana Holt");
    }

    [Fact]
    public void Decommission_completes_at_the_scrap_time_and_can_be_cancelled()
    {
        var t = WithCarrier();
        var scrap = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
        Feed(t, $$"""{ "timestamp":"2026-11-20T13:00:00Z", "event":"CarrierDecommission", "CarrierType":"FleetCarrier", "CarrierID":3716323840, "ScrapRefund":4850000000, "ScrapTime":{{scrap.ToUnixTimeSeconds()}} }""");
        var c = t.Personal!;
        Assert.True(c.PendingDecommission);
        Assert.False(c.IsDecommissioned(scrap.AddSeconds(-1)));
        Assert.True(c.IsDecommissioned(scrap));
        Assert.Empty(t.Active(scrap));
        Assert.Equal(4_850_000_000, c.Decommission!.Refund);

        Feed(t, """{ "timestamp":"2026-11-21T10:00:00Z", "event":"CarrierCancelDecommission", "CarrierType":"FleetCarrier", "CarrierID":3716323840 }""");
        Assert.False(c.PendingDecommission);
        Assert.Single(t.Active(scrap));
    }

    [Fact]
    public void A_new_carrier_starts_clean()
    {
        var t = WithCarrier();
        Feed(t, Request("2026-11-20T12:25:00Z"));
        Feed(t, """{ "timestamp":"2026-11-25T10:00:00Z", "event":"CarrierBuy", "CarrierType":"FleetCarrier", "CarrierID":3799999999, "BoughtAtMarket":128666762, "Location":"Shinrarta Dezhra", "SystemAddress":3932277478106, "Price":5000000000, "Variant":"CarrierDockA", "Callsign":"Q2K-12B" }""");
        var c = t.Personal!;
        Assert.Equal(3_799_999_999, c.Id);
        Assert.Equal("Q2K-12B", c.Title);
        Assert.Equal("Shinrarta Dezhra", c.System);
        Assert.Null(c.PendingJump);
        Assert.Empty(c.Jumps);
        Assert.Equal(0, c.Fuel);
        Assert.Equal(-5_000_000_000, Assert.Single(c.Log).Credits);
    }

    [Fact]
    public void Squadron_carrier_is_kept_apart_and_strangers_are_ignored()
    {
        var t = WithCarrier();
        Feed(t, $$"""{ "timestamp":"2026-11-20T14:00:00Z", "event":"CarrierStats", "CarrierID":{{SquadId}}, "CarrierType":"SquadronCarrier", "Callsign":"SQD-001", "Name":"THE PACK", "FuelLevel":2400, "JumpRangeCurr":500.0, "JumpRangeMax":500.0, "DockingAccess":"squadron", "AllowNotorious":false, "PendingDecommission":false }""");
        Assert.Equal("THE PACK", t.Squadron!.Title);
        Assert.Equal(2, t.Active(T0).Count);
        Assert.Equal("VEKTOR HAVEN", t.Personal!.Title);

        // Events of an older journal (no CarrierType) about the squadron carrier's id go to it.
        Feed(t, $$"""{ "timestamp":"2026-11-20T14:01:00Z", "event":"CarrierDepositFuel", "CarrierID":{{SquadId}}, "Amount":100, "Total":2500 }""");
        Assert.Equal(2500, t.Squadron.Fuel);
        Assert.Equal(812, t.Personal.Fuel);

        // Someone else's carrier: docked on it, it jumps.
        Assert.False(Feed(t, """{ "timestamp":"2026-11-20T15:00:00Z", "event":"CarrierJump", "Docked":true, "StationType":"FleetCarrier", "MarketID":3111111111, "StarSystem":"Sol", "SystemAddress":10477373803 }"""));
        Assert.False(Feed(t, """{ "timestamp":"2026-11-20T15:00:00Z", "event":"CarrierFinance", "CarrierType":"FleetCarrier", "CarrierID":3111111111, "CarrierBalance":1 }"""));
        Assert.Equal(2_815_000_000, t.Personal.Bank.Balance);
    }

    [Fact]
    public void Route_estimate_counts_the_running_timer_first()
    {
        var t = WithCarrier();
        var c = t.Personal!;
        var p = CarrierTiming.Prepare;
        var cd = CarrierTiming.Cooldown;
        Assert.Equal(TimeSpan.Zero, c.RouteEstimate(T0, 0));
        Assert.Equal(p * 3 + cd * 2, c.RouteEstimate(T0, 3));
        Feed(t, Request("2026-11-20T12:25:00Z"));
        var at = new DateTimeOffset(2026, 11, 20, 12, 15, 0, TimeSpan.Zero);
        Assert.Equal(TimeSpan.FromMinutes(10) + (p + cd) * 2, c.RouteEstimate(at, 3));
    }

    [Fact]
    public void Names_read_like_the_game()
    {
        Assert.Equal("Tritium depot", CarrierNames.Service("CarrierFuel"));
        Assert.Equal("Universal Cartographics", CarrierNames.Service("Exploration"));
        Assert.Equal("Some New Thing", CarrierNames.Service("SomeNewThing"));
        Assert.Equal("Pioneer Supplies", CarrierNames.Tariff("pioneersupplies"));
        Assert.Equal("Owner only", CarrierNames.Docking("none"));
        Assert.Equal("Tritium", CarrierNames.Commodity("tritium"));
    }
}
