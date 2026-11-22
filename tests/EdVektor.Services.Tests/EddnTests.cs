using System.IO.Compression;
using System.Net;
using System.Text.Json.Nodes;
using EdVektor.Services;
using EdVektor.Services.Eddn;

namespace EdVektor.Services.Tests;

public class EddnMessagesTests
{
    private static readonly SoftwareIdentity Release = SoftwareIdentity.Create("1.0.0");

    private static JsonObject Message(EddnMessage m) => (JsonObject)m.Envelope["message"]!;

    [Fact]
    public void Scan_goes_to_journal_with_star_pos_and_without_localised_keys()
    {
        var m = EddnMessages.Build(TestJournal.Live(
            """{"timestamp":"2026-11-20T10:01:00Z","event":"Scan","ScanType":"AutoScan","BodyName":"Ross 775 A 1","BodyID":6,"StarSystem":"Ross 775","SystemAddress":2871319274977,"PlanetClass":"Icy body","Materials":[{"Name":"iron","Name_Localised":"Iron","Percent":10.0}],"WasDiscovered":true}"""),
            Release, forceTest: false)!;
        Assert.Equal("https://eddn.edcd.io/schemas/journal/1", (string)m.Envelope["$schemaRef"]!);
        var header = (JsonObject)m.Envelope["header"]!;
        Assert.Equal("Jameson", (string)header["uploaderID"]!);
        Assert.Equal("ED Vektor", (string)header["softwareName"]!);
        Assert.Equal("r332841/r0 ", (string)header["gamebuild"]!);
        var msg = Message(m);
        Assert.Equal(3, ((JsonArray)msg["StarPos"]!).Count);
        Assert.True((bool)msg["horizons"]!);
        Assert.True((bool)msg["odyssey"]!);
        Assert.DoesNotContain("_Localised", m.Envelope.ToJsonString());
        Assert.Equal(["$schemaRef", "header", "message"], m.Envelope.Select(p => p.Key));
    }

    [Fact]
    public void Location_loses_personal_keys()
    {
        var ev = TestJournal.Live("""{"timestamp":"2026-11-20T10:02:00Z","event":"Location","Docked":false,"StarSystem":"Ross 775","SystemAddress":2871319274977,"StarPos":[1,2,3],"Latitude":1.5,"Longitude":2.5,"Wanted":true,"Factions":[{"Name":"A","MyReputation":10.0,"HomeSystem":"B","SquadronFaction":true,"FactionState":"Boom"}]}""");
        var msg = Message(EddnMessages.Build(ev, Release, false)!);
        foreach (var key in new[] { "Latitude", "Longitude", "Wanted" }) Assert.Null(msg[key]);
        var faction = (JsonObject)((JsonArray)msg["Factions"]!)[0]!;
        Assert.Null(faction["MyReputation"]);
        Assert.Null(faction["HomeSystem"]);
        Assert.Equal("Boom", (string)faction["FactionState"]!);
    }

    [Fact]
    public void A_scan_from_another_system_is_dropped()
    {
        var ev = TestJournal.Live("""{"timestamp":"2026-11-20T10:01:00Z","event":"Scan","BodyName":"Elsewhere 1","BodyID":1,"StarSystem":"Elsewhere","SystemAddress":99999}""");
        Assert.Null(EddnMessages.Build(ev, Release, false));
    }

