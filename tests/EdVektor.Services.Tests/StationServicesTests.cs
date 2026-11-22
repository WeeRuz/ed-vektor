using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using EdVektor.Journal;
using EdVektor.Services.Market;
using EdVektor.Services.Spansh;

namespace EdVektor.Services.Tests;

public class StationServicesTests
{
    /// <summary>A journal/1 Docked message as EDDN sends it (no _Localised keys, StarPos added).</summary>
    private static JsonObject Docked(long id, string station, string system, double[] pos, string economy, string time, params string[] services) => new()
    {
        ["message"] = new JsonObject
        {
            ["event"] = "Docked", ["timestamp"] = time, ["StarSystem"] = system, ["StarPos"] = new JsonArray(pos[0], pos[1], pos[2]),
            ["MarketID"] = id, ["StationName"] = station, ["StationType"] = "Coriolis", ["DistFromStarLS"] = 120.5,
            ["StationEconomy"] = economy,
            ["StationServices"] = new JsonArray([.. services.Select(s => (JsonNode)s)]),
            ["LandingPads"] = new JsonObject { ["Small"] = 4, ["Medium"] = 4, ["Large"] = 2 },
        },
    };

    [Fact]
    public void The_feed_teaches_services_and_the_trader_kind_comes_from_the_economy()
    {
        var book = new PriceBook();
        Assert.True(book.OnFeed("journal/1", Docked(1, "Raw Place", "Sol", [0, 0, 0], "$economy_Extraction;", "2026-11-22T10:00:00Z",
            "dock", "commodities", "materialtrader", "facilitator", "exploration")));
        Assert.True(book.OnFeed("journal/1", Docked(2, "Encoded Place", "Barnard's Star", [5, 0, 0], "$economy_HighTech;", "2026-11-22T10:00:00Z",
            "materialtrader", "techBroker", "vistagenomics", "blackmarket")));
        Assert.True(book.OnFeed("journal/1", Docked(3, "Far Raw", "Far", [300, 0, 0], "$economy_Refinery;", "2026-11-22T10:00:00Z", "materialtrader")));

        var s = book.Station(2)!;
        Assert.Equal("High Tech", s.Economy);
        Assert.Equal(TraderKind.Encoded, s.Trader);
        Assert.Equal(BrokerKind.Guardian, s.Broker);
        Assert.True(s.Has(StationServices.VistaGenomics | StationServices.BlackMarket));
        Assert.Equal('L', s.Pad);
        Assert.Equal(PriceSource.Eddn, s.Source);
        Assert.Equal(new DateTimeOffset(2026, 11, 22, 10, 0, 0, TimeSpan.Zero), s.Updated);
        Assert.True(book.Station(1)!.Has(StationServices.InterstellarFactors | StationServices.UniversalCartographics));

        var raw = book.FindServices(new ServiceQuery(StationServices.None, (4, 0, 0), Trader: TraderKind.Raw));
        Assert.Equal(["Raw Place", "Far Raw"], raw.Select(h => h.Station.Name));
        Assert.Equal(4, raw[0].DistanceLy!.Value, 3);
        Assert.Equal(["Raw Place"], book.FindServices(new ServiceQuery(StationServices.None, (4, 0, 0), Trader: TraderKind.Raw, MaxDistanceLy: 50)).Select(h => h.Station.Name));
        Assert.Equal(["Encoded Place"], book.FindServices(new ServiceQuery(StationServices.None, (0, 0, 0), Broker: BrokerKind.Guardian)).Select(h => h.Station.Name));
        Assert.Empty(book.FindServices(new ServiceQuery(StationServices.None, (0, 0, 0), Broker: BrokerKind.Human)));
        Assert.Equal(["Raw Place"], book.FindServices(new ServiceQuery(StationServices.InterstellarFactors, (0, 0, 0))).Select(h => h.Station.Name));
    }

