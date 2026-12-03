using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using EdVektor.Services.Inara;

namespace EdVektor.Services.Tests;

public class InaraTests
{
    private static ServiceConfig Syncing(bool on = true)
    {
        var a = new AccountSettings();
        a.Inara.Sync = on;
        a.Inara.ApiKey = SecretBox.Seal("inara-key");
        return ServiceConfig.From(a, SoftwareIdentity.Create("1.2.0"));
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(body) };

    private static string Ok(int events) =>
        new JsonObject
        {
            ["header"] = new JsonObject { ["eventStatus"] = 200 },
            ["events"] = new JsonArray(Enumerable.Range(0, events).Select(_ => (JsonNode?)new JsonObject { ["eventStatus"] = 200 }).ToArray()),
        }.ToJsonString();

    /// <summary>Answers every batch with 200 for each event sent.</summary>
    private static FakeHttp Inara() => new()
    {
        Answer = r =>
        {
            var body = JsonNode.Parse(r.Content!.ReadAsStringAsync().Result)!;
            return Json(Ok(((JsonArray)body["events"]!).Count));
        },
    };

    private static JsonObject Body(FakeHttp http, int i = 0) => (JsonObject)JsonNode.Parse(Encoding.UTF8.GetString(http.Requests[i].Body))!;

    private static LiveEvent Ev(string line) => TestJournal.Live(line);

    private static readonly string LoadGame = """{"timestamp":"2026-11-20T10:00:05Z","event":"LoadGame","FID":"F123","Commander":"Jameson","Horizons":true,"Odyssey":true,"Ship":"explorer_nx","ShipID":22,"ShipName":"Vektor","ShipIdent":"VK-01","Credits":123456789,"Loan":0,"gameversion":"4.4.1.1","build":"r332841/r0 "}""";
    private static string Jump(string time, string system = "Sol") => $$"""{"timestamp":"{{time}}","event":"FSDJump","StarSystem":"{{system}}","SystemAddress":10477373803,"StarPos":[0,0,0],"JumpDist":12.5}""";
    private static string Shutdown(string time) => $$"""{"timestamp":"{{time}}","event":"Shutdown"}""";

    [Fact]
    public void Journal_events_become_inara_events()
    {
        var ship = new InaraShip("explorer_nx", 22);
        var jump = Ev(Jump("2026-11-20T10:10:00Z"));
        var mapped = InaraRules.Map(jump.Name, jump.Timestamp, jump.Data, jump.Context, ship).ToList();
        Assert.Equal("location", mapped[0].Key);
        Assert.Equal("setCommanderTravelLocation", (string)mapped[0].Event["eventName"]!);
        var add = mapped[1];
        Assert.Null(add.Key);
        Assert.Equal("addCommanderTravelFSDJump", (string)add.Event["eventName"]!);
        Assert.Equal("2026-11-20T10:10:00Z", (string)add.Event["eventTimestamp"]!);
        var data = (JsonObject)add.Event["eventData"]!;
        Assert.Equal("Sol", (string)data["starsystemName"]!);
        Assert.Equal(12.5, (double)data["jumpDistance"]!);
        Assert.Equal("explorer_nx", (string)data["shipType"]!);
        Assert.Equal(22L, (long)data["shipGameID"]!);

        var rank = Ev("""{"timestamp":"2026-11-20T10:00:06Z","event":"Rank","Combat":3,"Trade":5,"Explore":8,"Soldier":0,"Exobiologist":4,"Empire":1,"Federation":2,"CQC":0}""");
        var ranks = InaraRules.Map(rank.Name, rank.Timestamp, rank.Data, rank.Context, ship).ToList();
        Assert.Equal(8, ranks.Count);
        Assert.Contains(ranks, r => (string)r.Event["eventData"]!["rankName"]! == "explore" && (int)r.Event["eventData"]!["rankValue"]! == 8);

        var loadout = Ev("""{"timestamp":"2026-11-20T10:00:07Z","event":"Loadout","Ship":"explorer_nx","ShipID":22,"ShipName":"Vektor","ShipIdent":"VK-01","HullValue":1000,"ModulesValue":2000,"Rebuy":150,"MaxJumpRange":71.2,"CargoCapacity":0,"Modules":[{"Slot":"FrameShiftDrive","Item":"int_hyperdrive_overcharge_size5_class5","On":true,"Priority":0,"Health":1.0,"Value":500,"Engineering":{"BlueprintName":"FSD_LongRange","Level":5,"Quality":1.0,"ExperimentalEffect":"special_fsd_heavy","Modifiers":[{"Label":"FSDOptimalMass","Value":2000.0,"OriginalValue":1050.0,"LessIsGood":0}]}}]}""");
        var lo = InaraRules.Map(loadout.Name, loadout.Timestamp, loadout.Data, loadout.Context, ship).ToList();
        Assert.Equal(["setCommanderShip", "setCommanderShipLoadout"], lo.Select(l => (string)l.Event["eventName"]!));
        var module = (JsonObject)lo[1].Event["eventData"]!["shipLoadout"]![0]!;
        Assert.Equal("FrameShiftDrive", (string)module["slotName"]!);
        Assert.Equal("FSD_LongRange", (string)module["engineering"]!["blueprintName"]!);
        Assert.False((bool)module["engineering"]!["modifiers"]![0]!["lessIsGood"]!);
    }

