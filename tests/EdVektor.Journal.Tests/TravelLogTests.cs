using System.Text.Json;

namespace EdVektor.Journal.Tests;

public class TravelLogTests
{
    private static bool Feed(TravelLog log, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        return log.Observe(root.GetProperty("event").GetString()!, root.GetProperty("timestamp").GetDateTimeOffset(), root);
    }

    private static string Event(string name, string system, long address, double x, double z, string time = "2026-11-20T18:00:00Z") =>
        $$"""{ "timestamp":"{{time}}", "event":"{{name}}", "StarSystem":"{{system}}", "SystemAddress":{{address}}, "StarPos":[{{x}},0,{{z}}] }""";

    [Fact]
    public void Follows_jumps_in_order()
    {
        var log = new TravelLog();
        Assert.True(Feed(log, Event("Location", "Sol", 10, 0, 0)));
        Assert.True(Feed(log, Event("FSDJump", "Alpha Centauri", 11, 3, 4, "2026-11-20T18:05:00Z")));
        Assert.Equal(2, log.Points.Count);
        Assert.Equal(TravelKind.Arrival, log.Points[0].Kind);
        Assert.Equal(TravelKind.Jump, log.Points[1].Kind);
        Assert.Equal(5, log.Points[1].DistanceTo(log.Points[0]), 6);
        Assert.Equal("Alpha Centauri", log.Last?.Name);
    }

    [Fact]
    public void Loading_the_game_where_you_left_it_adds_nothing()
    {
        var log = new TravelLog();
        Feed(log, Event("FSDJump", "Sol", 10, 0, 0));
        Assert.False(Feed(log, Event("Location", "Sol", 10, 0, 0)));
        Assert.Single(log.Points);
    }

    [Fact]
    public void Turning_up_elsewhere_starts_a_new_leg_and_carriers_are_their_own_kind()
    {
        var log = new TravelLog();
        Feed(log, Event("FSDJump", "Sol", 10, 0, 0));
        Feed(log, Event("Location", "Colonia", 20, -9530.5, 19808.125));
        Feed(log, Event("CarrierJump", "Colonia", 20, -9530.5, 19808.125)); // docked on a carrier that did not move us
        Feed(log, Event("CarrierJump", "Eol Prou", 21, -9196, 19756));
        Assert.Equal([TravelKind.Jump, TravelKind.Arrival, TravelKind.Carrier], log.Points.Select(p => p.Kind));
    }

    [Fact]
    public void Ignores_events_without_a_position()
    {
        var log = new TravelLog();
        Assert.False(Feed(log, """{ "timestamp":"2026-11-20T18:00:00Z", "event":"FSDJump", "StarSystem":"Nowhere" }"""));
        Assert.False(Feed(log, """{ "timestamp":"2026-11-20T18:00:00Z", "event":"Scan", "StarSystem":"Sol", "StarPos":[0,0,0] }"""));
        Assert.Empty(log.Points);
    }

    [Fact]
    public void Knows_the_famous_places()
    {
        Assert.Equal(0, Galaxy.DistanceFromSol(0, 0, 0));
        Assert.InRange(Galaxy.DistanceFromSol(Galaxy.CoreX, Galaxy.CoreY, Galaxy.CoreZ), 25890, 25910);
        Assert.Contains(Galaxy.Landmarks, l => l.Name == "Beagle Point" && Galaxy.DistanceFromSol(l.X, l.Y, l.Z) > 65000);
    }
}

public class GalaxyRegionsTests
{
    [Fact]
    public void Finds_regions_and_their_borders()
    {
        // Two rows: region 1 on the left half, region 2 on the right; outside the map above.
        List<(int, int)> row = [(1024, 1), (1024, 2)];
        var map = GalaxyRegions.FromRows([row, row], [null, "Left", "Right"]);
        var x = GalaxyRegions.OriginX + 10 * GalaxyRegions.Cell;
        var z = GalaxyRegions.OriginZ + 0.5 * GalaxyRegions.Cell;
        Assert.Equal("Left", map.NameAt(x, z));
        Assert.Equal("Right", map.NameAt(GalaxyRegions.OriginX + 1500 * GalaxyRegions.Cell, z));
        Assert.Null(map.NameAt(x, GalaxyRegions.OriginZ + 5 * GalaxyRegions.Cell));
        Assert.Null(map.NameAt(GalaxyRegions.OriginX - 1, z));
        // The line between them, two rows high.
        Assert.Contains(map.Borders, b => b.X1 == b.X2 && Math.Abs(b.X1 - (GalaxyRegions.OriginX + 1024 * GalaxyRegions.Cell)) < 1e-6
            && Math.Abs(b.Z2 - b.Z1 - 2 * GalaxyRegions.Cell) < 1e-6);
        Assert.Equal(["Left", "Right"], map.Labels.Select(l => l.Name).Order());
    }

    [Fact]
    public void The_bundled_map_knows_where_Sol_is()
    {
        var map = GalaxyRegions.Get().GetAwaiter().GetResult();
        Assert.NotNull(map);
        Assert.Equal("Inner Orion Spur", map!.NameAt(0, 0));
        Assert.Equal("Galactic Centre", map.NameAt(Galaxy.CoreX, Galaxy.CoreZ));
        Assert.Equal(42, map.Labels.Count);
    }
}
