using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using EdVektor.Services.Spansh;

namespace EdVektor.Services.Tests;

public class GalaxyPlotterTests
{
    private static JsonObject Loadout(string ship) =>
        (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", $"loadout-{ship}.json")))!;

    private static ShipProfile Ship(string ship) =>
        ShipProfile.FromLoadout(Loadout(ship), "ED Vektor", "1.2.3", out var problem) ?? throw new InvalidOperationException(problem);

    private static HttpResponseMessage Answer(HttpStatusCode code, string body) => new(code) { Content = new StringContent(body) };

    private const string Result = """
        {"job":"ABC-123","state":"completed","status":"ok","result":{"incomplete":false,"jumps":[
          {"name":"Sol","id64":10477373803,"x":0,"y":0,"z":0,"distance":0,"distance_to_destination":100,"fuel_in_tank":32,"fuel_used":0,
           "must_refuel":false,"has_neutron":false,"is_scoopable":true,"must_inject":false},
          {"name":"Jackson's Lighthouse","id64":"5031654888146","x":157,"y":-27,"z":-70,"distance":60.5,"distance_to_destination":39.5,
           "fuel_in_tank":28.1,"fuel_used":3.9,"must_refuel":false,"has_neutron":1,"is_scoopable":false,"must_inject":false},
          {"name":"Colonia","id64":3238296097059,"x":-9530,"y":-910,"z":19808,"distance":39.5,"distance_to_destination":0,
           "fuel_in_tank":32,"fuel_used":2.1,"must_refuel":true,"has_neutron":false,"is_scoopable":true,"must_inject":true}
        ]}}
        """;

    [Theory]
    [InlineData("int_hyperdrive_size5_class5", 5, 'A', false, 1050, 5.0)]
    [InlineData("int_hyperdrive_size6_class5", 6, 'A', false, 1800, 8.0)]
    [InlineData("int_hyperdrive_size2_class1", 2, 'E', false, 48, 0.6)]
    [InlineData("int_hyperdrive_overcharge_size5_class5", 5, 'A', true, 1175, 5.2)]
    [InlineData("int_hyperdrive_overcharge_size8_class5_overchargebooster_mkii", 8, 'A', true, 4670, 6.8)]
    public void Knows_the_drives(string item, int size, char rating, bool sco, double optimalMass, double maxFuel)
    {
        var fsd = FsdSpec.For(item);
        Assert.NotNull(fsd);
        Assert.Equal((size, rating, sco), (fsd.Size, fsd.Rating, fsd.Sco));
        Assert.Equal(optimalMass, fsd.OptimalMass);
        Assert.Equal(maxFuel, fsd.MaxFuelPerJump);
    }

    [Theory]
    [InlineData("int_fuelscoop_size5_class5")]
    [InlineData("int_hyperdrive_size9_class5")]
    [InlineData("int_hyperdrive_size5_class6")]
    [InlineData("int_hyperdrive_size5_class5_something")]
    public void Refuses_other_modules(string item) => Assert.Null(FsdSpec.For(item));

    [Theory]
    [InlineData("anaconda")]
    [InlineData("mandalay")]
    [InlineData("explorer_nx")]
    public void Reads_real_loadouts_and_gets_the_games_jump_range(string ship)
    {
        var s = Ship(ship);
        Assert.Equal(ship, s.Ship);
        Assert.NotNull(s.MaxJumpRange);
        // The game's MaxJumpRange: no cargo, just the fuel for the longest jump, and it leaves the reservoir out.
        Assert.InRange((s with { ReservoirSize = 0 }).JumpRange(s.Fsd.MaxFuelPerJump, 0), s.MaxJumpRange.Value - 0.05, s.MaxJumpRange.Value + 0.05);
        Assert.True(s.JumpRange(s.TankSize, 0) < s.MaxJumpRange.Value);
        Assert.True(s.JumpRange(s.TankSize, 50) < s.JumpRange(s.TankSize, 0));
    }

    [Fact]
    public void Uses_the_engineered_optimal_mass()
    {
        var s = Ship("anaconda");
        Assert.True(s.FsdEngineered);
        Assert.Equal(2709.532715, s.Fsd.OptimalMass, 3);
        Assert.Equal("6A", s.Fsd.Label);
        Assert.Equal("Star leaper", s.ShipName);
    }

    [Fact]
    public void Explains_a_ship_without_a_drive()
    {
        var loadout = Loadout("mandalay");
        var modules = (JsonArray)loadout["Modules"]!;
        foreach (var m in modules.OfType<JsonObject>().Where(m => (string?)m["Slot"] == "FrameShiftDrive").ToList()) modules.Remove(m);
        Assert.Null(ShipProfile.FromLoadout(loadout, "ED Vektor", "1.2.3", out var problem));
        Assert.Contains("Frame Shift Drive", problem);
    }

    [Fact]
    public void Sends_the_form_spansh_expects()
    {
        var s = Ship("anaconda");
        var form = GalaxyPlotter.Form(new GalaxyRequest(" Sol ", "Colonia", s, Cargo: 12, ReserveFuel: 2.5, AlreadySupercharged: false,
            Injections: InjectionUse.WhenRequired, ExcludeSecondary: true, Algorithm: GalaxyAlgorithm.Guided, MaxTimeSeconds: 120))
            .ToDictionary(kv => kv.Key, kv => kv.Value);

        Assert.Equal("Sol", form["source"]);
        Assert.Equal("Colonia", form["destination"]);
        Assert.Equal("12", form["cargo"]);
        Assert.Equal("2.5", form["reserve_size"]);
        Assert.Equal("1", form["use_supercharge"]);
        Assert.Equal("0", form["use_injections"]);
        Assert.Equal("1", form["use_injections_when_required"]);
        Assert.Equal("1", form["exclude_secondary"]);
        Assert.Equal("guided", form["algorithm"]);
        Assert.Equal("120", form["max_time"]);
        Assert.Equal("48", form["tank_size"]);
        Assert.Equal(s.BaseMass.ToString("R", System.Globalization.CultureInfo.InvariantCulture), form["base_mass"]);
        Assert.Equal("2709.532715", form["optimal_mass"]);

        var build = JsonNode.Parse(form["ship_build"])!.AsArray();
        Assert.Equal("ED Vektor", (string?)build[0]!["header"]!["appName"]);
        Assert.Equal("Loadout", (string?)build[0]!["data"]!["event"]);
    }

    [Fact]
    public async Task Submits_then_polls_until_the_route_is_ready()
    {
        var polls = 0;
        var http = new FakeHttp
        {
            Answer = r => r.Method == HttpMethod.Post
                ? Answer(HttpStatusCode.Accepted, """{"job":"ABC-123","status":"queued"}""")
                : ++polls < 3 ? Answer(HttpStatusCode.Accepted, """{"job":"ABC-123","status":"queued"}""") : Answer(HttpStatusCode.OK, Result),
        };
        var reporter = new TestReporter();
        var plotter = new GalaxyPlotter(new HttpClient(http), reporter) { FirstPoll = TimeSpan.Zero };

        var route = await plotter.PlotAsync(new GalaxyRequest("Sol", "Colonia", Ship("mandalay")));

        Assert.Equal(3, polls);
        Assert.Equal("https://spansh.co.uk/api/generic/route", http.Requests[0].Request.RequestUri!.ToString());
        Assert.Contains("source=Sol", Encoding.UTF8.GetString(http.Requests[0].Body));
        Assert.Equal("https://spansh.co.uk/api/results/ABC-123", http.Requests[1].Request.RequestUri!.ToString());
        Assert.Equal(4, reporter.Sent);

        Assert.Equal(2, route.JumpCount);
        Assert.Equal(100, route.Distance);
        Assert.Equal(1, route.RefuelStops);
        Assert.Equal(1, route.NeutronBoosts);
        Assert.Equal(1, route.Injections);
        Assert.Equal(5031654888146, route.Jumps[1].Id64);
        Assert.Equal((-9530.0, -910.0, 19808.0), route.Jumps[2].Position);
        Assert.EndsWith("/ABC-123", route.WebUrl);
    }

    [Fact]
    public async Task Says_what_spansh_did_not_like()
    {
        var http = new FakeHttp { Answer = _ => Answer(HttpStatusCode.BadRequest, """{"error":"Could not find starting system \"Nowhere\""}""") };
        var plotter = new GalaxyPlotter(new HttpClient(http), new TestReporter()) { FirstPoll = TimeSpan.Zero };

        var ex = await Assert.ThrowsAsync<PlotException>(() => plotter.PlotAsync(new GalaxyRequest("Nowhere", "Colonia", Ship("mandalay"))));
        Assert.Contains("Nowhere", ex.Message);
    }

    [Fact]
    public async Task Tells_when_the_job_expired()
    {
        var http = new FakeHttp
        {
            Answer = r => r.Method == HttpMethod.Post ? Answer(HttpStatusCode.Accepted, """{"job":"ABC-123"}""") : Answer(HttpStatusCode.NotFound, ""),
        };
        var plotter = new GalaxyPlotter(new HttpClient(http), new TestReporter()) { FirstPoll = TimeSpan.Zero };

        var ex = await Assert.ThrowsAsync<PlotException>(() => plotter.PlotAsync(new GalaxyRequest("Sol", "Colonia", Ship("mandalay"))));
        Assert.Contains("expired", ex.Message);
    }

    [Fact]
    public async Task Keeps_polling_through_a_busy_server_but_not_forever()
    {
        var clock = new TestClock(new DateTimeOffset(2026, 11, 21, 0, 0, 0, TimeSpan.Zero));
        var http = new FakeHttp
        {
            Answer = r =>
            {
                if (r.Method == HttpMethod.Post) return Answer(HttpStatusCode.Accepted, """{"job":"ABC-123"}""");
                clock.Now += TimeSpan.FromSeconds(20);
                return Answer(HttpStatusCode.ServiceUnavailable, "");
            },
        };
        var plotter = new GalaxyPlotter(new HttpClient(http), new TestReporter(), clock) { FirstPoll = TimeSpan.Zero };

        var ex = await Assert.ThrowsAsync<PlotException>(() =>
            plotter.PlotAsync(new GalaxyRequest("Sol", "Colonia", Ship("mandalay"), MaxTimeSeconds: 30)));
        Assert.Contains("too long", ex.Message);
        Assert.InRange(http.Requests.Count, 6, 9);
    }

    [Fact]
    public async Task Says_when_spansh_can_not_be_reached()
    {
        var http = new FakeHttp { Answer = _ => throw new HttpRequestException("No such host") };
        var reporter = new TestReporter();
        var plotter = new GalaxyPlotter(new HttpClient(http), reporter);

        var ex = await Assert.ThrowsAsync<PlotException>(() => plotter.PlotAsync(new GalaxyRequest("Sol", "Colonia", Ship("mandalay"))));
        Assert.Contains("could not be reached", ex.Message);
        Assert.Single(reporter.Failures);
    }
}
