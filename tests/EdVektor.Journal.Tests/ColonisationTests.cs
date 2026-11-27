using System.Text.Json;

namespace EdVektor.Journal.Tests;

public class ColonisationTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private static bool Feed(ColonisationTracker t, string json, double hours = 0)
    {
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        return t.Observe(e.GetProperty("event").GetString()!, T0.AddHours(hours), e);
    }

    private const string Jump = """
        { "event":"FSDJump", "StarSystem":"Col 285 Sector AB-C d1", "SystemAddress":12345, "StarPos":[10.0,20.0,30.0] }
        """;

    private const string DockShip = """
        { "event":"Docked", "StationName":"$EXT_PANEL_ColonisationShip; Hind's Pride", "StationType":"SurfaceStation",
          "StarSystem":"Col 285 Sector AB-C d1", "SystemAddress":12345, "MarketID":3700000001 }
        """;

    private const string DockSite = """
        { "event":"Docked", "StationName":"Orbital Construction Site: Vektor Reach", "StationType":"SpaceConstructionDepot",
          "StarSystem":"Col 285 Sector AB-C d1", "SystemAddress":12345, "MarketID":3700000002 }
        """;

    private static string Depot(long id, double progress, long steelProvided, bool complete = false) => $$"""
        { "event":"ColonisationConstructionDepot", "MarketID":{{id}}, "ConstructionProgress":{{progress.ToString(System.Globalization.CultureInfo.InvariantCulture)}},
          "ConstructionComplete":{{(complete ? "true" : "false")}}, "ConstructionFailed":false,
          "ResourcesRequired":[
            { "Name":"$steel_name;", "Name_Localised":"Steel", "RequiredAmount":5000, "ProvidedAmount":{{steelProvided}}, "Payment":1250 },
            { "Name":"$aluminium_name;", "Name_Localised":"Aluminium", "RequiredAmount":2000, "ProvidedAmount":2000, "Payment":3239 },
            { "Name":"$liquidoxygen_name;", "Name_Localised":"Liquid oxygen", "RequiredAmount":1500, "ProvidedAmount":0, "Payment":1900 }
          ] }
        """;

    [Fact]
    public void Depot_snapshot_while_docked_places_the_depot()
    {
        var t = new ColonisationTracker();
        Feed(t, Jump);
        Feed(t, DockShip);
        Assert.True(Feed(t, Depot(3700000001, 0.25, 1000), 0.1));
        var d = t.Depots[3700000001];
        Assert.Equal("Hind's Pride", d.Station);
        Assert.Equal("Col 285 Sector AB-C d1", d.System);
        Assert.Equal(12345, d.SystemAddress);
        Assert.Equal(DepotKind.ColonisationShip, d.Kind);
        Assert.Equal((10.0, 20.0, 30.0), d.Position);
        Assert.Equal(0.25, d.Progress);
        Assert.Equal(8500, d.RequiredTons);
        Assert.Equal(4000 + 1500, d.RemainingTons);
        Assert.Equal("steel", d.Resources[0].Symbol);
        Assert.Equal("Steel", d.Resources[0].Name);
        Assert.True(d.Resources[1].IsDone);
        Assert.Equal(4000 * 1250 + 1500 * 1900, d.RemainingPayment);
        Assert.Same(d, t.DockedDepot);
    }

    [Fact]
    public void Snapshot_of_a_depot_you_are_not_docked_at_is_ignored_unless_known()
    {
        var t = new ColonisationTracker();
        Feed(t, Jump);
        Assert.False(Feed(t, Depot(3700000001, 0.25, 1000)));
        Assert.Empty(t.Depots);

        Feed(t, DockShip);
        Feed(t, Depot(3700000001, 0.25, 1000));
        Feed(t, """{ "event":"Undocked", "MarketID":3700000001 }""");
        // Still known: a later snapshot (e.g. from a carrier's depot screen) updates it.
        Assert.True(Feed(t, Depot(3700000001, 0.5, 3000), 1));
        Assert.Equal(0.5, t.Depots[3700000001].Progress);
        Assert.Null(t.DockedDepot);
    }

    [Fact]
    public void Contribution_counts_as_yours_and_moves_the_list_on()
    {
        var t = new ColonisationTracker();
        Feed(t, Jump);
        Feed(t, DockSite);
        Feed(t, Depot(3700000002, 0.1, 0));
        var d = t.Depots[3700000002];
        Assert.Equal(DepotKind.Orbital, d.Kind);
        Assert.Equal("Orbital Construction Site: Vektor Reach", d.Station);
        Assert.Equal(Involvement.Visited, t.InvolvementOf(d));

        Assert.True(Feed(t, """
            { "event":"ColonisationContribution", "MarketID":3700000002,
              "Contributions":[ { "Name":"$Steel_name;", "Name_Localised":"Steel", "Amount":720 },
                                { "Name":"$LiquidOxygen_name;", "Name_Localised":"Liquid oxygen", "Amount":80 } ] }
            """, 0.2));
        Assert.Equal(Involvement.Contributed, t.InvolvementOf(d));
        Assert.Equal(800, d.DeliveredTons);
        Assert.Equal(720, d.Delivered["steel"]);
        Assert.Equal(5000 - 720, d.Resources.First(r => r.Symbol == "steel").Remaining);
        Assert.Equal(2, t.Deliveries.Count);
        Assert.Equal("Vektor Reach", t.Deliveries[0].Station.Replace("Orbital Construction Site: ", ""));
        Assert.Equal("Col 285 Sector AB-C d1", t.Deliveries[0].System);
        Assert.Single(t.Active(T0.AddHours(1)));
    }

    [Fact]
    public void Claim_makes_depots_in_the_system_yours_until_released()
    {
        var t = new ColonisationTracker();
        Feed(t, """{ "event":"ColonisationSystemClaim", "StarSystem":"Col 285 Sector AB-C d1", "SystemAddress":12345 }""");
        Feed(t, """{ "event":"ColonisationBeaconDeployed", "StarSystem":"Col 285 Sector AB-C d1", "SystemAddress":12345 }""", 2);
        Feed(t, Jump, 3);
        Feed(t, DockShip, 3);
        Feed(t, Depot(3700000001, 0, 0), 3);
        var d = t.Depots[3700000001];
        Assert.Equal(Involvement.Claimed, t.InvolvementOf(d));
        var claim = Assert.Single(t.Claims);
        Assert.Equal(T0.AddHours(2), claim.BeaconDeployed);

        Feed(t, """{ "event":"ColonisationSystemClaimRelease", "StarSystem":"Col 285 Sector AB-C d1", "SystemAddress":12345 }""", 4);
        Assert.True(claim.IsReleased);
        Assert.Equal(Involvement.Visited, t.InvolvementOf(d));
    }

    [Fact]
    public void Beacon_without_names_uses_the_current_system()
    {
        var t = new ColonisationTracker();
        Feed(t, Jump);
        Assert.True(Feed(t, """{ "event":"ColonisationBeaconDeployed" }"""));
        var claim = Assert.Single(t.Claims);
        Assert.Equal("Col 285 Sector AB-C d1", claim.System);
        Assert.Equal(12345, claim.SystemAddress);
    }

    [Fact]
    public void Finished_and_stale_depots_are_not_active()
    {
        var t = new ColonisationTracker();
        Feed(t, """{ "event":"ColonisationSystemClaim", "StarSystem":"Col 285 Sector AB-C d1", "SystemAddress":12345 }""");
        Feed(t, Jump);
        Feed(t, DockShip);
        Feed(t, Depot(3700000001, 1, 5000, complete: true));
        Feed(t, DockSite, 1);
        Feed(t, Depot(3700000002, 0.3, 100), 1);
        Assert.True(t.Depots[3700000001].IsFinished);
        var active = t.Active(T0.AddDays(1)).ToList();
        Assert.Equal(3700000002, Assert.Single(active).MarketId);
        Assert.True(t.Depots[3700000002].IsStale(T0.AddDays(29)));
        Assert.Empty(t.Active(T0.AddDays(29)));
    }

    [Fact]
    public void Delivery_before_any_snapshot_keeps_the_depot()
    {
        var t = new ColonisationTracker();
        Feed(t, Jump);
        Feed(t, DockSite);
        Feed(t, """
            { "event":"ColonisationContribution", "MarketID":3700000002,
              "Contributions":[ { "Name":"$Steel_name;", "Name_Localised":"Steel", "Amount":100 } ] }
            """);
        var d = t.Depots[3700000002];
        Assert.Equal(100, d.DeliveredTons);
        Assert.Empty(d.Resources);
        Assert.Equal(Involvement.Contributed, t.InvolvementOf(d));
    }

    [Theory]
    [InlineData("$EXT_PANEL_ColonisationShip; Hind's Pride", "Hind's Pride")]
    [InlineData("$EXT_PANEL_ColonisationShip;", "Colonisation Ship")]
    [InlineData("Planetary Construction Site: Ridge", "Planetary Construction Site: Ridge")]
    public void Station_names_are_cleaned(string raw, string clean) => Assert.Equal(clean, ColonisationTracker.CleanStation(raw));

    [Theory]
    [InlineData("$EXT_PANEL_ColonisationShip; X", "SurfaceStation", DepotKind.ColonisationShip)]
    [InlineData("Orbital Construction Site: X", "SpaceConstructionDepot", DepotKind.Orbital)]
    [InlineData("Planetary Construction Site: X", "PlanetaryConstructionDepot", DepotKind.Surface)]
    [InlineData("Planetary Construction Site: X", null, DepotKind.Surface)]
    [InlineData("Jameson Memorial", "Orbis", DepotKind.Unknown)]
    public void Depot_kind_from_the_dock(string station, string? type, DepotKind kind) => Assert.Equal(kind, ColonisationTracker.KindOf(station, type));
}
