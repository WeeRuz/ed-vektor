using System.Net;
using System.Text;
using EdVektor.Services.Spansh;

namespace EdVektor.Services.Tests;

public class NeutronRouterTests
{
    private static HttpResponseMessage Answer(HttpStatusCode code, string body) => new(code) { Content = new StringContent(body) };

    // The shape Spansh's /api/results gives for a neutron job (range and efficiency come back as strings).
    private const string Result = """
        {"job":"C6CB-11F1","state":"completed","status":"ok","result":{"job":"C6CB-11F1","source_system":"Sol","destination_system":"Colonia",
          "distance":22000.47,"range":"50","efficiency":"60","total_jumps":2,"via":[],"system_jumps":[
          {"system":"Sol","id64":10477373803,"x":0,"y":0,"z":0,"distance_jumped":0,"distance_left":22000.47,"jumps":0,"neutron_star":false},
          {"system":"PSR J1752-2806","id64":"6408106016","x":-2.8,"y":-7.5,"z":295.4,"distance_jumped":295.5,"distance_left":21712.1,"jumps":10,"neutron_star":true},
          {"system":"Colonia","id64":3238296097059,"x":-9530.5,"y":-910.3,"z":19808.1,"distance_jumped":21712.1,"distance_left":0,"jumps":156,"neutron_star":false}
        ]}}
        """;

    [Fact]
    public void Sends_the_form_spansh_expects()
    {
        var form = SpanshPlotter.NeutronForm(new NeutronRequest(" Sol ", "Colonia", 50.123, 75, 6, ["Achenar", " ", "Shinrarta Dezhra"]));
        Assert.Equal(
            [("efficiency", "75"), ("range", "50.12"), ("from", "Sol"), ("to", "Colonia"), ("supercharge_multiplier", "6"),
             ("via", "Achenar"), ("via", "Shinrarta Dezhra")],
            form.Select(kv => (kv.Key, kv.Value)));
        Assert.Equal("1", SpanshPlotter.NeutronForm(new NeutronRequest("Sol", "Colonia", 50, Efficiency: 0))[0].Value);
    }

    [Fact]
    public async Task Plots_and_reads_the_waypoints()
    {
        var polls = 0;
        var http = new FakeHttp
        {
            Answer = r => r.Method == HttpMethod.Post
                ? Answer(HttpStatusCode.Accepted, """{"job":"C6CB-11F1","status":"queued"}""")
                : ++polls < 2 ? Answer(HttpStatusCode.Accepted, """{"job":"C6CB-11F1","status":"queued"}""") : Answer(HttpStatusCode.OK, Result),
        };
        var plotter = new SpanshPlotter(new HttpClient(http), new TestReporter()) { FirstPoll = TimeSpan.Zero };

        var route = await plotter.PlotAsync(new NeutronRequest("Sol", "Colonia", 50));

        Assert.Equal("https://spansh.co.uk/api/route", http.Requests[0].Request.RequestUri!.ToString());
        Assert.Contains("range=50", Encoding.UTF8.GetString(http.Requests[0].Body));
        Assert.Equal("https://spansh.co.uk/api/results/C6CB-11F1", http.Requests[1].Request.RequestUri!.ToString());
        Assert.Equal(2, route.Waypoints);
        Assert.Equal(166, route.Jumps);
        Assert.Equal(1, route.Neutrons);
        Assert.Equal(50, route.Range);
        Assert.Equal(60, route.Efficiency);
        Assert.Equal(6408106016, route.Stops[1].Id64);
        Assert.True(route.Stops[1].IsNeutron);
        Assert.Equal((-9530.5, -910.3, 19808.1), route.Stops[2].Position);
        Assert.Equal("https://spansh.co.uk/plotter/results/C6CB-11F1", route.WebUrl);
    }

    [Fact]
    public async Task Refuses_without_a_range()
    {
        var plotter = new SpanshPlotter(new HttpClient(new FakeHttp()), new TestReporter());
        await Assert.ThrowsAsync<PlotException>(() => plotter.PlotAsync(new NeutronRequest("Sol", "Colonia", 0)));
    }

    [Fact]
    public async Task Says_what_spansh_did_not_like()
    {
        var http = new FakeHttp { Answer = _ => Answer(HttpStatusCode.BadRequest, """{"error":"Could not find system \"Nowhere\""}""") };
        var plotter = new SpanshPlotter(new HttpClient(http), new TestReporter());
        var ex = await Assert.ThrowsAsync<PlotException>(() => plotter.PlotAsync(new NeutronRequest("Nowhere", "Colonia", 50)));
        Assert.Contains("Nowhere", ex.Message);
    }
}