    [Fact]
    public void Strict_schemas_are_whitelisted()
    {
        var fss = Message(EddnMessages.Build(TestJournal.Live(
            """{"timestamp":"2026-11-20T10:01:00Z","event":"FSSDiscoveryScan","Progress":0.5,"BodyCount":12,"NonBodyCount":3,"SystemName":"Ross 775","SystemAddress":2871319274977}"""),
            Release, false)!);
        Assert.Null(fss["Progress"]);
        Assert.NotNull(fss["StarPos"]);
        Assert.Equal(12, (int)fss["BodyCount"]!);

        var signals = EddnMessages.Build(TestJournal.Live(
            """{"timestamp":"2026-11-20T10:01:00Z","event":"FSSBodySignals","BodyName":"Ross 775 A 1","BodyID":6,"SystemAddress":2871319274977,"Signals":[{"Type":"$SAA_SignalType_Biological;","Type_Localised":"Biological","Count":3}]}"""),
            Release, false)!;
        Assert.Equal("fssbodysignals/1", signals.Schema);
        Assert.Equal("Ross 775", (string)Message(signals)["StarSystem"]!);
        Assert.DoesNotContain("Localised", signals.Envelope.ToJsonString());

        var codex = Message(EddnMessages.Build(TestJournal.Live(
            """{"timestamp":"2026-11-20T10:01:00Z","event":"CodexEntry","EntryID":2100401,"Name":"$Codex_Ent_Bacterial;","Name_Localised":"Bacterium","SubCategory":"$Codex_SubCategory_Organic_Structures;","Category":"$Codex_Category_Biology;","Region":"$Codex_RegionName_18;","System":"Ross 775","SystemAddress":2871319274977,"IsNewEntry":true,"VoucherAmount":2500}"""),
            Release, false)!);
        Assert.Null(codex["IsNewEntry"]);
        Assert.Null(codex["Name_Localised"]);
        Assert.Equal(2500, (int)codex["VoucherAmount"]!);

        var organic = EddnMessages.Build(TestJournal.Live(
            """{"timestamp":"2026-11-20T10:01:00Z","event":"ScanOrganic","ScanType":"Analyse","Genus":"$Codex_Ent_Bacterial_Genus_Name;","Species":"$Codex_Ent_Bacterial_01_Name;","SystemAddress":2871319274977,"Body":6}"""),
            Release, false);
        Assert.Null(organic);
    }

    [Fact]
    public void Nothing_is_built_for_other_events_or_as_crew()
    {
        Assert.Null(EddnMessages.Build(TestJournal.Live("""{"timestamp":"2026-11-20T10:01:00Z","event":"Music","MusicTrack":"x"}"""), Release, false));
        var crew = TestJournal.Live(
            """{"timestamp":"2026-11-20T10:01:00Z","event":"Scan","BodyName":"Ross 775 A 1","BodyID":6,"StarSystem":"Ross 775","SystemAddress":2871319274977}""",
            """{"timestamp":"2026-11-20T10:00:30Z","event":"JoinACrew","Captain":"Someone"}""");
        Assert.Null(EddnMessages.Build(crew, Release, false));
    }

    [Fact]
    public void Test_builds_use_the_test_schemas()
    {
        var ev = TestJournal.Live("""{"timestamp":"2026-11-20T10:02:00Z","event":"FSDJump","StarSystem":"Sol","SystemAddress":10477373803,"StarPos":[0,0,0],"FuelUsed":2.0,"JumpDist":10.0}""");
        var m = EddnMessages.Build(ev, SoftwareIdentity.Create("0.2.0-dev"), forceTest: true)!;
        Assert.EndsWith("/journal/1/test", (string)m.Envelope["$schemaRef"]!);
        Assert.Null(Message(m)["FuelUsed"]);
    }
[Fact]
    public void Navroute_comes_from_the_route_and_skips_a_cleared_one()
    {
        var ev = TestJournal.Live("""{"timestamp":"2026-11-20T10:05:00Z","event":"NavRoute","Route":[{"StarSystem":"Ross 775","SystemAddress":2871319274977,"StarPos":[1,2,3],"StarClass":"M"},{"StarSystem":"Sol","SystemAddress":10477373803,"StarPos":[0,0,0],"StarClass":"G"}]}""");
        var m = EddnMessages.Build(ev, Release, false)!;
        Assert.Equal("navroute/1", m.Schema);
        var route = (JsonArray)Message(m)["Route"]!;
        Assert.Equal(2, route.Count);
        Assert.Equal("G", (string)route[1]!["StarClass"]!);
        Assert.Null(EddnMessages.Build(TestJournal.Live("""{"timestamp":"2026-11-20T10:05:00Z","event":"NavRoute"}"""), Release, false));
        Assert.Null(EddnMessages.Build(TestJournal.Live("""{"timestamp":"2026-11-20T10:05:00Z","event":"NavRoute","Route":[]}"""), Release, false));
    }

