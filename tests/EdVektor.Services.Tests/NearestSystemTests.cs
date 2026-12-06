using System.Net;
using System.Text;
using EdVektor.Services.Spansh;

namespace EdVektor.Services.Tests;

public class NearestSystemTests
{
    private static HttpResponseMessage Answer(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private const string Found = """{"system":{"name":"Prua Phoe AB-C d1-2","id64":81059840011,"x":-5000.5,"y":30.25,"z":25000,"distance":42.7}}""";

    [Fact]
    public async Task Finds_the_nearest_known_system()
    {
        var http = new FakeHttp { Answer = _ => Answer(HttpStatusCode.OK, Found) };
        var plotter = new SpanshPlotter(new HttpClient(http), new TestReporter()) { NearestRetry = TimeSpan.Zero };

        var near = await plotter.NearestAsync((-5010.125, 31, 25040.5));

        Assert.Equal("Prua Phoe AB-C d1-2", near.Name);
        Assert.Equal(81059840011, near.Id64);
        Assert.Equal(42.7, near.Distance);
        Assert.Equal((-5000.5, 30.25, 25000.0), near.Position);
        Assert.Equal("https://spansh.co.uk/api/nearest?x=-5010.125&y=31&z=25040.5", http.Requests[0].Request.RequestUri!.ToString());
    }

    [Fact]
    public async Task Tries_again_while_spansh_is_busy_then_gives_up_after_three()
    {
        var http = new FakeHttp { Answer = _ => Answer(HttpStatusCode.ServiceUnavailable, "") };
        var plotter = new SpanshPlotter(new HttpClient(http), new TestReporter()) { NearestRetry = TimeSpan.Zero };

        await Assert.ThrowsAsync<PlotException>(() => plotter.NearestAsync((0, 0, 0)));
        Assert.Equal(SpanshPlotter.NearestTries, http.Requests.Count);
    }

    [Fact]
    public async Task Gets_there_after_one_failure()
    {
        var calls = 0;
        var http = new FakeHttp
        {
            Answer = _ => ++calls == 1 ? throw new HttpRequestException("timeout") : Answer(HttpStatusCode.OK, Found),
        };
        var plotter = new SpanshPlotter(new HttpClient(http), new TestReporter()) { NearestRetry = TimeSpan.Zero };

        Assert.Equal("Prua Phoe AB-C d1-2", (await plotter.NearestAsync((0, 0, 0))).Name);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Says_when_no_system_is_known_near()
    {
        var http = new FakeHttp { Answer = _ => Answer(HttpStatusCode.OK, """{"system":null}""") };
        var plotter = new SpanshPlotter(new HttpClient(http), new TestReporter()) { NearestRetry = TimeSpan.Zero };

        var ex = await Assert.ThrowsAsync<PlotException>(() => plotter.NearestAsync((0, 0, 0)));
        Assert.Contains("no system near", ex.Message);
        Assert.Single(http.Requests);
    }
}