    [Fact]
    public void Answers_are_classified()
    {
        Assert.Equal(InaraOutcome.Done, InaraRules.Classify(200, Ok(2), 2).Outcome);
        var refused = InaraRules.Classify(200, """{"header":{"eventStatus":400,"eventStatusText":"Invalid API key."}}""", 5);
        Assert.Equal(InaraOutcome.Refused, refused.Outcome);
        Assert.Equal("Invalid API key.", refused.Reason);
        var partly = InaraRules.Classify(200, """{"header":{"eventStatus":200},"events":[{"eventStatus":200},{"eventStatus":400,"eventStatusText":"Missing data"}]}""", 2);
        Assert.Equal((1, 1, "Missing data"), (partly.Accepted, partly.Rejected, partly.Reason));
        Assert.Equal(InaraOutcome.Retry, InaraRules.Classify(503, "", 1).Outcome);
        Assert.Equal(InaraOutcome.Retry, InaraRules.Classify(200, "<html>", 1).Outcome);
    }

    [Fact]
    public async Task Nothing_goes_out_while_playing_and_one_batch_at_shutdown()
    {
        var http = Inara();
        var reporter = new TestReporter();
        var clock = new TestClock(DateTimeOffset.Parse("2026-11-20T10:30:00Z"));
        await using var client = new InaraClient(new HttpClient(http), reporter, clock, autoStart: false);
        client.Configure(Syncing());

        client.OnLiveEvents([Ev(LoadGame), Ev(Jump("2026-11-20T10:05:00Z", "Sol")), Ev(Jump("2026-11-20T10:09:00Z", "Achenar"))]);
        await client.FlushAsync();
        Assert.Empty(http.Requests);
        Assert.Equal(5, client.PendingCount); // credits, ship, location (the newest only) and the 2 jumps
        client.OnLiveEvents([Ev(Shutdown("2026-11-20T10:20:00Z"))]);
        Assert.Equal(0, client.PendingCount);
        await client.FlushAsync();

        Assert.Single(http.Requests);
        Assert.EndsWith("/inapi/v1/", http.Requests[0].Request.RequestUri!.AbsoluteUri);
        var body = Body(http);
        Assert.Equal("EDVektorWeeRuz", (string)body["header"]!["appName"]!);
        Assert.Equal("inara-key", (string)body["header"]!["APIkey"]!);
        Assert.Equal("Jameson", (string)body["header"]!["commanderName"]!);
        Assert.Equal("F123", (string)body["header"]!["commanderFrontierID"]!);
        Assert.True((bool)body["header"]!["isBeingDeveloped"]!);
        var names = ((JsonArray)body["events"]!).Select(e => (string)e!["eventName"]!).ToList();
        Assert.Equal(2, names.Count(n => n == "addCommanderTravelFSDJump"));
        Assert.Single(names, n => n == "setCommanderTravelLocation");
        Assert.Contains("setCommanderCredits", names);
        Assert.Equal(5, reporter.Uploads);
        Assert.Equal(0, client.OutboxCount);
        Assert.DoesNotContain("inara-key", reporter.LastExchange!.Value.Request);
    }