    [Fact]
    public void Commodity_comes_from_market_json_without_limpets()
    {
        var ev = TestJournal.Live("""
            {"timestamp":"2026-11-20T10:06:00Z","event":"Market","MarketID":128138744,"StationName":"Chelbin Service Station","StationType":"Orbis","StarSystem":"Wolf 397",
             "Items":[{"id":1,"Name":"$gold_name;","Name_Localised":"Gold","Category":"$MARKET_category_metals;","BuyPrice":9400,"SellPrice":9300,"MeanPrice":9500,"StockBracket":2,"DemandBracket":0,"Stock":120,"Demand":0,"Consumer":false,"Producer":true,"Rare":false},
                      {"id":2,"Name":"$drones_name;","Category":"$MARKET_category_nonmarketable;","BuyPrice":101,"SellPrice":101,"MeanPrice":101,"StockBracket":3,"DemandBracket":3,"Stock":9999,"Demand":9999}]}
            """);
        var m = EddnMessages.Build(ev, Release, false)!;
        Assert.Equal("commodity/3", m.Schema);
        var msg = Message(m);
        Assert.Equal("Wolf 397", (string)msg["systemName"]!);
        Assert.Equal(128138744, (long)msg["marketId"]!);
        var gold = (JsonObject)((JsonArray)msg["commodities"]!).Single()!;
        Assert.Equal("gold", (string)gold["name"]!);
        Assert.Equal(9400, (long)gold["buyPrice"]!);
        Assert.Equal(120, (long)gold["stock"]!);
        Assert.DoesNotContain("_Localised", m.Envelope.ToJsonString());
        // The Market event alone (without Market.json read in) is not sent.
        Assert.Null(EddnMessages.Build(TestJournal.Live("""{"timestamp":"2026-11-20T10:06:00Z","event":"Market","MarketID":1,"StationName":"X","StarSystem":"Y"}"""), Release, false));
    }

