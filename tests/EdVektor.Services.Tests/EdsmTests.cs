using System.Net;
using System.Text.Json.Nodes;
using EdVektor.Services;
using EdVektor.Services.Edsm;

namespace EdVektor.Services.Tests;

public class EdsmTests
{
    private static ServiceConfig Syncing()
    {
        var a = new AccountSettings();
        a.Edsm.Sync = true;
        a.Edsm.CommanderName = "Jameson";
        a.Edsm.ApiKey = SecretBox.Seal("edsm-key");
        return ServiceConfig.From(a, SoftwareIdentity.Create("1.0.0"));
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private static FakeHttp Edsm(string journalAnswer) => new()
    {
        Answer = r => r.RequestUri!.AbsolutePath.EndsWith("/discard")
            ? Json("""["Music","Fileheader"]""")
            : Json(journalAnswer),
    };

    [Fact]
    public void Transient_fields_are_added_and_the_event_kept()
    {
        var ev = TestJournal.Live("""{"timestamp":"2026-11-20T10:03:00Z","event":"Loadout","Ship":"explorer_nx","ShipID":22}""");
        var o = EdsmRules.WithTransientFields(ev.Data, ev.Context);
        Assert.Equal("Ross 775", (string)o["_systemName"]!);
        Assert.Equal(22L, (long)o["_shipId"]!);
        Assert.Null(o["_marketId"]);
        Assert.True(o.ContainsKey("_marketId"));
        Assert.Equal("explorer_nx", (string)o["Ship"]!);
        Assert.Null(ev.Data["_systemName"]);
    }

    [Fact]
    public void Responses_are_classified()
    {
        Assert.Equal(EdsmOutcome.Done, EdsmRules.Classify(200, """{"msgnum":100,"msg":"OK","events":[]}""").Outcome);
        Assert.Equal(EdsmOutcome.BadCredentials, EdsmRules.Classify(200, """{"msgnum":203,"msg":"Commander name/API Key not found"}""").Outcome);
        Assert.Equal(EdsmOutcome.SoftwareRejected, EdsmRules.Classify(200, """{"msgnum":205,"msg":"Blacklisted software"}""").Outcome);
        Assert.Equal(EdsmOutcome.BadBatch, EdsmRules.Classify(200, """{"msgnum":208,"msg":"Game/Build version too old"}""").Outcome);
        Assert.Equal(EdsmOutcome.Done, EdsmRules.Classify(200, """{"msgnum":500,"msg":"Exception"}""").Outcome);
        Assert.Equal(EdsmOutcome.Retry, EdsmRules.Classify(502, "").Outcome);
        Assert.Equal(EdsmOutcome.Retry, EdsmRules.Classify(200, "<html>").Outcome);
        Assert.Equal(EdsmOutcome.RateLimited, EdsmRules.Classify(429, "").Outcome);

        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        Assert.Equal(TimeSpan.FromSeconds(120), EdsmRules.RateLimitWait(0, 1_800_000_120, now, false));
        Assert.Equal(TimeSpan.FromSeconds(45), EdsmRules.RateLimitWait(0, 45, now, false));
        Assert.Null(EdsmRules.RateLimitWait(50, 45, now, false));
    }

    [Fact]
    public async Task A_jump_sends_the_batch_with_the_game_version()
    {
        var http = Edsm("""{"msgnum":100,"msg":"OK","events":[{"msgnum":100,"msg":"OK"},{"msgnum":100,"msg":"OK"}]}""");
        var reporter = new TestReporter();
        var clock = new TestClock(DateTimeOffset.Parse("2026-11-20T10:05:00Z"));
        await using var client = new EdsmClient(new HttpClient(http), reporter, clock, autoStart: false);
        client.Configure(Syncing());

        client.OnLiveEvents(
        [
            TestJournal.Live("""{"timestamp":"2026-11-20T10:04:00Z","event":"Loadout","Ship":"explorer_nx","ShipID":22}"""),
            TestJournal.Live("""{"timestamp":"2026-11-20T10:04:30Z","event":"Music","MusicTrack":"x"}"""),
        ]);
        await client.FlushAsync();
        Assert.Single(http.Requests); // only the discard list: not due yet
        Assert.Equal(1, client.PendingCount); // Music is on the discard list

        client.OnLiveEvents([TestJournal.Live("""{"timestamp":"2026-11-20T10:05:00Z","event":"FSDJump","StarSystem":"Sol","SystemAddress":10477373803,"StarPos":[0,0,0]}""")]);
        await client.FlushAsync();
        Assert.Equal(0, client.PendingCount);

        var (request, body) = http.Requests.Last();
        Assert.Equal("https://www.edsm.net/api-journal-v1", request.RequestUri!.ToString());
        var form = System.Web.HttpUtility.ParseQueryString(System.Text.Encoding.UTF8.GetString(body));
        Assert.Equal("Jameson", form["commanderName"]);
        Assert.Equal("edsm-key", form["apiKey"]);
        Assert.Equal("ED Vektor", form["fromSoftware"]);
        Assert.Equal("4.4.1.1", form["fromGameVersion"]);
        Assert.Equal("r332841/r0 ", form["fromGameBuild"]);
        var events = (JsonArray)JsonNode.Parse(form["message"]!)!;
        Assert.Equal(["Loadout", "FSDJump"], events.Select(e => (string)e!["event"]!));
        Assert.Equal("Sol", (string)events[1]!["_systemName"]!);
        Assert.Equal(2, reporter.Uploads);
        Assert.Equal(0, reporter.Queue);
    }

    [Fact]
    public async Task A_wrong_key_stops_sending_until_the_settings_change()
    {
        var http = Edsm("""{"msgnum":203,"msg":"Commander name/API Key not found","events":[]}""");
        var reporter = new TestReporter();
        await using var client = new EdsmClient(new HttpClient(http), reporter, autoStart: false);
        client.Configure(Syncing());
        client.OnLiveEvents([TestJournal.Live("""{"timestamp":"2026-11-20T10:05:00Z","event":"Docked","StationName":"Abraham Lincoln","MarketID":128016640,"StarSystem":"Ross 775","SystemAddress":2871319274977}""")]);
        await client.FlushAsync();
        await client.FlushAsync();
        Assert.Equal(2, http.Requests.Count); // discard list + one journal POST, not retried
        Assert.Equal(1, client.PendingCount);
        Assert.Contains("203", reporter.Failures.Single());
    }

    [Fact]
    public async Task Beta_and_legacy_games_are_not_sent()
    {
        var http = Edsm("""{"msgnum":100,"msg":"OK","events":[]}""");
        await using var client = new EdsmClient(new HttpClient(http), new TestReporter(), autoStart: false);
        client.Configure(Syncing());
        client.OnLiveEvents([TestJournal.Live(
            """{"timestamp":"2026-11-20T10:05:00Z","event":"FSDJump","StarSystem":"Sol","SystemAddress":10477373803,"StarPos":[0,0,0]}""",
            """{"timestamp":"2026-11-20T10:00:00Z","event":"Fileheader","gameversion":"4.5.0.0 Beta","build":"r1 "}""",
            """{"timestamp":"2026-11-20T10:00:05Z","event":"LoadGame","Commander":"Jameson"}""")]);
        client.OnLiveEvents([TestJournal.Live(
            """{"timestamp":"2026-11-20T10:05:00Z","event":"FSDJump","StarSystem":"Sol","SystemAddress":10477373803,"StarPos":[0,0,0]}""",
            """{"timestamp":"2026-11-20T10:00:00Z","event":"Fileheader","gameversion":"3.8.0.407","build":"r1 "}""",
            """{"timestamp":"2026-11-20T10:00:05Z","event":"LoadGame","Commander":"Jameson"}""")]);
        Assert.Equal(0, client.PendingCount);
    }

    [Fact]
    public async Task Check_uses_the_key()
    {
        var http = new FakeHttp { Answer = _ => Json("""{"msgnum":100,"msg":"OK","credits":[]}""") };
        await using var client = new EdsmClient(new HttpClient(http), new TestReporter(), autoStart: false);
        client.Configure(Syncing());
        var result = await client.CheckAsync();
        Assert.True(result.Ok);
        Assert.Contains("apiKey=edsm-key", http.Requests.Single().Request.RequestUri!.Query);
    }

    [Fact]
    public async Task Each_upload_is_logged_with_the_key_masked()
    {
        var http = Edsm("""{"msgnum":100,"msg":"OK","events":[{"msgnum":100,"msg":"Message received"},{"msgnum":101,"msg":"Message already stored"}]}""");
        var reporter = new TestReporter();
        var clock = new TestClock(DateTimeOffset.Parse("2026-11-20T10:05:00Z"));
        await using var client = new EdsmClient(new HttpClient(http), reporter, clock, autoStart: false);
        client.Configure(Syncing());
        client.OnLiveEvents(
        [
            TestJournal.Live("""{"timestamp":"2026-11-20T10:04:00Z","event":"Loadout","Ship":"explorer_nx","ShipID":22}"""),
            TestJournal.Live("""{"timestamp":"2026-11-20T10:05:00Z","event":"FSDJump","StarSystem":"Sol","SystemAddress":10477373803,"StarPos":[0,0,0]}"""),
        ]);
        await client.FlushAsync();

        var note = Assert.Single(reporter.Notes);
        Assert.Contains("2 events (Loadout, FSDJump)", note);
        Assert.Contains("HTTP 200 · EDSM 100 OK", note);
        Assert.Contains("1× 100 Message received, 1× 101 Message already stored", note);
        var (request, status, _) = reporter.LastExchange!.Value;
        Assert.Equal(200, status);
        Assert.DoesNotContain("edsm-key", request);
        Assert.Contains("apiKey=•••", request);
        Assert.Contains("commanderName=Jameson", request);
    }

    [Fact]
    public async Task A_steady_trickle_still_goes_out_within_a_minute()
    {
        var http = Edsm("""{"msgnum":100,"msg":"OK","events":[]}""");
        var reporter = new TestReporter();
        var clock = new TestClock(DateTimeOffset.Parse("2026-11-20T10:05:00Z"));
        await using var client = new EdsmClient(new HttpClient(http), reporter, clock, autoStart: false);
        client.Configure(Syncing());
        for (var i = 0; i < 8; i++)
        {
            client.OnLiveEvents([TestJournal.Live("""{"timestamp":"2026-11-20T10:05:00Z","event":"Loadout","Ship":"explorer_nx","ShipID":22}""")]);
            await client.FlushAsync();
            clock.Now += TimeSpan.FromSeconds(8);
        }
        Assert.Equal(8, client.PendingCount); // never 10 s of quiet, not a minute yet
        client.OnLiveEvents([TestJournal.Live("""{"timestamp":"2026-11-20T10:06:04Z","event":"Loadout","Ship":"explorer_nx","ShipID":22}""")]);
        await client.FlushAsync(); // 64 s after the first one
        Assert.Equal(0, client.PendingCount);
    }
}

public class GameContextTests
{
    [Fact]
    public void Follows_the_session()
    {
        var ev = TestJournal.Live(
            """{"timestamp":"2026-11-20T10:06:00Z","event":"Undocked","StationName":"X","MarketID":1}""",
            """{"timestamp":"2026-11-20T10:05:00Z","event":"Docked","StationName":"X","MarketID":1,"StarSystem":"Ross 775","SystemAddress":2871319274977}""");
        Assert.Null(ev.Context.MarketId);
        Assert.True(ev.Context.IsLiveGalaxy);
        Assert.False(ev.Context.IsBeta);
        Assert.True(ev.Context.CanShare);
        Assert.NotNull(ev.Context.StarPos);

        var docked = TestJournal.Live("""{"timestamp":"2026-11-20T10:05:00Z","event":"Docked","StationName":"X","MarketID":1,"StarSystem":"Other","SystemAddress":5}""");
        Assert.Equal(1L, docked.Context.MarketId);
        Assert.Equal("Other", docked.Context.SystemName);
        Assert.Null(docked.Context.StarPos); // a different system than the last jump: position unknown

        var cqc = TestJournal.Live("""{"timestamp":"2026-11-20T10:05:00Z","event":"Location","StarSystem":"ProvingGround","SystemAddress":1}""");
        Assert.False(cqc.Context.CanShare);
    }
}
