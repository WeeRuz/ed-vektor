using System.Net;
using EdVektor.Journal;
using EdVektor.Services;
using EdVektor.Services.Systems;

namespace EdVektor.Services.Tests;

public class SystemLookupTests
{
    private const string EdsmSol = """
        {"id":27,"id64":10477373803,"name":"Sol","url":"https://www.edsm.net/en/system/bodies/id/27/name/Sol","bodyCount":40,
         "bodies":[
          {"id":1,"bodyId":0,"name":"Sol","type":"Star","subType":"G (White-Yellow) Star","isMainStar":true,
           "discovery":{"commander":"Zulu Romeo","date":"2014-11-18 18:21:43"}},
          {"id":2,"bodyId":1,"name":"Mercury","type":"Planet","discovery":{"commander":"Jameson","date":"2015-01-01 00:00:00"}},
          {"id":3,"bodyId":2,"name":"Venus","type":"Planet"},
          {"id":4,"name":"Sol Belt","type":"Belt"}
         ]}
        """;

    private static ServiceConfig Lookups(bool edsm = true, bool spansh = true) =>
        ServiceConfig.Off(SoftwareIdentity.Create("1.0.0")) with { EdsmLookups = edsm, SpanshLookups = spansh };

    private static HttpResponseMessage Answer(HttpStatusCode code, string body) => new(code) { Content = new StringContent(body) };

    private static readonly RouteStop Sol = new("Sol", 10477373803, "G", null);
    private static readonly RouteStop Lost = new("Boewnst KS-S c20-3", 999, "M", null);

    [Fact]
    public void Reads_edsm_bodies_and_the_discoverer()
    {
        var info = SystemLookup.ParseEdsm(EdsmSol)!;
        Assert.True(info.Known);
        Assert.Equal(3, info.Bodies); // the belt is not a body
        Assert.Equal(2, info.BodiesWithDiscoverer);
        Assert.Equal(40, info.BodyCount);
        Assert.Equal("Zulu Romeo", info.Discoverer);
        Assert.Equal(new DateTimeOffset(2014, 11, 18, 18, 21, 43, TimeSpan.Zero), info.Discovered);

        Assert.False(SystemLookup.ParseEdsm("[]")!.Known);
        Assert.False(SystemLookup.ParseEdsm("{}")!.Known);
        Assert.Null(SystemLookup.ParseEdsm("<html>"));
    }