    [Fact]
    public void Fss_signals_of_a_system_go_as_one_message()
    {
        LiveEvent Signal(string json) => TestJournal.Live(json);
        var batch = new[]
        {
            Signal("""{"timestamp":"2026-11-20T10:07:00Z","event":"FSSSignalDiscovered","SystemAddress":2871319274977,"SignalName":"$MULTIPLAYER_SCENARIO42_TITLE;","SignalName_Localised":"Nav Beacon","SignalType":"NavBeacon"}"""),
            Signal("""{"timestamp":"2026-11-20T10:07:00Z","event":"FSSSignalDiscovered","SystemAddress":2871319274977,"SignalName":"X9Z-1QQ","SignalType":"FleetCarrier","IsStation":true}"""),
            Signal("""{"timestamp":"2026-11-20T10:07:00Z","event":"FSSSignalDiscovered","SystemAddress":2871319274977,"SignalName":"$USS;","USSType":"$USS_Type_MissionTarget;","TimeRemaining":100.0}"""),
            Signal("""{"timestamp":"2026-11-20T10:07:00Z","event":"FSSSignalDiscovered","SystemAddress":99999,"SignalName":"Elsewhere"}"""),
        };
        var m = EddnMessages.Signals(batch, Release, false)!;
        Assert.Equal("fsssignaldiscovered/1", m.Schema);
        var msg = Message(m);
        Assert.Equal("Ross 775", (string)msg["StarSystem"]!);
        Assert.NotNull(msg["StarPos"]);
        var signals = (JsonArray)msg["signals"]!;
        Assert.Equal(2, signals.Count);
        Assert.Null(signals[0]!["event"]);
        Assert.DoesNotContain("_Localised", m.Envelope.ToJsonString());
        Assert.DoesNotContain("TimeRemaining", m.Envelope.ToJsonString());
    }
    [Fact]
    public void Outfitting_and_shipyard_list_what_is_for_sale()
    {
        var o = Message(EddnMessages.Build(TestJournal.Live("""
            {"timestamp":"2026-11-20T10:09:00Z","event":"Outfitting","MarketID":42,"StationName":"Abe Ring","StarSystem":"Sol","Horizons":true,
             "Items":[{"id":1,"Name":"int_shieldgenerator_size2_class1","BuyPrice":1980},{"id":2,"Name":"hpt_pulselaser_fixed_small","BuyPrice":2200},
                      {"id":3,"Name":"sidewinder_armour_grade1","BuyPrice":0},{"id":4,"Name":"int_planetapproachsuite","BuyPrice":500},{"id":5,"Name":"decal_explorer_ranger","BuyPrice":0}]}
            """), Release, false)!);
        Assert.Equal(["hpt_pulselaser_fixed_small", "int_shieldgenerator_size2_class1", "sidewinder_armour_grade1"], ((JsonArray)o["modules"]!).Select(n => (string)n!));
        Assert.Equal("Sol", (string)o["systemName"]!);

        var s = Message(EddnMessages.Build(TestJournal.Live("""
            {"timestamp":"2026-11-20T10:09:00Z","event":"Shipyard","MarketID":42,"StationName":"Abe Ring","StarSystem":"Sol","Horizons":true,"AllowCobraMkIV":false,
             "PriceList":[{"id":1,"ShipType":"sidewinder","ShipPrice":32000},{"id":2,"ShipType":"adder","ShipType_Localised":"Adder","ShipPrice":87808}]}
            """), Release, false)!);
        Assert.Equal(["adder", "sidewinder"], ((JsonArray)s["ships"]!).Select(n => (string)n!));
        Assert.False((bool)s["allowCobraMkIV"]!);
        Assert.Null(EddnMessages.Build(TestJournal.Live("""{"timestamp":"2026-11-20T10:09:00Z","event":"Shipyard","MarketID":42,"StationName":"Abe Ring","StarSystem":"Sol"}"""), Release, false));
    }
}

public class EddnClientTests
{
    private static ServiceConfig Sharing(bool paused = false)
    {
        var a = new AccountSettings();
        a.Eddn.Share = true;
        a.Eddn.Paused = paused;
        return ServiceConfig.From(a, SoftwareIdentity.Create("1.0.0"));
    }

    private static LiveEvent Jump() => TestJournal.Live(
        """{"timestamp":"2026-11-20T10:02:00Z","event":"FSDJump","StarSystem":"Sol","SystemAddress":10477373803,"StarPos":[0,0,0]}""");

    [Fact]
    public async Task Sends_gzipped_json_and_reports_it()
    {
        var http = new FakeHttp();
        var reporter = new TestReporter();
        await using var client = new EddnClient(new HttpClient(http), reporter, new TestClock(DateTimeOffset.Parse("2026-11-20T10:02:01Z")), autoStart: false, listener: _ => null);
        client.Configure(Sharing());
        client.OnLiveEvents([Jump()]);
        Assert.True(await client.SendNextAsync());
        Assert.Equal(0, client.Queued);
        Assert.Equal(1, reporter.Sent);
        Assert.Equal(1, reporter.Uploads);
        Assert.Equal(0, reporter.Received);
        Assert.Equal(0, reporter.Queue);

        var (request, body) = http.Requests.Single();
        Assert.Equal("https://eddn.edcd.io:4430/upload/", request.RequestUri!.ToString());
        Assert.Contains("gzip", request.Content!.Headers.ContentEncoding);
        using var unzip = new GZipStream(new MemoryStream(body), CompressionMode.Decompress);
        var json = JsonNode.Parse(unzip)!;
        Assert.Equal("Sol", (string)json["message"]!["StarSystem"]!);
    }

