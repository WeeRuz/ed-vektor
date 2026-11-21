using System.Net;
using EdVektor.Services.Spansh;

namespace EdVektor.Services.Tests;

public class RichesTests
{
    private static HttpResponseMessage Answer(HttpStatusCode code, string body) => new(code) { Content = new StringContent(body) };

    // The result of a riches job is the list of systems itself.
    private const string Result = """
        {"job":"RR-1","state":"completed","status":"ok","result":[
          {"name":"Sol","id64":10477373803,"x":0,"y":0,"z":0,"jumps":0,"bodies":[]},
          {"name":"Wolf 359","id64":"8064813233","x":3.9,"y":6.5,"z":-2,"jumps":2,"bodies":[
            {"name":"Wolf 359 A 1","id64":1,"type":"Planet","subtype":"Earth-like world","is_terraformable":false,"distance_to_arrival":512.3,
             "estimated_scan_value":270000,"estimated_mapping_value":1100000},
            {"name":"Wolf 359 2","id64":2,"type":"Planet","subtype":"High metal content world","is_terraformable":true,"distance_to_arrival":12,
             "estimated_scan_value":160000,"estimated_mapping_value":"650000"}]}
        ]}
        """;

    [Fact]
    public void Sends_the_form_spansh_expects()
    {
        var loop = SpanshPlotter.RichesForm(new RichesRequest(" Sol ", null, 61.234));
        Assert.Equal(
            [("from", "Sol"), ("range", "61.23"), ("radius", "25"), ("max_results", "100"), ("max_distance", "50000"), ("min_value", "100000"),
             ("use_mapping_value", "0"), ("avoid_thargoids", "1"), ("loop", "1")],
            loop.Select(kv => (kv.Key, kv.Value)));

        var rocky = SpanshPlotter.RichesForm(new RichesRequest("Sol", "Colonia", 50, RichesKind.RockyMetal, MinValue: 500_000, UseMappingValue: true));
        var pairs = rocky.Select(kv => (kv.Key, kv.Value)).ToList();
        Assert.Contains(("to", "Colonia"), pairs);
        Assert.Contains(("loop", "0"), pairs);
        Assert.Contains(("min_value", "1"), pairs); // the specialised routes take any value
        Assert.Contains(("use_mapping_value", "1"), pairs);
        Assert.Equal(["Rocky body", "High metal content world"], pairs.Where(p => p.Key == "body_types").Select(p => p.Value));
    }

    [Fact]
    public async Task Plots_and_reads_the_systems_and_bodies()
    {
        var http = new FakeHttp
        {
            Answer = r => r.Method == HttpMethod.Post ? Answer(HttpStatusCode.Accepted, """{"job":"RR-1","status":"queued"}""") : Answer(HttpStatusCode.OK, Result),
        };
        var plotter = new SpanshPlotter(new HttpClient(http), new TestReporter()) { FirstPoll = TimeSpan.Zero };

        var route = await plotter.PlotAsync(new RichesRequest("Sol", null, 50, RichesKind.EarthLike));

        Assert.Equal("https://spansh.co.uk/api/riches/route", http.Requests[0].Request.RequestUri!.ToString());
        Assert.Equal(2, route.Systems.Count);
        Assert.Equal(2, route.Bodies);
        Assert.Equal(2, route.Jumps);
        Assert.Equal(1_750_000, route.Value);
        var wolf = route.Systems[1];
        Assert.Equal(8064813233, wolf.Id64);
        Assert.Equal("Earth-like world", wolf.Bodies[0].Type);
        Assert.True(wolf.Bodies[1].IsTerraformable);
        Assert.Equal(650_000, wolf.Bodies[1].Value);
        Assert.Equal("https://spansh.co.uk/earth/results/RR-1", route.WebUrl);
    }

    [Fact]
    public async Task Says_when_nothing_is_worth_the_trip()
    {
        var http = new FakeHttp
        {
            Answer = r => r.Method == HttpMethod.Post ? Answer(HttpStatusCode.Accepted, """{"job":"RR-2"}""") : Answer(HttpStatusCode.OK, """{"job":"RR-2","result":[]}"""),
        };
        var plotter = new SpanshPlotter(new HttpClient(http), new TestReporter()) { FirstPoll = TimeSpan.Zero };
        var ex = await Assert.ThrowsAsync<PlotException>(() => plotter.PlotAsync(new RichesRequest("Sol", null, 50)));
        Assert.Contains("radius", ex.Message);
    }
}
