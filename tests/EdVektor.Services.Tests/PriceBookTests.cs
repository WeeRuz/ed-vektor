using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using EdVektor.Journal;
using EdVektor.Services.Market;
using EdVektor.Services.Spansh;

namespace EdVektor.Services.Tests;

public class PriceBookTests
{
    private static JsonObject Commodity(long marketId, string station, string system, string time, params (string Name, int Buy, int Sell, int Stock, int Demand)[] items) =>
        new()
        {
            ["$schemaRef"] = "https://eddn.edcd.io/schemas/commodity/3",
            ["message"] = new JsonObject
            {
                ["systemName"] = system,
                ["stationName"] = station,
                ["marketId"] = marketId,
                ["timestamp"] = time,
                ["commodities"] = new JsonArray([.. items.Select(i => (JsonNode)new JsonObject
                {
                    ["name"] = i.Name, ["meanPrice"] = 9500, ["buyPrice"] = i.Buy, ["sellPrice"] = i.Sell,
                    ["stock"] = i.Stock, ["stockBracket"] = i.Stock > 0 ? 2 : "", ["demand"] = i.Demand, ["demandBracket"] = 0,
                })]),
            },
        };

    private static JsonObject Docked(string system, double[] pos, long marketId, string type, int large) => new()
    {
        ["message"] = new JsonObject
        {
            ["event"] = "Docked", ["StarSystem"] = system, ["StarPos"] = new JsonArray(pos[0], pos[1], pos[2]),
            ["MarketID"] = marketId, ["StationType"] = type, ["DistFromStarLS"] = 450.5,
            ["LandingPads"] = new JsonObject { ["Small"] = 4, ["Medium"] = 4, ["Large"] = large },
        },
    };

    [Fact]
    public void The_feed_fills_markets_positions_and_pads_and_finds_the_cheapest_first()
    {
        var book = new PriceBook();
        Assert.True(book.OnFeed("journal/1", Docked("Sol", [0, 0, 0], 1, "Coriolis", 2)));
        Assert.True(book.OnFeed("journal/1", Docked("Alpha Centauri", [3, 0, 0], 2, "Outpost", 0)));
        Assert.True(book.OnFeed("commodity/3", Commodity(1, "Abraham Lincoln", "Sol", "2026-11-22T10:00:00Z", ("gold", 9800, 9700, 500, 0))));
        Assert.True(book.OnFeed("commodity/3", Commodity(2, "Hutton Orbital", "Alpha Centauri", "2026-11-22T10:00:00Z", ("Gold", 9100, 9000, 20, 0), ("Silver", 0, 5000, 0, 900))));
        Assert.True(book.OnFeed("commodity/3", Commodity(3, "Far Away", "Unknown", "2026-11-22T10:00:00Z", ("gold", 8000, 7900, 50, 0))));

        var offers = book.Find(new OfferQuery("gold", Buying: true, Origin: (0, 0, 0)));
        Assert.Equal(["Far Away", "Hutton Orbital", "Abraham Lincoln"], offers.Select(o => o.Market.Station));
        Assert.Null(offers[0].DistanceLy);
        Assert.Equal(3, offers[1].DistanceLy);
        Assert.Equal('M', offers[1].Market.Pad);
        Assert.Equal(450.5, offers[1].Market.DistanceLs);
        Assert.Equal(PriceSource.Eddn, offers[1].Market.Source);

        // A distance limit leaves out markets whose system has no known position.
        Assert.Equal(2, book.Find(new OfferQuery("gold", true, (0, 0, 0), MaxDistanceLy: 10)).Count);
        // Large pads only; at least 100 t in stock.
        Assert.Equal(["Abraham Lincoln"], book.Find(new OfferQuery("gold", true, (0, 0, 0), LargePadOnly: true)).Select(o => o.Market.Station));
        Assert.Equal(["Abraham Lincoln"], book.Find(new OfferQuery("gold", true, (0, 0, 0), MinQuantity: 100)).Select(o => o.Market.Station));
        // Selling: best price first, demand needed.
        Assert.Equal(["Hutton Orbital"], book.Find(new OfferQuery("silver", false, null, MinQuantity: 100)).Select(o => o.Market.Station));
    }