    [Fact]
    public async Task Rejected_messages_are_dropped_and_server_trouble_retried_later()
    {
        var http = new FakeHttp { Answer = _ => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("FAIL: Schema Validation") } };
        var reporter = new TestReporter();
        var clock = new TestClock(DateTimeOffset.Parse("2026-11-20T10:02:01Z"));
        await using var client = new EddnClient(new HttpClient(http), reporter, clock, autoStart: false, listener: _ => null);
        client.Configure(Sharing());
        client.OnLiveEvents([Jump(), Jump()]);
        Assert.True(await client.SendNextAsync());
        Assert.Equal(1, client.Queued);
        Assert.Equal(1, reporter.Rejects);
        Assert.Equal("journal/1 message refused (400): FAIL: Schema Validation", reporter.Rejections.Single());
        Assert.Empty(reporter.Failures);
        Assert.Equal(1, reporter.Queue);

        http.Answer = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        Assert.False(await client.SendNextAsync());
        Assert.Equal(1, client.Queued);
        Assert.False(await client.SendNextAsync());
        Assert.Equal(2, http.Requests.Count);

        http.Answer = _ => new HttpResponseMessage(HttpStatusCode.OK);
        clock.Now += TimeSpan.FromMinutes(2);
        Assert.True(await client.SendNextAsync());
        Assert.Equal(0, client.Queued);
        Assert.Equal(1, reporter.Uploads);
        Assert.Single(reporter.Failures);
    }

    [Fact]
    public void Gateway_answers_are_cut_to_one_line()
    {
        Assert.Equal("no reason given", EddnClient.Reason("  \n"));
        Assert.Equal("FAIL: [<ValidationError: 'StarPos' is a required property>]",
            EddnClient.Reason("FAIL: [<ValidationError:\n  'StarPos' is a required property>]\n"));
        Assert.EndsWith("…", EddnClient.Reason(new string('x', 400)));
    }

    [Fact]
    public async Task Pausing_the_live_feed_keeps_sharing()
    {
        var http = new FakeHttp();
        var reporter = new TestReporter();
        await using var client = new EddnClient(new HttpClient(http), reporter, new TestClock(DateTimeOffset.Parse("2026-11-20T10:02:01Z")), autoStart: false, listener: _ => null);
        client.Configure(Sharing());
        client.OnLiveEvents([Jump()]);
        client.Configure(Sharing(paused: true));
        Assert.Equal(1, client.Queued);
        client.OnLiveEvents([Jump()]);
        Assert.Equal(2, client.Queued);
        Assert.True(await client.SendNextAsync());
        Assert.Single(http.Requests);
    }
    [Fact]
    public async Task Fss_signals_are_batched_until_something_else_happens()
    {
        var http = new FakeHttp();
        await using var client = new EddnClient(new HttpClient(http), new TestReporter(), new TestClock(DateTimeOffset.Parse("2026-11-20T10:08:00Z")), autoStart: false, listener: _ => null);
        client.Configure(Sharing());
        client.OnLiveEvents([
            TestJournal.Live("""{"timestamp":"2026-11-20T10:07:00Z","event":"FSSSignalDiscovered","SystemAddress":2871319274977,"SignalName":"A"}"""),
            TestJournal.Live("""{"timestamp":"2026-11-20T10:07:00Z","event":"FSSSignalDiscovered","SystemAddress":2871319274977,"SignalName":"B"}"""),
        ]);
        Assert.Equal(0, client.Queued);
        client.OnLiveEvents([Jump()]);
        Assert.Equal(2, client.Queued);
    }
}