    [Fact]
    public async Task Short_sessions_and_quick_restarts_wait_for_a_later_quit()
    {
        var http = Inara();
        var clock = new TestClock(DateTimeOffset.Parse("2026-11-20T12:00:00Z"));
        await using var client = new InaraClient(new HttpClient(http), new TestReporter(), clock, autoStart: false);
        client.Configure(Syncing());

        // 3 minutes: too short, kept.
        client.OnLiveEvents([Ev(LoadGame), Ev(Jump("2026-11-20T10:02:00Z")), Ev(Shutdown("2026-11-20T10:03:05Z"))]);
        await client.FlushAsync();
        Assert.Empty(http.Requests);
        Assert.True(client.PendingCount > 0);

        // A long session: sent, with what the short one collected.
        client.OnLiveEvents([Ev(LoadGame.Replace("10:00:05", "10:10:00")), Ev(Jump("2026-11-20T10:12:00Z", "Achenar")), Ev(Shutdown("2026-11-20T10:30:00Z"))]);
        await client.FlushAsync();
        Assert.Single(http.Requests);
        Assert.Equal(2, ((JsonArray)Body(http)["events"]!).Count(e => (string)e!["eventName"]! == "addCommanderTravelFSDJump"));

        // A long session that ends less than 5 minutes after the last batch went: kept.
        // (Game time: the timestamps only. Sessions never overlap in a real journal, but the rule is about the last batch.)
        client.OnLiveEvents([Ev(LoadGame.Replace("10:00:05", "10:20:00")), Ev(Jump("2026-11-20T10:21:00Z")), Ev(Shutdown("2026-11-20T10:33:00Z"))]);
        await client.FlushAsync();
        Assert.Single(http.Requests);
        Assert.True(client.PendingCount > 0);
    }

    [Fact]
    public async Task Inara_down_is_tried_three_times_then_kept_for_the_next_start()
    {
        var http = new FakeHttp { Answer = _ => Json("", HttpStatusCode.BadGateway) };
        var reporter = new TestReporter();
        var clock = new TestClock(DateTimeOffset.Parse("2026-11-20T10:30:00Z"));
        using var folder = new TempDir();
        var file = Path.Combine(folder.Path, "inara-sync.json");
        await using (var client = new InaraClient(new HttpClient(http), reporter, clock, autoStart: false, stateFile: file))
        {
            client.Configure(Syncing());
            client.OnLiveEvents([Ev(LoadGame), Ev(Jump("2026-11-20T10:05:00Z")), Ev(Shutdown("2026-11-20T10:20:00Z"))]);
            for (var i = 0; i < 6; i++)
            {
                await client.FlushAsync();
                clock.Now += TimeSpan.FromMinutes(10);
            }
            Assert.Equal(3, http.Requests.Count);
            Assert.Contains("Gave up after 3 tries", reporter.Failures.Last());
            Assert.True(client.OutboxCount > 0);
        }
        Assert.True(File.Exists(file));

        // The next start sends what was kept.
        http.Answer = Inara().Answer;
        await using var again = new InaraClient(new HttpClient(http), reporter, clock, autoStart: false, stateFile: file);
        Assert.True(again.OutboxCount > 0);
        again.Configure(Syncing());
        await again.FlushAsync();
        Assert.Equal(4, http.Requests.Count);
        Assert.Equal(0, again.OutboxCount);
    }

    [Fact]
    public async Task A_refused_key_stops_sending_until_the_settings_change()
    {
        var http = new FakeHttp { Answer = _ => Json("""{"header":{"eventStatus":400,"eventStatusText":"Invalid API key."}}""") };
        var reporter = new TestReporter();
        var clock = new TestClock(DateTimeOffset.Parse("2026-11-20T10:30:00Z"));
        await using var client = new InaraClient(new HttpClient(http), reporter, clock, autoStart: false);
        client.Configure(Syncing());
        client.OnLiveEvents([Ev(LoadGame), Ev(Shutdown("2026-11-20T10:20:00Z"))]);
        await client.FlushAsync();
        await client.FlushAsync();
        Assert.Single(http.Requests);
        Assert.Contains("Invalid API key.", reporter.Failures.Last());
        Assert.True(client.OutboxCount > 0);

        // Switching sync off forgets it all.
        client.Configure(Syncing(on: false));
        Assert.Equal(0, client.OutboxCount);
        Assert.Equal(0, client.PendingCount);
    }

    [Fact]
    public async Task Beta_and_crew_events_are_not_collected()
    {
        await using var client = new InaraClient(new HttpClient(Inara()), new TestReporter(), new TestClock(DateTimeOffset.Parse("2026-11-20T10:30:00Z")), autoStart: false);
        client.Configure(Syncing());
        var crew = TestJournal.Live(Jump("2026-11-20T10:05:00Z"), """{"timestamp":"2026-11-20T10:01:00Z","event":"JoinACrew","Captain":"Someone"}""");
        client.OnLiveEvents([crew]);
        Assert.Equal(0, client.PendingCount);
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("inara-").FullName;
        public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
    }
}
