using System.Text.Json;

namespace EdVektor.Journal.Tests;

public class RouteTrackerTests
{
    private const string Route = """
        { "timestamp":"2026-11-20T18:00:00Z", "event":"NavRoute", "Route":[
          { "StarSystem":"Col 285 Sector AB-C d1", "SystemAddress":100, "StarPos":[0.0,0.0,0.0], "StarClass":"K" },
          { "StarSystem":"Boewnst AA-A h0", "SystemAddress":200, "StarPos":[30.0,40.0,0.0], "StarClass":"N" },
          { "StarSystem":"Boewnst KS-S c20-3", "SystemAddress":300, "StarPos":[30.0,40.0,60.0], "StarClass":"MS" },
          { "StarSystem":"Boewnst XY-Z e1", "SystemAddress":400, "StarPos":[30.0,40.0,100.0], "StarClass":"K_OrangeGiant" }
        ] }
        """;

    private static void Feed(RouteTracker t, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        t.Observe(root.GetProperty("event").GetString()!, root.GetProperty("timestamp").GetDateTimeOffset(), root);
    }

    private static string Jump(string name, long address, string time) =>
        $$"""{ "timestamp":"{{time}}", "event":"FSDJump", "StarSystem":"{{name}}", "SystemAddress":{{address}}, "StarPos":[0,0,0] }""";

    [Fact]
    public void Reads_the_route_file()
    {
        var (stops, time) = NavRouteFile.Parse(Route);
        Assert.Equal(4, stops.Count);
        Assert.Equal("Boewnst AA-A h0", stops[1].Name);
        Assert.Equal(200, stops[1].SystemAddress);
        Assert.Equal(50.0, stops[0].DistanceTo(stops[1])!.Value, 3);
        Assert.Equal(DateTimeOffset.Parse("2026-11-20T18:00:00Z"), time);
        Assert.Empty(NavRouteFile.Parse("""{ "timestamp":"2026-11-20T18:00:00Z", "event":"NavRouteClear", "Route":[] }""").Stops);
        Assert.Empty(NavRouteFile.Parse("not json").Stops);
    }

    [Fact]
    public void Knows_which_stars_can_be_scooped()
    {
        var (stops, _) = NavRouteFile.Parse(Route);
        Assert.True(stops[0].IsScoopable);
        Assert.False(stops[1].IsScoopable);
        Assert.True(stops[1].IsNeutron);
        Assert.False(stops[2].IsScoopable); // MS is an S-type, not M
        Assert.True(stops[3].IsScoopable);
        Assert.False(new RouteStop("x", null, "AeBe", null).IsScoopable);
        Assert.True(new RouteStop("x", null, "DA", null).IsWhiteDwarf);
    }

    [Fact]
    public void Follows_the_commander_along_the_game_route()
    {
        var t = new RouteTracker();
        Feed(t, Jump("Col 285 Sector AB-C d1", 100, "2026-11-20T17:50:00Z"));
        Feed(t, """{ "timestamp":"2026-11-20T18:00:00Z", "event":"NavRoute" }""");
        Assert.True(t.RouteFilePending);
        var (stops, time) = NavRouteFile.Parse(Route);
        Assert.True(t.ApplyRouteFile(stops, time));
        Assert.True(t.Active.IsGameRoute);
        Assert.Equal(0, t.CurrentIndex);
        Assert.Equal(3, t.Remaining.Count);

        Feed(t, Jump("Boewnst AA-A h0", 200, "2026-11-20T18:01:00Z"));
        Assert.Equal(1, t.CurrentIndex);
        Assert.Equal(["Boewnst KS-S c20-3", "Boewnst XY-Z e1"], t.Remaining.Select(s => s.Name));

        Feed(t, """{ "timestamp":"2026-11-20T18:05:00Z", "event":"NavRouteClear" }""");
        Assert.True(t.Active.IsEmpty);
    }