    [Fact]
    public void Reads_spansh_records()
    {
        const string hits = """{"count":2,"results":[{"name":"Sol","id64":1,"body_count":3},{"name":"Sol","id64":10477373803,"body_count":40,"updated_at":"2026-11-01 12:00:00+00"}]}""";
        var info = SystemLookup.ParseSpanshSearch(hits, 10477373803, "Sol")!;
        Assert.True(info.Known);
        Assert.Equal(40, info.BodyCount);
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero), info.Updated);
        // A system with the same name but another id64 is not this one.
        Assert.False(SystemLookup.ParseSpanshSearch(hits, 42, "Sol")!.Known);
        Assert.False(SystemLookup.ParseSpanshSearch("""{"count":0,"results":[]}""", 42, "Lost")!.Known);
        Assert.Null(SystemLookup.ParseSpanshSearch("<html>", 42, "Lost"));
    }

    [Fact]
    public void Reads_the_factions_and_power_from_a_spansh_hit()
    {
        const string hits = """
            {"count":1,"results":[{"name":"Santy","id64":7230678110938,"body_count":21,
              "controlling_minor_faction":"The Dark Wheel","controlling_power":"Aisling Duval",
              "minor_faction_presences":[
                {"name":"The Dark Wheel","influence":0.4,"government":"Democracy","allegiance":"Independent"},
                {"name":"Santy Purple Legal Incorporated","influence":0.2},
                {"name":"Pirates of HIP 74255","government":"Anarchy"}]}]}
            """;
        var info = SystemLookup.ParseSpanshSearch(hits, 7230678110938, "Santy")!;
        Assert.Equal("The Dark Wheel", info.ControllingFaction);
        Assert.Equal("Aisling Duval", info.ControllingPower);
        Assert.Equal(3, info.Factions!.Count);
        Assert.Equal(("Pirates of HIP 74255", "Anarchy"), (info.Factions[2].Name, info.Factions[2].Government));
        // An answer without factions (or an older cached one) has none.
        Assert.Null(SystemLookup.ParseSpanshSearch("""{"results":[{"name":"X","id64":1}]}""", 1, "X")!.Factions);
    }

    [Fact]
    public async Task Looks_up_the_wanted_stops_one_at_a_time_and_reports_each_request()
    {
        var clock = new TestClock(DateTimeOffset.Parse("2026-11-20T20:00:00Z"));
        var http = new FakeHttp
        {
            Answer = r => r.RequestUri!.Host.Contains("edsm")
                ? Answer(HttpStatusCode.OK, r.RequestUri.Query.Contains("Sol") ? EdsmSol : "[]")
                : r.Method == HttpMethod.Post && r.RequestUri.AbsolutePath == "/api/systems/search"
                    ? Answer(HttpStatusCode.OK, r.Content!.ReadAsStringAsync().Result.Contains("\"Sol\"")
                        ? """{"count":1,"results":[{"name":"Sol","id64":10477373803,"body_count":40}]}"""
                        : """{"count":0,"results":[]}""")
                    : Answer(HttpStatusCode.NotFound, ""),
        };
        var (edsm, spansh) = (new TestReporter(), new TestReporter());
        await using var lookup = new SystemLookup(new HttpClient(http), edsm, spansh, clock, autoStart: false);
        lookup.Configure(Lookups());
        Assert.Equal(1, spansh.Connects);
        lookup.Want([Sol, Lost]);

        Assert.True(await lookup.StepAsync());
        Assert.Equal("Zulu Romeo", lookup.Edsm(Sol)!.Discoverer);
        Assert.Equal(40, lookup.Spansh(Sol)!.BodyCount);
        Assert.Null(lookup.Edsm(Lost));
        Assert.Equal((1, 1), (edsm.Sent, edsm.Received));
        Assert.Equal((1, 1), (spansh.Sent, spansh.Received));

        // The pause between requests.
        Assert.False(await lookup.StepAsync());
        clock.Now += SystemLookup.Spacing;
        Assert.True(await lookup.StepAsync());
        Assert.False(lookup.Edsm(Lost)!.Known);
        Assert.False(lookup.Spansh(Lost)!.Known);
        Assert.Equal(4, http.Requests.Count);

        // Everything is cached: nothing more goes out.
        clock.Now += TimeSpan.FromMinutes(5);
        Assert.False(await lookup.StepAsync());
        Assert.Equal(4, http.Requests.Count);

        // Unknown systems are asked again after a few hours, known ones after a day.
        clock.Now += SystemLookup.UnknownTtl;
        Assert.Null(lookup.Edsm(Lost));
        Assert.NotNull(lookup.Edsm(Sol));
    }

    [Fact]
    public async Task Waits_when_edsm_says_its_rate_limit_is_used_up()
    {
        var clock = new TestClock(DateTimeOffset.Parse("2026-11-20T20:00:00Z"));
        var http = new FakeHttp
        {
            Answer = _ =>
            {
                var r = Answer(HttpStatusCode.OK, "[]");
                r.Headers.Add("X-Rate-Limit-Remaining", "0");
                r.Headers.Add("X-Rate-Limit-Reset", "120");
                return r;
            },
        };
        await using var lookup = new SystemLookup(new HttpClient(http), new TestReporter(), new TestReporter(), clock, autoStart: false);
        lookup.Configure(Lookups(spansh: false));
        lookup.Want([Sol, Lost]);
        Assert.True(await lookup.StepAsync());
        clock.Now += TimeSpan.FromSeconds(60);
        Assert.False(await lookup.StepAsync());
        Assert.NotNull(lookup.Waiting);
        clock.Now += TimeSpan.FromSeconds(61);
        Assert.True(await lookup.StepAsync());
    }

    [Fact]
    public async Task Backs_off_when_the_service_cannot_be_reached()
    {
        var clock = new TestClock(DateTimeOffset.Parse("2026-11-20T20:00:00Z"));
        var http = new FakeHttp { Answer = _ => throw new HttpRequestException("No such host") };
        var edsm = new TestReporter();
        await using var lookup = new SystemLookup(new HttpClient(http), edsm, new TestReporter(), clock, autoStart: false);
        lookup.Configure(Lookups(spansh: false));
        lookup.Want([Sol, Lost]);
        Assert.True(await lookup.StepAsync());
        Assert.Single(edsm.Failures);
        clock.Now += TimeSpan.FromSeconds(10);
        Assert.False(await lookup.StepAsync());
        clock.Now += TimeSpan.FromSeconds(30);
        Assert.True(await lookup.StepAsync());
    }

    [Fact]
    public async Task A_system_edsm_does_not_answer_for_does_not_hold_up_the_others()
    {
        var clock = new TestClock(DateTimeOffset.Parse("2026-11-20T20:00:00Z"));
        // EDSM answers Sol at once and times out (522) on the system far out, as it did in real use.
        var http = new FakeHttp
        {
            Answer = r => r.RequestUri!.Query.Contains("Sol") ? Answer(HttpStatusCode.OK, EdsmSol) : Answer((HttpStatusCode)522, ""),
        };
        var edsm = new TestReporter();
        await using var lookup = new SystemLookup(new HttpClient(http), edsm, new TestReporter(), clock, autoStart: false);
        lookup.Configure(Lookups(spansh: false));
        lookup.Want([Lost, Sol]);

        Assert.True(await lookup.StepAsync());
        Assert.Contains("HTTP 522", edsm.Failures[0]);
        clock.Now += SystemLookup.Spacing;
        Assert.True(await lookup.StepAsync());
        Assert.True(lookup.Edsm(Sol)!.Known);

        // The far system is tried again a few times, then left alone.
        for (var i = 0; i < 2; i++)
        {
            clock.Now += TimeSpan.FromMinutes(5);
            Assert.True(await lookup.StepAsync());
        }
        Assert.True(lookup.EdsmGaveUp(Lost));
        clock.Now += TimeSpan.FromMinutes(30);
        Assert.False(await lookup.StepAsync());
        Assert.Equal(4, http.Requests.Count);
        Assert.Equal("application/json", http.Requests[^1].Request.Headers.Accept.Single().MediaType);
    }

    [Fact]
    public async Task Several_systems_failing_in_a_row_pause_the_service()
    {
        var clock = new TestClock(DateTimeOffset.Parse("2026-11-20T20:00:00Z"));
        var http = new FakeHttp { Answer = _ => Answer((HttpStatusCode)522, "") };
        await using var lookup = new SystemLookup(new HttpClient(http), new TestReporter(), new TestReporter(), clock, autoStart: false);
        lookup.Configure(Lookups(spansh: false));
        lookup.Want([new RouteStop("A", 1, "K", null), new RouteStop("B", 2, "K", null), new RouteStop("C", 3, "K", null), Sol]);
        for (var i = 0; i < 3; i++)
        {
            Assert.True(await lookup.StepAsync());
            clock.Now += SystemLookup.Spacing;
        }
        // Three different systems failed: EDSM is probably down, so wait.
        Assert.False(await lookup.StepAsync());
        Assert.NotNull(lookup.Waiting);
    }

    [Fact]
    public async Task Nothing_is_asked_while_lookups_are_off()
    {
        var http = new FakeHttp();
        await using var lookup = new SystemLookup(new HttpClient(http), new TestReporter(), new TestReporter(), autoStart: false);
        lookup.Configure(Lookups(edsm: false, spansh: false));
        lookup.Want([Sol]);
        Assert.False(await lookup.StepAsync());
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task The_cache_survives_a_restart()
    {
        var file = Path.Combine(Path.GetTempPath(), "edvektor-lookups-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var clock = new TestClock(DateTimeOffset.Parse("2026-11-20T20:00:00Z"));
            var http = new FakeHttp { Answer = _ => Answer(HttpStatusCode.OK, EdsmSol) };
            await using (var first = new SystemLookup(new HttpClient(http), new TestReporter(), new TestReporter(), clock, file, autoStart: false))
            {
                first.Configure(Lookups(spansh: false));
                first.Want([Sol]);
                await first.StepAsync();
            }
            await using var second = new SystemLookup(new HttpClient(new FakeHttp()), new TestReporter(), new TestReporter(), clock, file, autoStart: false);
            Assert.Equal("Zulu Romeo", second.Edsm(Sol)!.Discoverer);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task Asks_about_the_system_you_are_in_first_and_again_after_a_refresh()
    {
        var clock = new TestClock(DateTimeOffset.Parse("2026-11-20T20:00:00Z"));
        var asked = new List<string>();
        var http = new FakeHttp
        {
            Answer = r =>
            {
                asked.Add(r.RequestUri!.Query.Contains("Sol") ? "Sol" : "Lost");
                return Answer(HttpStatusCode.OK, r.RequestUri.Query.Contains("Sol") ? EdsmSol : "[]");
            },
        };
        await using var lookup = new SystemLookup(new HttpClient(http), new TestReporter(), new TestReporter(), clock, autoStart: false);
        lookup.Configure(Lookups(spansh: false));
        lookup.Want([Lost]);
        lookup.WantHere(Sol);

        Assert.True(await lookup.StepAsync());
        Assert.Equal(["Sol"], asked);
        Assert.NotNull(lookup.Edsm(Sol));
        Assert.Equal(clock.Now, lookup.EdsmAsked(Sol));

        clock.Now += SystemLookup.Spacing;
        Assert.True(await lookup.StepAsync());
        Assert.Equal(["Sol", "Lost"], asked);

        // Fresh answers are not asked again, unless refreshed.
        clock.Now += SystemLookup.Spacing;
        Assert.False(await lookup.StepAsync());
        lookup.Refresh(Sol);
        Assert.Null(lookup.Edsm(Sol));
        Assert.True(await lookup.StepAsync());
        Assert.Equal(["Sol", "Lost", "Sol"], asked);
    }
}