    [Fact]
    public void A_newer_look_wins_and_fills_in_from_the_older_one_and_carriers_and_age_filter()
    {
        var book = new PriceBook();
        book.OnFeed("journal/1", Docked(1, "Hub", "Sol", [0, 0, 0], "$economy_Industrial;", "2026-11-22T10:00:00Z", "materialtrader", "techBroker"));
        // An older look does not take the broker away.
        book.OnFeed("journal/1", Docked(1, "Hub", "Sol", [0, 0, 0], "$economy_Industrial;", "2026-01-01T10:00:00Z", "materialtrader"));
        var s = book.Station(1)!;
        Assert.Equal(BrokerKind.Human, s.Broker);
        Assert.Equal(TraderKind.Manufactured, s.Trader);
        // A newer one without services or economy (Spansh sometimes) keeps what was known.
        book.PutStation(new StationInfo(1, "Hub", "Sol", null, null, null, StationServices.None, null, TraderKind.None, BrokerKind.None,
            PriceSource.Spansh, new DateTimeOffset(2026, 11, 22, 11, 0, 0, TimeSpan.Zero)));
        s = book.Station(1)!;
        Assert.Equal(PriceSource.Spansh, s.Source);
        Assert.Equal(BrokerKind.Human, s.Broker);
        Assert.Equal("Industrial", s.Economy);
        Assert.Equal('L', s.Pad);

        book.PutStation(new StationInfo(2, "X9Z-1QQ", "Sol", "FleetCarrier", 'L', 0, StationServices.UniversalCartographics, null, TraderKind.None,
            BrokerKind.None, PriceSource.Eddn, new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        var q = new ServiceQuery(StationServices.UniversalCartographics, (0, 0, 0));
        Assert.Empty(book.FindServices(q));
        Assert.Single(book.FindServices(q with { IncludeCarriers = true }));
        Assert.Empty(book.FindServices(q with { IncludeCarriers = true, MaxAge = TimeSpan.FromDays(31) }, new DateTimeOffset(2026, 11, 22, 0, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void Services_survive_a_restart_and_an_old_file_still_reads()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "prices.bin");
            var book = new PriceBook();
            book.OnFeed("journal/1", Docked(1, "Hub", "Sol", [1, 2, 3], "$economy_HighTech;", "2026-11-22T10:00:00Z", "materialtrader", "techBroker", "facilitator"));
            book.Save(path);
            var again = new PriceBook();
            again.Load(path);
            Assert.Equal(book.Station(1), again.Station(1));
            Assert.Equal((1.0, 2.0, 3.0), again.PositionOf("Sol"));
            Assert.Single(again.FindServices(new ServiceQuery(StationServices.InterstellarFactors, (0, 0, 0), Broker: BrokerKind.Guardian)));

            // A book saved before services were kept (EDVPRICE1) still reads.
            var old = Path.Combine(dir.FullName, "old.bin");
            using (var file = File.Create(old))
            using (var gz = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionLevel.Fastest))
            using (var w = new BinaryWriter(gz, Encoding.UTF8))
            {
                w.Write("EDVPRICE1");
                w.Write(0);
                w.Write(1); w.Write("Ross 33"); w.Write(10.0); w.Write(0.0); w.Write(0.0);
                w.Write(1); w.Write(7L); w.Write("Outpost"); w.Write((byte)'M'); w.Write(55.0);
                w.Write(0);
            }
            var v1 = new PriceBook();
            v1.Load(old);
            Assert.Equal((10.0, 0.0, 0.0), v1.PositionOf("Ross 33"));
            Assert.Equal(0, v1.StationCount);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void The_journal_names_and_spanshs_names_mean_the_same()
    {
        Assert.Equal(StationServices.InterstellarFactors, StationFacts.Service("facilitator"));
        Assert.Equal(StationServices.InterstellarFactors, StationFacts.Service("Interstellar Factors Contact"));
        Assert.Equal(StationServices.UniversalCartographics, StationFacts.Service("exploration"));
        Assert.Equal(StationServices.UniversalCartographics, StationFacts.Service("Universal Cartographics"));
        Assert.Equal(StationServices.TechBroker, StationFacts.Service("techBroker"));
        Assert.Equal(StationServices.TechBroker, StationFacts.Service("Technology Broker"));
        Assert.Equal(StationServices.None, StationFacts.Service("stationMenu"));
        Assert.Equal("High Tech", StationFacts.Economy("$economy_HighTech;"));
        Assert.Equal("High Tech", StationFacts.Economy("High Tech"));
        Assert.Equal("Agriculture", StationFacts.Economy("$economy_Agri;"));
        Assert.Null(StationFacts.Economy("$economy_None;"));
        Assert.Equal(TraderKind.Encoded, StationFacts.TraderOf(StationServices.MaterialTrader, "Military"));
        Assert.Equal(TraderKind.None, StationFacts.TraderOf(StationServices.None, "Military"));
    }

    private const string SpanshAnswer = """
        {"count":2,"results":[
          {"market_id":3700,"name":"Wells Hub","type":"Coriolis Starport","distance":12.5,"distance_to_arrival":800,"has_large_pad":true,
           "system_name":"Wolf 397","system_x":-21.2,"system_y":-14.5,"system_z":12.1,"updated_at":"2026-11-20 08:00:00+00",
           "primary_economy":"Refinery","material_trader":"Raw",
           "services":[{"name":"Dock"},{"name":"Market"},{"name":"Material Trader"},{"name":"Interstellar Factors Contact"}],
           "market":[{"commodity":"Gold","buy_price":9300,"sell_price":9200,"supply":800,"demand":0}],"market_updated_at":"2026-11-20 08:00:00+00"},
          {"market_id":3702,"name":"Ore Point","type":"Outpost","distance":30,"has_large_pad":false,"medium_pads":2,
           "system_name":"Ross 33","system_x":10,"system_y":0,"system_z":0,"updated_at":"2026-11-19 08:00:00+00",
           "primary_economy":"Extraction","services":["Material Trader","Refuel"]}
        ]}
        """;

    [Fact]
    public async Task Spansh_is_asked_for_the_service_and_its_answer_is_kept()
    {
        var http = new FakeHttp { Answer = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(SpanshAnswer, Encoding.UTF8, "application/json") } };
        var book = new PriceBook();
        var stations = new SpanshStations(new SpanshPlotter(new HttpClient(http), new TestReporter()), book);
        var q = new ServiceQuery(StationServices.None, null, Trader: TraderKind.Raw, MaxDistanceLy: 80, LargePadOnly: true);

        Assert.Equal(2, await stations.SearchServicesAsync(q, "Sol"));

        var body = JsonNode.Parse(Encoding.UTF8.GetString(http.Requests.Single().Body))!;
        Assert.EndsWith("/api/stations/search", http.Requests.Single().Request.RequestUri!.AbsolutePath);
        Assert.Equal("Sol", (string?)body["reference_system"]);
        Assert.Equal("Raw", (string?)body["filters"]!["material_trader"]!["value"]![0]);
        Assert.Null(body["filters"]!["services"]);
        Assert.Equal("80", (string?)body["filters"]!["distance"]!["max"]);
        Assert.True((bool)body["filters"]!["has_large_pad"]!["value"]!);
        Assert.Equal("NOT", (string?)body["filters"]!["type"]!["logic"]);
        Assert.Equal("asc", (string?)body["sort"]![0]!["distance"]!["direction"]);

        var wells = book.Station(3700)!;
        Assert.Equal(TraderKind.Raw, wells.Trader);
        Assert.True(wells.Has(StationServices.InterstellarFactors | StationServices.Commodities));
        Assert.Equal(PriceSource.Spansh, wells.Source);
        Assert.NotNull(book.Get(3700));
        var ore = book.Station(3702)!;
        Assert.Equal(TraderKind.Raw, ore.Trader);
        Assert.Equal('M', ore.Pad);
        Assert.Equal((10.0, 0.0, 0.0), book.PositionOf("Ross 33"));
        Assert.Equal(["Ore Point", "Wells Hub"], book.FindServices(q with { Origin = (0, 0, 0), MaxDistanceLy = 0, LargePadOnly = false }).Select(h => h.Station.Name));

        var named = SpanshStations.ServiceSearch(new ServiceQuery(StationServices.InterstellarFactors, null, IncludeCarriers: true), "Sol");
        Assert.Equal("Interstellar Factors Contact", (string?)named["filters"]!["services"]![0]!["name"]!["value"]![0]);
        Assert.Null(named["filters"]!["type"]);
    }

    [Fact]
    public async Task Spansh_down_keeps_the_stations_the_book_has()
    {
        var http = new FakeHttp { Answer = _ => new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("<html>502</html>") } };
        var book = new PriceBook();
        book.OnFeed("journal/1", Docked(1, "Hub", "Sol", [0, 0, 0], "$economy_HighTech;", "2026-11-22T10:00:00Z", "facilitator"));
        var stations = new SpanshStations(new SpanshPlotter(new HttpClient(http), new TestReporter()), book);
        var q = new ServiceQuery(StationServices.InterstellarFactors, (0, 0, 0));
        await Assert.ThrowsAsync<PlotException>(() => stations.SearchServicesAsync(q, "Sol"));
        Assert.Single(book.FindServices(q));
    }
}