    [Fact]
    public void An_older_route_file_is_not_taken_for_a_new_route()
    {
        var t = new RouteTracker();
        Feed(t, """{ "timestamp":"2026-11-20T19:00:00Z", "event":"NavRoute" }""");
        var (stops, time) = NavRouteFile.Parse(Route); // 18:00
        Assert.False(t.ApplyRouteFile(stops, time));
        Assert.True(t.RouteFilePending);
    }

    [Fact]
    public void A_fed_route_takes_the_place_of_the_game_route_until_going_back()
    {
        var t = new RouteTracker();
        Feed(t, Route);
        var planned = new PlannedRoute("Spansh neutron plotter", [new RouteStop("A", 1, "K", null), new RouteStop("B", 2, "N", null)], null, false);
        t.Feed(planned);
        Assert.False(t.Active.IsGameRoute);
        Assert.Equal("Spansh neutron plotter", t.Active.Source);
        // Not on the planned route yet: every stop is ahead.
        Assert.Equal(2, t.Remaining.Count);
        // The game route keeps following the journal meanwhile.
        Feed(t, """{ "timestamp":"2026-11-20T18:05:00Z", "event":"NavRouteClear" }""");
        Assert.Equal("Spansh neutron plotter", t.Active.Source);
        t.BackToGameRoute();
        Assert.True(t.Active.IsGameRoute);
        Assert.True(t.Active.IsEmpty);
    }

    [Fact]
    public void Counts_visits_from_the_journal()
    {
        var t = new RouteTracker();
        Feed(t, Jump("Sol", 10477373803, "2026-01-01T10:00:00Z"));
        Feed(t, Jump("Alpha Centauri", 1, "2026-01-01T10:10:00Z"));
        Feed(t, Jump("Sol", 10477373803, "2026-02-01T10:00:00Z"));
        // Loading the game where you logged off is not a new visit.
        Feed(t, """{ "timestamp":"2026-02-02T10:00:00Z", "event":"Location", "StarSystem":"Sol", "SystemAddress":10477373803 }""");
        var sol = t.Visit(new RouteStop("Sol", 10477373803, "G", null));
        Assert.Equal(2, sol!.Count);
        Assert.Equal(DateTimeOffset.Parse("2026-02-01T10:00:00Z"), sol.Last);
        Assert.Null(t.Visit(new RouteStop("Colonia", 3238296097059, "F", null)));
        Assert.Equal("Sol", t.SystemName);
    }

    private static PlannedRoute TradeLoop(bool closed) => new("Market trade route",
    [
        new RouteStop("Alpha", 1, null, null, Trade: [new TradeAction(TradeKind.Buy, "Gold", 720, "Alpha Port")]),
        new RouteStop("Beta", 2, null, null, Trade: [new TradeAction(TradeKind.Sell, "Gold", 720), new TradeAction(TradeKind.Buy, "Tea")]),
        new RouteStop("Gamma", 3, null, null, Trade: [new TradeAction(TradeKind.Sell, "Tea")]),
        .. closed ? new[] { new RouteStop("Alpha", 1, null, null) } : [],
    ], null, false) { Loop = true };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_loop_keeps_every_stop_and_puts_the_one_reached_last(bool closed)
    {
        var t = new RouteTracker();
        t.Feed(TradeLoop(closed));
        Assert.Equal(["Alpha", "Beta", "Gamma"], t.Ahead.Select(a => a.Stop.Name)); // off the route: the lap from its start

        Feed(t, Jump("Alpha", 1, "2026-11-22T10:00:00Z"));
        Assert.Equal(["Beta", "Gamma"], t.Ahead.Select(a => a.Stop.Name));

        Feed(t, Jump("Beta", 2, "2026-11-22T10:10:00Z"));
        Assert.Equal(["Gamma", "Alpha"], t.Ahead.Select(a => a.Stop.Name));
        Assert.Equal(["Gamma", "Alpha"], t.Remaining.Select(s => s.Name));

        Feed(t, Jump("Gamma", 3, "2026-11-22T10:20:00Z"));
        Assert.Equal(["Alpha", "Beta"], t.Ahead.Select(a => a.Stop.Name));
        Assert.Equal(TradeKind.Buy, t.Ahead[0].Stop.Trade![0].Kind);
    }

