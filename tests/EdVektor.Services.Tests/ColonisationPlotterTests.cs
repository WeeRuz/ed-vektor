using System.Net;
using System.Text;
using EdVektor.Services.Spansh;

namespace EdVektor.Services.Tests;

public class ColonisationPlotterTests
{
    private static HttpResponseMessage Answer(HttpStatusCode code, string body) => new(code) { Content = new StringContent(body) };

    // The shape read from Spansh's own site (not checked live): a colonised start, one system to claim, the target.
    private const string Result = """
        {"job":"COL-1","state":"completed","status":"ok","result":{"jumps":[
          {"name":"HIP 21991","id64":111,"x":-30.5,"y":-12.25,"z":-120,"distance":0,"distance_to_destination":27.1,"body_count":12,"estimated_scan_value":1500000},
          {"name":"Col 285 Sector KZ-C b14-3","id64":333,"x":-41,"y":-20.5,"z":-131.25,"distance":14.8,"distance_to_destination":12.4,"body_count":"7"},
          {"name":"HIP 22460","id64":"444","x":-35,"y":-15,"z":-125,"distance":12.4,"distance_to_destination":0,"must_refuel":false}
        ]}}
        """;

    [Fact]
    public void Sends_the_form_spansh_expects()
    {
        Assert.Equal([("source_system", "Sol"), ("destination_system", "HIP 22460")],
            SpanshPlotter.ColonisationForm(new ColonisationRequest(" Sol ", " HIP 22460 ")).Select(kv => (kv.Key, kv.Value)));
        Assert.Equal("", SpanshPlotter.ColonisationForm(new ColonisationRequest(null, "HIP 22460"))[0].Value);
    }

    [Fact]
    public async Task Plots_a_chain_of_claims()
    {
        var http = new FakeHttp
        {
            Answer = r => r.Method == HttpMethod.Post ? Answer(HttpStatusCode.Accepted, """{"job":"COL-1","status":"queued"}""") : Answer(HttpStatusCode.OK, Result),
        };
        var plotter = new SpanshPlotter(new HttpClient(http), new TestReporter()) { FirstPoll = TimeSpan.Zero };

        var route = await plotter.PlotAsync(new ColonisationRequest(null, "HIP 22460"));

        Assert.Equal("https://spansh.co.uk/api/colonisation/route", http.Requests[0].Request.RequestUri!.ToString());
        Assert.Contains("destination_system=HIP+22460", Encoding.UTF8.GetString(http.Requests[0].Body));
        Assert.Equal(["HIP 21991", "Col 285 Sector KZ-C b14-3", "HIP 22460"], route.Hops.Select(h => h.Name));
        Assert.Equal(2, route.Claims);
        Assert.Equal(27.2, route.Distance, 3);
        Assert.Equal(12, route.Hops[0].Bodies);
        Assert.Equal(7, route.Hops[1].Bodies);
        Assert.Equal(1_500_000, route.Hops[0].ScanValue);
        Assert.Equal(444, route.Hops[2].Id64);
        Assert.Equal((-41.0, -20.5, -131.25), route.Hops[1].Position);
        Assert.Equal("https://spansh.co.uk/colonisation/results/COL-1", route.WebUrl);
    }

    [Fact]
    public async Task Takes_the_neutron_plotters_names_too()
    {
        var body = """{"job":"COL-2","status":"ok","result":{"system_jumps":[{"system":"A","distance_jumped":0,"distance_left":10},{"system":"B","distance_jumped":10,"distance_left":0}]}}""";
        var http = new FakeHttp { Answer = r => r.Method == HttpMethod.Post ? Answer(HttpStatusCode.Accepted, """{"job":"COL-2"}""") : Answer(HttpStatusCode.OK, body) };
        var plotter = new SpanshPlotter(new HttpClient(http), new TestReporter()) { FirstPoll = TimeSpan.Zero };
        var route = await plotter.PlotAsync(new ColonisationRequest("A", "B"));
        Assert.Equal(["A", "B"], route.Hops.Select(h => h.Name));
        Assert.Equal(10, route.Hops[1].Distance);
    }

    [Fact]
    public async Task Needs_a_target()
    {
        var plotter = new SpanshPlotter(new HttpClient(new FakeHttp()), new TestReporter());
        await Assert.ThrowsAsync<PlotException>(() => plotter.PlotAsync(new ColonisationRequest("Sol", " ")));
    }
}