    [Fact]
    public void An_older_look_never_replaces_a_newer_one_and_max_age_applies()
    {
        var book = new PriceBook();
        book.OnFeed("commodity/3", Commodity(1, "A", "Sol", "2026-11-22T10:00:00Z", ("gold", 9000, 0, 10, 0)));
        Assert.False(book.OnFeed("commodity/3", Commodity(1, "A", "Sol", "2026-11-21T10:00:00Z", ("gold", 1, 0, 10, 0))));
        Assert.Equal(9000, book.Find(new OfferQuery("gold", true, null)).Single().Row.Buy);

        var now = new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero);
        Assert.Empty(book.Find(new OfferQuery("gold", true, null, MaxAge: TimeSpan.FromDays(1)), now));
        Assert.Single(book.Find(new OfferQuery("gold", true, null, MaxAge: TimeSpan.FromDays(31)), now));
    }

    [Fact]
    public void The_book_survives_a_restart()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "prices.bin");
            var book = new PriceBook();
            book.OnFeed("journal/1", Docked("Sol", [1, 2, 3], 1, "Orbis", 4));
            book.OnFeed("commodity/3", Commodity(1, "Galileo", "Sol", "2026-11-22T10:00:00Z", ("gold", 9000, 8900, 10, 0), ("palladium", 0, 14000, 0, 300)));
            book.Save(path);
            Assert.False(book.IsDirty);

            var again = new PriceBook();
            again.IndexOf("tritium"); // a different symbol table: indexes are mapped on load
            again.Load(path);
            Assert.Equal(1, again.MarketCount);
            Assert.Equal((1, 2, 3), again.PositionOf("sol"));
            var m = again.Get(1)!;
            Assert.Equal('L', m.Pad);
            Assert.Equal("Orbis", m.StationType);
            Assert.Equal(new DateTimeOffset(2026, 11, 22, 10, 0, 0, TimeSpan.Zero), m.Updated);
            var pd = again.Find(new OfferQuery("palladium", false, null)).Single();
            Assert.Equal(14000, pd.Row.Sell);
            Assert.Equal(300, pd.Row.Demand);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void A_broken_file_reads_as_empty()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "not a price book");
            var book = new PriceBook();
            book.Load(path);
            Assert.Equal(0, book.MarketCount);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Your_own_market_goes_in_with_its_prices()
    {
        var book = new PriceBook();
        var snap = MarketFile.Parse("""
            {"timestamp":"2026-11-22T16:00:00Z","event":"Market","MarketID":7,"StationName":"Home","StationType":"Coriolis","StarSystem":"Sol",
             "Items":[{"Name":"$gold_name;","Name_Localised":"Gold","BuyPrice":9000,"SellPrice":8900,"MeanPrice":9500,"Stock":40,"Demand":0,"StockBracket":2,"DemandBracket":0}]}
            """)!;
        Assert.True(book.Put(snap));
        var o = book.Find(new OfferQuery("gold", true, null)).Single();
        Assert.Equal(PriceSource.Own, o.Market.Source);
        Assert.Equal(9500, o.Row.Mean);
    }

    private const string SpanshAnswer = """
        {"count":2,"results":[
          {"market_id":3700,"name":"Wells Hub","type":"Coriolis Starport","distance":12.5,"distance_to_arrival":800,"has_large_pad":true,
           "system_name":"Wolf 397","system_x":-21.2,"system_y":-14.5,"system_z":12.1,"market_updated_at":"2026-11-22 08:00:00+00",
           "market":[{"commodity":"Gold","category":"Metals","buy_price":9300,"sell_price":9200,"supply":800,"demand":0},
                     {"commodity":"Low Temperature Diamonds","category":"Minerals","buy_price":0,"sell_price":110000,"supply":0,"demand":20}]},
          {"market_id":3701,"name":"X9Z-1QQ","type":"Drake-Class Carrier","distance":20,"has_large_pad":true,
           "system_name":"Wolf 397","market_updated_at":"2026-11-20 08:00:00+00",
           "market":[{"commodity":"Gold","buy_price":9000,"sell_price":0,"supply":300,"demand":0}]}
        ]}
        """;

    [Fact]
    public async Task Spansh_answers_go_into_the_book_without_hiding_newer_feed_prices()
    {
        var http = new FakeHttp { Answer = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(SpanshAnswer, Encoding.UTF8, "application/json") } };
        var book = new PriceBook();
        // The feed has a newer look at Wells Hub than Spansh.
        book.OnFeed("commodity/3", Commodity(3700, "Wells Hub", "Wolf 397", "2026-11-22T12:00:00Z", ("gold", 9250, 9150, 700, 0)));
        var stations = new SpanshStations(new SpanshPlotter(new HttpClient(http), new TestReporter()), book);
        var q = new OfferQuery("gold", true, null, MaxDistanceLy: 50, LargePadOnly: true);

        Assert.Equal(2, await stations.SearchAsync(q, "Sol", nearestFirst: false));

        var body = JsonNode.Parse(Encoding.UTF8.GetString(http.Requests.Single().Body))!;
        Assert.EndsWith("/api/stations/search", http.Requests.Single().Request.RequestUri!.AbsolutePath);
        Assert.Equal("Sol", (string?)body["reference_system"]);
        Assert.Equal("Gold", (string?)body["filters"]!["market"]![0]!["name"]);
        Assert.NotNull(body["filters"]!["market"]![0]!["supply"]);
        Assert.Equal("50", (string?)body["filters"]!["distance"]!["max"]);
        Assert.Equal("asc", (string?)body["sort"]![0]!["market_buy_price"]![0]!["direction"]);

        Assert.Equal(9250, book.Get(3700)!.Row(book.IndexOf("gold"))!.Value.Buy);
        Assert.Equal(PriceSource.Eddn, book.Get(3700)!.Source);
        var carrier = book.Get(3701)!;
        Assert.True(carrier.IsFleetCarrier);
        Assert.Equal(PriceSource.Spansh, carrier.Source);
        Assert.Equal((-21.2, -14.5, 12.1), book.PositionOf("Wolf 397"));
        Assert.Equal(new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero), carrier.Updated);
        Assert.Equal(["X9Z-1QQ", "Wells Hub"], book.Find(q with { Origin = (0, 0, 0), MaxDistanceLy = 0 }).Select(o => o.Market.Station));
        Assert.Equal(["Wells Hub"], book.Find(q with { IncludeCarriers = false }).Select(o => o.Market.Station));
    }

    [Fact]
    public async Task Spansh_down_is_a_plot_exception_and_the_book_keeps_its_prices()
    {
        var http = new FakeHttp { Answer = _ => new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("<html>502</html>") } };
        var book = new PriceBook();
        book.OnFeed("commodity/3", Commodity(1, "A", "Sol", "2026-11-22T10:00:00Z", ("gold", 9000, 0, 10, 0)));
        var stations = new SpanshStations(new SpanshPlotter(new HttpClient(http), new TestReporter()), book);
        await Assert.ThrowsAsync<PlotException>(() => stations.SearchAsync(new OfferQuery("gold", true, null), "Sol", false));
        Assert.Single(book.Find(new OfferQuery("gold", true, null)));
    }

    [Fact]
    public void A_sale_is_planned_by_what_each_stop_pays_for_the_whole_hold()
    {
        var book = new PriceBook();
        book.OnFeed("journal/1", Docked("Sol", [0, 0, 0], 1, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Barnard's Star", [4, 0, 0], 2, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Far", [500, 0, 0], 3, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Wolf 359", [6, 0, 0], 4, "Outpost", 0));
        // Pays best for gold, but wants only 30 t, and no silver.
        book.OnFeed("commodity/3", Commodity(1, "Gold Rush", "Sol", "2026-11-22T10:00:00Z", ("gold", 0, 12000, 0, 30)));
        // A little less for gold, plenty of demand, and buys silver too.
        book.OnFeed("commodity/3", Commodity(2, "Both Hub", "Barnard's Star", "2026-11-22T10:00:00Z", ("gold", 0, 10000, 0, 500), ("silver", 0, 5000, 0, 500)));
        // Best of all, but too far.
        book.OnFeed("commodity/3", Commodity(3, "Far Hub", "Far", "2026-11-22T10:00:00Z", ("gold", 0, 20000, 0, 500)));
        // Medium pad only; no demand for gold.
        book.OnFeed("commodity/3", Commodity(4, "Small Port", "Wolf 359", "2026-11-22T10:00:00Z", ("gold", 0, 11000, 0, 0), ("silver", 0, 6000, 0, 50)));

        var q = new SaleQuery([("gold", 100), ("silver", 20), ("tritium", 5)], (0, 0, 0), MaxDistanceLy: 50);
        var plan = book.PlanSale(q);

        Assert.Equal(["Both Hub", "Gold Rush", "Small Port"], plan.Stops.Select(s => s.Market.Station));
        Assert.Equal(100 * 10000 + 20 * 5000, plan.Stops[0].Total);
        Assert.Equal(120, plan.Stops[0].Tonnes);
        // Gold Rush takes only its demand.
        Assert.Equal(30, plan.Stops[1].Lines.Single().Tonnes);
        Assert.Equal(360000, plan.Stops[1].Total);

        // Best buyer per commodity, best price first; tritium has none.
        Assert.Equal(["Gold Rush", "Both Hub"], plan.Items.Single(i => i.Symbol == "gold").Buyers.Select(o => o.Market.Station));
        Assert.Equal("Small Port", plan.Items.Single(i => i.Symbol == "silver").Buyers[0].Market.Station);
        Assert.Empty(plan.Items.Single(i => i.Symbol == "tritium").Buyers);

        // Large pads only leaves the outpost out; no distance limit brings in Far Hub.
        Assert.DoesNotContain(book.PlanSale(q with { LargePadOnly = true }).Stops, s => s.Market.Station == "Small Port");
        Assert.Equal("Far Hub", book.PlanSale(q with { MaxDistanceLy = 0 }).Stops[0].Market.Station);
        // Too old prices are left out.
        var now = new DateTimeOffset(2026, 12, 30, 0, 0, 0, TimeSpan.Zero);
        Assert.Empty(book.PlanSale(q with { MaxAge = TimeSpan.FromDays(7) }, now).Stops);
        Assert.Empty(book.PlanSale(q with { Hold = [] }).Stops);
    }

    [Fact]
    public void Prohibited_goods_come_from_the_feed_are_kept_and_warn_about_the_hold()
    {
        var book = new PriceBook();
        var msg = Commodity(1, "Home", "Lave", "2026-11-22T10:00:00Z", ("gold", 9000, 8900, 500, 0));
        ((JsonObject)msg["message"]!)["prohibited"] = new JsonArray("BasicNarcotics", "Slaves");
        book.OnFeed("commodity/3", msg);
        Assert.True(book.KnowsProhibited("lave"));
        Assert.Equal(["basicnarcotics", "slaves"], book.ProhibitedIn("Lave").Order());
        Assert.Empty(book.ProhibitedIn("Sol"));

        // Kept on disk with the rest of the book.
        var path = Path.Combine(Path.GetTempPath(), $"edv-prohibited-{Guid.NewGuid():N}.bin");
        try
        {
            book.Save(path);
            var again = new PriceBook();
            again.Load(path);
            Assert.Contains("slaves", again.ProhibitedIn("Lave"));
        }
        finally { File.Delete(path); }

        var banned = book.ProhibitedIn("Lave");
        var alert = EdVektor.Services.Alerts.MarketAlerts.IllegalCargo("Lave", [("basicnarcotics", 12), ("gold", 4)], banned, _ => true, DateTimeOffset.Now);
        Assert.NotNull(alert);
        Assert.Equal("Warning. Narcotics is illegal in Lave.", alert.Speech);
        Assert.Null(EdVektor.Services.Alerts.MarketAlerts.IllegalCargo("Lave", [("gold", 4)], banned, _ => true, DateTimeOffset.Now));
        Assert.Null(EdVektor.Services.Alerts.MarketAlerts.IllegalCargo("Sol", [("slaves", 4)], book.ProhibitedIn("Sol"), _ => true, DateTimeOffset.Now));
        Assert.Null(EdVektor.Services.Alerts.MarketAlerts.IllegalCargo("Lave", [("slaves", 4)], banned, _ => false, DateTimeOffset.Now));
    }

    [Fact]
    public void Near_first_puts_a_close_trade_before_a_far_one_that_pays_a_little_more()
    {
        var book = new PriceBook();
        book.OnFeed("journal/1", Docked("Sol", [0, 0, 0], 1, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Barnard's Star", [4, 0, 0], 2, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Far", [90, 0, 0], 3, "Coriolis", 2));
        book.OnFeed("commodity/3", Commodity(1, "Home", "Sol", "2026-11-22T10:00:00Z", ("gold", 9000, 8900, 500, 0)));
        book.OnFeed("commodity/3", Commodity(2, "Next Door", "Barnard's Star", "2026-11-22T10:00:00Z", ("gold", 0, 10500, 0, 200)));
        book.OnFeed("commodity/3", Commodity(3, "Far Hub", "Far", "2026-11-22T10:00:00Z", ("gold", 0, 11500, 0, 200)));

        var q = new TradeQuery((0, 0, 0), AreaLy: 0, MaxHopLy: 0, Cargo: 100, StartMarket: 1, Hops: 1);
        // By profit Far Hub's 250,000 wins; for the time it takes Next Door's 150,000 four light years off does.
        Assert.Equal("Far Hub", book.PlanTrades(q).Best[0].To.Station);
        var near = book.PlanTrades(q with { NearFirst = true });
        Assert.Equal("Next Door", near.Best[0].To.Station);
        Assert.Equal("Next Door", near.Route.Single().To.Station);
        Assert.True(PriceBook.TradeMinutes(90, 30) > PriceBook.TradeMinutes(4));
    }

    [Fact]
    public void The_route_starts_at_the_start_market_or_not_at_all()
    {
        var book = new PriceBook();
        book.OnFeed("journal/1", Docked("Sol", [0, 0, 0], 1, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Barnard's Star", [4, 0, 0], 2, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Far", [60, 0, 0], 3, "Coriolis", 2));
        book.OnFeed("commodity/3", Commodity(1, "Home", "Sol", "2026-11-01T10:00:00Z", ("gold", 9000, 8900, 500, 0)));
        book.OnFeed("commodity/3", Commodity(2, "Next Door", "Barnard's Star", "2026-11-22T10:00:00Z", ("gold", 0, 10500, 0, 200), ("silver", 4800, 4700, 1000, 0)));
        book.OnFeed("commodity/3", Commodity(3, "Far Hub", "Far", "2026-11-22T10:00:00Z", ("silver", 0, 6000, 0, 300)));

        var now = new DateTimeOffset(2026, 11, 23, 0, 0, 0, TimeSpan.Zero);
        var q = new TradeQuery((4, 0, 0), AreaLy: 10, MaxHopLy: 100, Cargo: 100, MaxAge: TimeSpan.FromDays(7), StartMarket: 1, Hops: 2);
        // Home's prices are three weeks old, yet the route starts there because you are docked there.
        Assert.Equal("Home", book.PlanTrades(q, now).Route[0].From.Station);
        // A start market that sells nothing that pays: no route, not one from somewhere else.
        Assert.Empty(book.PlanTrades(q with { StartMarket = 3 }, now).Route);
        Assert.Empty(book.PlanTrades(q with { StartMarket = 99 }, now).Route);
        // No start market: the nearest one.
        Assert.Equal("Next Door", book.PlanTrades(q with { StartMarket = null, AreaLy = 100 }, now).Route[0].From.Station);
    }

    [Fact]
    public void A_round_trip_starts_at_the_end_closer_to_you()
    {
        var book = new PriceBook();
        // Fed far first, so the far market comes first in the book.
        book.OnFeed("journal/1", Docked("Far", [30, 0, 0], 1, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Near", [2, 0, 0], 2, "Coriolis", 2));
        book.OnFeed("commodity/3", Commodity(1, "Far Hub", "Far", "2026-11-22T10:00:00Z", ("gold", 9000, 8900, 500, 0), ("silver", 0, 6000, 0, 300)));
        book.OnFeed("commodity/3", Commodity(2, "Near Port", "Near", "2026-11-22T10:00:00Z", ("gold", 0, 10500, 0, 200), ("silver", 4800, 4700, 1000, 0)));

        var loop = Assert.Single(book.PlanTrades(new TradeQuery((0, 0, 0), AreaLy: 100, MaxHopLy: 50, Cargo: 100)).Loops);
        Assert.Equal("Near Port", loop.Out.From.Station);
        Assert.Equal(2, loop.Out.FromLy);
    }

    [Fact]
    public void Trades_round_trips_and_a_route_come_from_the_book()
    {
        var book = new PriceBook();
        book.OnFeed("journal/1", Docked("Sol", [0, 0, 0], 1, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Barnard's Star", [4, 0, 0], 2, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Far", [60, 0, 0], 3, "Coriolis", 2));
        book.OnFeed("commodity/3", Commodity(1, "Home", "Sol", "2026-11-22T10:00:00Z", ("gold", 9000, 8900, 500, 0), ("silver", 0, 6000, 0, 300)));
        book.OnFeed("commodity/3", Commodity(2, "Next Door", "Barnard's Star", "2026-11-22T10:00:00Z", ("gold", 0, 10500, 0, 200), ("silver", 4800, 4700, 1000, 0)));
        book.OnFeed("commodity/3", Commodity(3, "Far Hub", "Far", "2026-11-22T10:00:00Z", ("gold", 0, 20000, 0, 500)));

        var q = new TradeQuery((0, 0, 0), AreaLy: 100, MaxHopLy: 20, Cargo: 100, StartMarket: 1, Hops: 3);
        var plan = book.PlanTrades(q);

        Assert.Equal(3, plan.Markets);
        // Far Hub pays most, but is a 60 ly hop.
        Assert.Equal(["Home → Next Door gold", "Next Door → Home silver"], plan.Best.Select(t => $"{t.From.Station} → {t.To.Station} {t.Symbol}"));
        Assert.Equal(150_000, plan.Best[0].Profit);
        Assert.Equal(4, plan.Best[0].HopLy);
        var loop = Assert.Single(plan.Loops);
        Assert.Equal(270_000, loop.Profit);
        Assert.Equal(["gold", "silver", "gold"], plan.Route.Select(t => t.Symbol));

        // No hop limit: gold to Far Hub is best. Credits for 50 t only: silver comes first.
        Assert.Equal("Far Hub", book.PlanTrades(q with { MaxHopLy = 0 }).Best[0].To.Station);
        var poor = book.PlanTrades(q with { Capital = 450_000 });
        Assert.Equal("silver", poor.Best[0].Symbol);
        Assert.Equal(50, poor.Best[1].Tonnes);
        // The area leaves out markets further from you; no hold, no trades.
        Assert.Equal(2, book.PlanTrades(q with { AreaLy = 10, MaxHopLy = 0 }).Markets);
        Assert.Empty(book.PlanTrades(q with { Cargo = 0 }).Best);
    }

    [Fact]
    public void Prices_far_off_the_average_are_deals_and_carriers_use_the_books_average()
    {
        var book = new PriceBook();
        book.OnFeed("journal/1", Docked("Sol", [0, 0, 0], 1, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Far", [900, 0, 0], 2, "Coriolis", 2));
        // meanPrice in Commodity() is 9500.
        book.OnFeed("commodity/3", Commodity(1, "Normal", "Sol", "2026-11-22T10:00:00Z", ("gold", 9400, 9300, 100, 0), ("silver", 0, 9600, 0, 50)));
        book.OnFeed("commodity/3", Commodity(2, "Paying", "Far", "2026-11-22T10:00:00Z", ("gold", 0, 19000, 0, 40), ("silver", 4000, 0, 900, 0)));
        // A carrier from Spansh: no average of its own.
        book.Put(new StoredMarket(3, "X9Z-1QQ", "Sol", "FleetCarrier", 'L', null, PriceSource.Spansh, new DateTimeOffset(2026, 11, 22, 9, 0, 0, TimeSpan.Zero),
            book.Rows([("gold", 0, 30000, 0, 0, 10, 0, 0)])));

        var paying = book.FindDeals(new DealQuery(StationBuys: true, MinRatio: 1.5, Origin: (0, 0, 0), Cargo: 100));
        // The biggest gain on a load first: 40 t at Paying beats 10 t at the carrier.
        Assert.Equal(["Paying", "X9Z-1QQ"], paying.Select(d => d.Market.Station));
        Assert.Equal(2, paying[0].Ratio, 3);
        Assert.Equal(900, paying[0].DistanceLy);
        Assert.Equal(9500, paying[1].Average);
        Assert.Equal((30000 - 9500) * 10, paying[1].Gain);

        var cheap = Assert.Single(book.FindDeals(new DealQuery(false, 2, null)));
        Assert.Equal("silver", cheap.Symbol);
        Assert.Equal((9500 - 4000) * 100, cheap.Gain);

        Assert.Single(book.FindDeals(new DealQuery(true, 1.5, (0, 0, 0), MaxDistanceLy: 100)));
        Assert.Single(book.FindDeals(new DealQuery(true, 1.5, null, IncludeCarriers: false)));
        Assert.Single(book.FindDeals(new DealQuery(true, 2.5, null)));
    }

    [Fact]
    public void Alerts_fire_once_per_station_for_fresh_prices_only()
    {
        var now = new DateTimeOffset(2026, 11, 22, 10, 30, 0, TimeSpan.Zero);
        var book = new PriceBook();
        book.OnFeed("journal/1", Docked("Sol", [0, 0, 0], 1, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Far", [900, 0, 0], 2, "Coriolis", 2));
        using var alerts = new PriceAlerts(book, () => (0, 0, 0), () => now);
        var rule = new PriceAlert(Guid.NewGuid(), "gold", StationBuys: true, Price: 12000, MaxDistanceLy: 100, MinQuantity: 20);
        alerts.SetRules([rule, rule with { Id = Guid.NewGuid(), Enabled = false }]);
        var fired = new List<AlertHit>();
        alerts.Fired += fired.Add;

        book.OnFeed("commodity/3", Commodity(1, "Home", "Sol", "2026-11-22T10:00:00Z", ("gold", 0, 13000, 0, 50)));
        var hit = Assert.Single(fired);
        Assert.Equal("Home", hit.Station);
        Assert.Equal(13000, hit.Price);
        Assert.Equal(50, hit.Quantity);
        Assert.Equal(0, hit.DistanceLy);
        Assert.Contains("Gold bought for at least 12,000 CR within 100 ly", hit.Rule);

        // The same station again within the hour: quiet.
        book.OnFeed("commodity/3", Commodity(1, "Home", "Sol", "2026-11-22T10:10:00Z", ("gold", 0, 13500, 0, 50)));
        Assert.Single(fired);
        // Too far, too little demand, too low a price, too old: nothing.
        book.OnFeed("commodity/3", Commodity(2, "Far", "Far", "2026-11-22T10:10:00Z", ("gold", 0, 20000, 0, 50)));
        book.OnFeed("commodity/3", Commodity(4, "Small", "Sol", "2026-11-22T10:10:00Z", ("gold", 0, 20000, 0, 5)));
        book.OnFeed("commodity/3", Commodity(5, "Low", "Sol", "2026-11-22T10:10:00Z", ("gold", 0, 11000, 0, 500)));
        book.OnFeed("commodity/3", Commodity(6, "Old", "Sol", "2026-11-22T08:00:00Z", ("gold", 0, 20000, 0, 500)));
        Assert.Single(fired);

        // An hour on, it may fire again.
        now = now.AddHours(1.1);
        book.OnFeed("commodity/3", Commodity(1, "Home", "Sol", "2026-11-22T11:30:00Z", ("gold", 0, 14000, 0, 50)));
        Assert.Equal(2, fired.Count);

        // What meets the rule right now, from every kept price.
        Assert.Equal(["Old", "Home"], alerts.MatchesNow(rule).Select(o => o.Market.Station));
    }

    [Fact]
    public void A_run_starts_at_its_start_station_and_comes_back_to_sell_there()
    {
        var book = new PriceBook();
        book.OnFeed("journal/1", Docked("Sol", [0, 0, 0], 1, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Barnard's Star", [8, 0, 0], 2, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Wolf 359", [1, 0, 0], 3, "Coriolis", 2));
        book.OnFeed("commodity/3", Commodity(1, "Start", "Sol", "2026-11-22T10:00:00Z", ("gold", 9000, 8900, 500, 0), ("silver", 0, 7000, 0, 300)));
        book.OnFeed("commodity/3", Commodity(2, "Far", "Barnard's Star", "2026-11-22T10:00:00Z", ("gold", 0, 12000, 0, 300), ("silver", 4000, 3900, 1000, 0)));
        book.OnFeed("commodity/3", Commodity(3, "Close", "Wolf 359", "2026-11-22T10:00:00Z", ("gold", 0, 11000, 0, 300)));
        RunOrder[] orders = [new(1, "gold", false), new(2, "gold", true), new(2, "silver", false), new(1, "silver", true)];

        // Buy gold at the start, sell it at Far, buy silver there and bring it back to the start.
        var plan = book.PlanRun(new RunQuery(orders, (0, 0, 0), 300, StartMarket: 1));
        Assert.Equal(["Start", "Far", "Start"], plan.Stops.Select(s => s.Market.Station));
        Assert.Equal("gold", plan.Stops[0].Buys.Single().Symbol);
        Assert.Empty(plan.Stops[0].Sells);
        Assert.Equal("silver", plan.Stops[2].Sells.Single().Symbol);
        Assert.Equal(16, plan.DistanceLy, 3);

        // The start station comes first even when you are nearer another stop.
        var fromClose = book.PlanRun(new RunQuery([new RunOrder(1, "gold", false), new RunOrder(3, "gold", true), new RunOrder(2, "gold", true)], (1, 0, 0), 300, StartMarket: 1));
        Assert.Equal("Start", fromClose.Stops[0].Market.Station);

        // Orders that need a station twice (not the start) are flown as far as they go, with a note, never an empty run.
        var twice = book.PlanRun(new RunQuery(orders, (0, 0, 0), 300));
        Assert.Equal(["Start", "Far"], twice.Stops.Select(s => s.Market.Station));
        Assert.Contains(twice.Notes, n => n.Contains("visited twice"));

        // Nothing bought at the start: the run ends there.
        var back = book.PlanRun(new RunQuery([new RunOrder(2, "silver", false), new RunOrder(1, "silver", true)], (0, 0, 0), 300, StartMarket: 1));
        Assert.Equal(["Far", "Start"], back.Stops.Select(s => s.Market.Station));
    }

    [Fact]
    public void A_run_fills_pinned_orders_with_buyers_and_sellers_and_buys_before_it_sells()
    {
        var book = new PriceBook();
        book.OnFeed("journal/1", Docked("Sol", [0, 0, 0], 1, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Barnard's Star", [5, 0, 0], 2, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Wolf 359", [10, 0, 0], 3, "Coriolis", 2));
        book.OnFeed("commodity/3", Commodity(1, "Gold Mine", "Sol", "2026-11-22T10:00:00Z", ("gold", 9000, 8900, 500, 0)));
        book.OnFeed("commodity/3", Commodity(2, "Middle", "Barnard's Star", "2026-11-22T10:00:00Z", ("gold", 0, 12000, 0, 300), ("silver", 4000, 3900, 1000, 0)));
        book.OnFeed("commodity/3", Commodity(3, "Silver Town", "Wolf 359", "2026-11-22T10:00:00Z", ("silver", 0, 6000, 0, 200)));

        var plan = book.PlanRun(new RunQuery([new RunOrder(1, "gold", false), new RunOrder(3, "silver", true)], (0, 0, 0), 400));

        Assert.Empty(plan.Notes);
        Assert.Equal(["Gold Mine", "Middle", "Silver Town"], plan.Stops.Select(s => s.Market.Station));
        Assert.Equal(new RunAction("gold", 300, 9000, true), plan.Stops[0].Buys.Single());
        Assert.Equal(new RunAction("gold", 300, 12000, false), plan.Stops[1].Sells.Single());
        Assert.Equal(new RunAction("silver", 200, 4000, false), plan.Stops[1].Buys.Single());
        Assert.Equal(new RunAction("silver", 200, 6000, true), plan.Stops[2].Sells.Single());
        Assert.Equal(300 * 3000 + 200 * 2000, plan.Profit);
        Assert.Equal(10, plan.DistanceLy, 3);

        // What is aboard is sold first, so no seller is looked for.
        var fromHold = book.PlanRun(new RunQuery([new RunOrder(3, "silver", true)], (0, 0, 0), 400, [("silver", 50)]));
        Assert.Equal(["Silver Town"], fromHold.Stops.Select(s => s.Market.Station));
        Assert.Equal(50, fromHold.Stops[0].Sells.Single().Tonnes);

        // A pin the market no longer has is left out with a note; a buyer too far away is a note too.
        var far = book.PlanRun(new RunQuery([new RunOrder(1, "silver", false), new RunOrder(1, "gold", false)], (0, 0, 0), 400, SearchLy: 2));
        Assert.Empty(far.Stops);
        Assert.Equal(2, far.Notes.Count);
    }

    [Fact]
    public void Follow_up_deals_go_onward_and_back_home()
    {
        var book = new PriceBook();
        book.OnFeed("journal/1", Docked("Sol", [0, 0, 0], 1, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Barnard's Star", [5, 0, 0], 2, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Far", [500, 0, 0], 3, "Coriolis", 2));
        book.OnFeed("commodity/3", Commodity(1, "Home", "Sol", "2026-11-22T10:00:00Z", ("beer", 0, 400, 0, 1000), ("gold", 0, 12000, 0, 50)));
        book.OnFeed("commodity/3", Commodity(2, "Here", "Barnard's Star", "2026-11-22T10:00:00Z", ("beer", 100, 90, 5000, 0), ("gold", 9000, 8900, 500, 0)));
        book.OnFeed("commodity/3", Commodity(3, "Too Far", "Far", "2026-11-22T10:00:00Z", ("gold", 0, 30000, 0, 500)));
        book.OnFeed("commodity/3", Commodity(4, "Elsewhere", "Barnard's Star", "2026-11-22T10:00:00Z", ("gold", 0, 11000, 0, 400)));

        var f = book.FollowUps(new FollowUpQuery(2, 1, 100, MaxHopLy: 30));
        // Onward: gold to Elsewhere (Home is offered as the way back, Too Far is too far).
        var onward = Assert.Single(f.Onward);
        Assert.Equal(("gold", "Elsewhere", 100L), (onward.Symbol, onward.To.Station, onward.Tonnes));
        // Home: gold (demand 50: 150,000 CR) before beer (100 t: 30,000 CR).
        Assert.Equal(["gold", "beer"], f.Home.Select(h => h.Hop.Symbol));
        Assert.Equal(50, f.Home[0].Hop.Tonnes);
        Assert.All(f.Home, h => Assert.Equal(HomeWay.Home, h.Way));
        Assert.Empty(book.FollowUps(new FollowUpQuery(2, null, 100, MaxHopLy: 30)).Home);
    }

    [Fact]
    public void Ways_home_include_near_home_and_one_more_stop()
    {
        var book = new PriceBook();
        book.OnFeed("journal/1", Docked("Sol", [0, 0, 0], 1, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Alpha Centauri", [3, 0, 0], 2, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Barnard's Star", [25, 0, 0], 3, "Coriolis", 2));
        book.OnFeed("journal/1", Docked("Wolf 359", [27, 0, 0], 4, "Coriolis", 2));
        // Home buys silver only; Neighbour (3 ly from home) buys gold; Here sells gold; Shop next to Here sells silver.
        book.OnFeed("commodity/3", Commodity(1, "Home", "Sol", "2026-11-22T10:00:00Z", ("silver", 0, 7000, 0, 200)));
        book.OnFeed("commodity/3", Commodity(2, "Neighbour", "Alpha Centauri", "2026-11-22T10:00:00Z", ("gold", 0, 12000, 0, 300)));
        book.OnFeed("commodity/3", Commodity(3, "Here", "Barnard's Star", "2026-11-22T10:00:00Z", ("gold", 9000, 8900, 500, 0)));
        book.OnFeed("commodity/3", Commodity(4, "Shop", "Wolf 359", "2026-11-22T10:00:00Z", ("silver", 4000, 3900, 900, 0)));

        var f = book.FollowUps(new FollowUpQuery(3, 1, 100, MaxHopLy: 30, NearHomeLy: 20));
        // Gold sold near home: 300,000 CR; silver bought at Shop and sold at home: 300,000 CR.
        Assert.Equal(2, f.Home.Count);
        var near = Assert.Single(f.Home, h => h.Way == HomeWay.NearHome);
        Assert.Equal(("gold", "Neighbour", 3.0), (near.Hop.Symbol, near.Hop.To.Station, near.HomeLy!.Value));
        var via = Assert.Single(f.Home, h => h.Way == HomeWay.Via);
        Assert.Equal(("silver", "Shop", "Home"), (via.Hop.Symbol, via.Hop.From.Station, via.Hop.To.Station));
        // How far the stop is from where the load is bought.
        Assert.Equal(2.0, via.Hop.FromLy!.Value, 3);

        // Put in the run: Via adds the shop and then home.
        var plan = new RunPlan([
            new RunStop(book.Get(1)!, [], [new RunAction("gold", 1, 1, true)], 0),
            new RunStop(book.Get(3)!, [new RunAction("gold", 1, 2, true)], [], 25)], []);
        var closed = book.CloseLoop(plan, via);
        Assert.Equal(["Home", "Here", "Shop", "Home"], closed.Stops.Select(s => s.Market.Station));
        Assert.False(closed.Stops[2].Buys[0].Pinned);
        Assert.Equal(2.0, closed.Stops[2].LegLy!.Value, 3);
        // Near home: the load is bought at the last stop and sold at the neighbour.
        var nearRun = book.CloseLoop(plan, near);
        Assert.Equal(["Home", "Here", "Neighbour"], nearRun.Stops.Select(s => s.Market.Station));
        Assert.Equal("gold", Assert.Single(nearRun.Stops[1].Buys).Symbol);
    }

    [Fact]
    public void The_book_counts_what_it_holds_and_removes_old_markets()
    {
        var book = new PriceBook();
        var now = DateTimeOffset.Parse("2026-11-22T12:00:00Z");
        book.OnFeed("commodity/3", Commodity(1, "Fresh", "Sol", "2026-11-22T11:30:00Z", ("gold", 9000, 8900, 500, 0)));
        book.OnFeed("commodity/3", Commodity(2, "Week", "Sol", "2026-11-18T12:00:00Z", ("gold", 9000, 8900, 500, 0), ("beer", 100, 90, 50, 0)));
        book.OnFeed("commodity/3", Commodity(3, "Ancient", "Sol", "2026-08-01T12:00:00Z", ("gold", 9000, 8900, 500, 0)));

        var s = book.Stats(now);
        Assert.Equal((3, 4L, 3), (s.Markets, s.Prices, s.Eddn));
        Assert.Equal([1, 0, 1, 0, 1], s.Ages);
        Assert.Equal(DateTimeOffset.Parse("2026-08-01T12:00:00Z"), s.Oldest);

        var month = new PriceBookPrune(TimeSpan.FromDays(31));
        Assert.Equal(1, book.CountPrune(month, now));
        Assert.Equal(0, book.CountPrune(month with { CarriersOnly = true }, now));
        Assert.Equal(1, book.Prune(month, now));
        Assert.Null(book.Get(3));
        Assert.Equal(2, book.MarketCount);
    }

    [Fact]
    public void The_feed_counter_counts_per_schema_and_per_minute()
    {
        var c = new FeedCounter();
        var t = DateTimeOffset.Parse("2026-11-22T12:00:00Z");
        c.Count("https://eddn.edcd.io/schemas/commodity/3", true, t);
        c.Count("commodity/3/test", false, t.AddSeconds(10));
        c.Count("journal/1", false, t.AddSeconds(90));
        Assert.Equal((3L, 1L), (c.Total, c.Used));
        Assert.Equal(new SchemaCount("commodity/3", 2, 1), c.Schemas()[0]);
        Assert.Equal(1, c.PerMinute(t.AddSeconds(100)));
    }
}