    [Fact]
    public void Without_loop_the_route_ends()
    {
        var t = new RouteTracker();
        t.Feed(TradeLoop(false) with { Loop = false });
        Feed(t, Jump("Gamma", 3, "2026-11-22T10:20:00Z"));
        Assert.Empty(t.Remaining);
    }

    [Fact]
    public void A_fed_route_is_done_once_you_reach_its_last_system()
    {
        var t = new RouteTracker();
        Feed(t, Jump("Gamma", 3, "2026-11-22T09:00:00Z")); // been there before the route was made
        t.Feed(TradeLoop(false) with { Loop = false, Plotted = DateTimeOffset.Parse("2026-11-22T09:30:00Z") });
        Assert.False(t.FedRouteDone);

        Feed(t, Jump("Alpha", 1, "2026-11-22T10:00:00Z"));
        Feed(t, Jump("Beta", 2, "2026-11-22T10:10:00Z"));
        Assert.False(t.FedRouteDone);

        Feed(t, Jump("Gamma", 3, "2026-11-22T10:20:00Z"));
        Assert.True(t.FedRouteDone);

        t.Feed(TradeLoop(false) with { Plotted = DateTimeOffset.Parse("2026-11-22T09:30:00Z") });
        Assert.False(t.FedRouteDone); // a loop goes round for ever
    }

    private static string Target(string name, long address, string star, string time) =>
        $$"""{ "timestamp":"{{time}}", "event":"FSDTarget", "Name":"{{name}}", "SystemAddress":{{address}}, "StarClass":"{{star}}", "RemainingJumpsInRoute":3 }""";

    [Fact]
    public void The_fsd_target_is_kept_until_you_arrive_there()
    {
        var t = new RouteTracker();
        Feed(t, Jump("Cyoide AA-A c1-0", 1, "2026-10-15T20:00:00Z"));
        Feed(t, Target("Cyoide ED-P c7-1", 2, "K", "2026-10-15T20:01:00Z"));
        Assert.Equal("Cyoide ED-P c7-1", t.FsdTarget!.Name);
        Assert.Equal("K", t.FsdTarget.StarClass);
        // The game writes the next hop's target during the jump, before FSDJump: arriving keeps that one.
        Feed(t, Target("Cyoide IJ-N c8-0", 3, "M", "2026-10-15T20:02:00Z"));
        Feed(t, Jump("Cyoide ED-P c7-1", 2, "2026-10-15T20:02:10Z"));
        Assert.Equal("Cyoide IJ-N c8-0", t.FsdTarget!.Name);
        Feed(t, Jump("Cyoide IJ-N c8-0", 3, "2026-10-15T20:03:00Z"));
        Assert.Null(t.FsdTarget);
    }

    [Fact]
    public void Works_out_the_jump_pace_and_leaves_out_breaks()
    {
        var t = new RouteTracker();
        var time = DateTimeOffset.Parse("2026-12-06T18:00:00Z");
        Feed(t, Jump("A", 1, time.ToString("O")));
        Feed(t, Jump("B", 2, time.AddSeconds(50).ToString("O")));
        Assert.Null(t.JumpPace); // not enough jumps yet
        Feed(t, Jump("C", 3, time.AddSeconds(110).ToString("O")));      // 60 s
        Feed(t, Jump("D", 4, time.AddSeconds(165).ToString("O")));      // 55 s
        Feed(t, Jump("E", 5, time.AddMinutes(60).ToString("O")));       // an hour's break: left out
        Feed(t, Jump("F", 6, time.AddMinutes(60).AddSeconds(52).ToString("O"))); // 52 s
        Feed(t, Jump("G", 7, time.AddMinutes(60).AddSeconds(352).ToString("O"))); // a 5 min stop: in, but the median shrugs it off
        Assert.Equal(TimeSpan.FromSeconds(55), t.JumpPace);
        Assert.Equal(time.AddMinutes(60).AddSeconds(352), t.LastJump);
    }
}
