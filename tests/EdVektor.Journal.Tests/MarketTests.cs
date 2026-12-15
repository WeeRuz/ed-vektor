using System.Text.Json;

namespace EdVektor.Journal.Tests;

public class MarketTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private const string MarketJson = """
        { "timestamp":"2026-11-22T16:00:00Z", "event":"Market", "MarketID":128138744, "StationName":"Chelbin Service Station",
          "StationType":"Orbis", "StarSystem":"Wolf 397", "Items":[
          { "id":128049152, "Name":"$platinum_name;", "Name_Localised":"Platinum", "Category":"$MARKET_category_metals;", "Category_Localised":"Metals",
            "BuyPrice":0, "SellPrice":61000, "MeanPrice":55000, "StockBracket":0, "DemandBracket":3, "Stock":0, "Demand":1500, "Consumer":true, "Producer":false, "Rare":false },
          { "id":128049202, "Name":"$HydrogenFuel_Name;", "Name_Localised":"Hydrogen Fuel", "Category":"$MARKET_category_chemicals;", "Category_Localised":"Chemicals",
            "BuyPrice":80, "SellPrice":75, "MeanPrice":110, "StockBracket":3, "DemandBracket":0, "Stock":50000, "Demand":0, "Consumer":false, "Producer":true, "Rare":false },
          { "id":128066403, "Name":"$drones_name;", "Category":"$MARKET_category_nonmarketable;",
            "BuyPrice":101, "SellPrice":101, "MeanPrice":101, "StockBracket":3, "DemandBracket":3, "Stock":9999, "Demand":9999, "Consumer":false, "Producer":false, "Rare":false }
        ] }
        """;

    [Fact]
    public void Market_json_is_read_with_names_categories_and_prices()
    {
        var m = MarketFile.Parse(MarketJson)!;
        Assert.Equal(128138744, m.MarketId);
        Assert.Equal("Chelbin Service Station", m.StationName);
        Assert.Equal("Wolf 397", m.StarSystem);
        Assert.Equal(3, m.Items.Count);

        var pt = m.Items[0];
        Assert.Equal("platinum", pt.Symbol);
        Assert.Equal("Platinum", pt.Name);
        Assert.Equal("Metals", pt.Category);
        Assert.False(pt.CanBuy);
        Assert.True(pt.CanSell);
        Assert.Equal(55000, pt.MeanPrice);

        Assert.Equal("hydrogenfuel", m.Items[1].Symbol);
        Assert.True(m.Items[1].CanBuy);
        // No localised name: the catalogue's name.
        Assert.Equal("Limpets", m.Items[2].Name);
    }

    [Fact]
    public void Market_json_without_items_is_no_market() =>
        Assert.Null(MarketFile.Parse("""{ "timestamp":"2026-11-22T16:00:00Z", "event":"Market", "MarketID":1, "StationName":"X" }"""));

    [Theory]
    [InlineData("$gold_name;", "gold")]
    [InlineData("$HydrogenFuel_Name;", "hydrogenfuel")]
    [InlineData("Gold", "gold")]
    [InlineData("lowtemperaturediamond", "lowtemperaturediamond")]
    public void Commodity_symbols_agree(string raw, string symbol) => Assert.Equal(symbol, Commodity.Symbol(raw));

    private static TradeTracker Feed(params string[] lines)
    {
        var t = new TradeTracker();
        var i = 0;
        foreach (var line in lines)
        {
            using var doc = JsonDocument.Parse(line);
            var name = doc.RootElement.GetProperty("event").GetString()!;
            if (TradeTracker.Events.Contains(name)) t.Observe(name, T0.AddMinutes(i++), doc.RootElement);
        }
        return t;
    }

    [Fact]
    public void Trades_follow_the_station_the_hold_and_what_was_paid()
    {
        var t = Feed(
            """{"event":"Docked","StationName":"Abe Ring","StarSystem":"Sol","MarketID":42}""",
            """{"event":"MarketBuy","MarketID":42,"Type":"gold","Type_Localised":"Gold","Count":10,"BuyPrice":9000,"TotalCost":90000}""",
            """{"event":"MarketBuy","MarketID":42,"Type":"gold","Type_Localised":"Gold","Count":10,"BuyPrice":9200,"TotalCost":92000}""",
            """{"event":"Cargo","Vessel":"Ship","Count":25,"Inventory":[{"Name":"gold","Name_Localised":"Gold","Count":20,"Stolen":0},{"Name":"painite","Count":5,"Stolen":0}]}""",
            """{"event":"Undocked","StationName":"Abe Ring"}""");

        Assert.Null(t.DockedMarketId);
        Assert.Equal(2, t.Trades.Count);
        Assert.Equal("Sol", t.Trades[0].System);
        Assert.Equal("Abe Ring", t.Trades[0].Station);
        Assert.Equal(9100, t.AvgPaid("gold"));
        Assert.Null(t.AvgPaid("painite"));
        Assert.Equal(2, t.Hold!.Count);
        Assert.Equal("Painite", t.Hold[1].Name);
        Assert.Equal("Metals", CommodityCatalog.CategoryOf("gold"));
        Assert.Equal("Low Temperature Diamonds", CommodityCatalog.NameOf("lowtemperaturediamond"));
        Assert.True(CommodityCatalog.BySymbol("eraninpearlwhisky")!.Rare);
        Assert.Equal("gold", CommodityCatalog.ByName("gold")!.Symbol);

        // Half the gold is sold: what is left keeps the same average price paid.
        t.Observe("Docked", T0.AddHours(1), JsonDocument.Parse("""{"event":"Docked","StationName":"Galileo","StarSystem":"Sol","MarketID":43}""").RootElement);
        t.Observe("MarketSell", T0.AddHours(1), JsonDocument.Parse(
            """{"event":"MarketSell","MarketID":43,"Type":"gold","Type_Localised":"Gold","Count":10,"SellPrice":10000,"TotalSale":100000,"AvgPricePaid":9100}""").RootElement);
        Assert.Equal(43, t.DockedMarketId);
        Assert.Equal(9100, t.AvgPaid("gold"));
        var sale = t.Trades[^1];
        Assert.Equal(TradeKind.Sell, sale.Kind);
        Assert.Equal(9000, sale.Profit);
        Assert.Equal("Galileo", sale.Station);
    }

    [Fact]
    public void A_cargo_event_without_inventory_leaves_the_hold_to_cargo_json()
    {
        var t = Feed(
            """{"event":"Cargo","Vessel":"Ship","Count":4,"Inventory":[{"Name":"gold","Count":4,"Stolen":0}]}""",
            """{"event":"Cargo","Vessel":"Ship","Count":6}""",
            """{"event":"Cargo","Vessel":"SRV","Count":0,"Inventory":[]}""");
        Assert.Equal(4, t.Hold!.Single().Count);

        Assert.True(t.ApplyCargoFile([new CargoItem("gold", "Gold", 6, 0, 0)], T0.AddMinutes(5)));
        Assert.Equal(6, t.Hold!.Single().Count);
        // An older Cargo.json does not undo a newer hold.
        Assert.False(t.ApplyCargoFile([], T0.AddMinutes(-5)));
    }

    [Fact]
    public void Mission_cargo_is_added_up_with_the_rest()
    {
        using var doc = JsonDocument.Parse(
            """{"event":"Cargo","Vessel":"Ship","Count":12,"Inventory":[{"Name":"gold","Count":8,"Stolen":0},{"Name":"gold","MissionID":7,"Count":4,"Stolen":0}]}""");
        var hold = CargoFile.Parse(doc.RootElement)!.Value.Items;
        var gold = Assert.Single(hold);
        Assert.Equal(12, gold.Count);
        Assert.Equal(4, gold.MissionCount);
    }

    [Fact]
    public void Ejected_or_lost_cargo_takes_its_share_of_the_cost()
    {
        var t = Feed(
            """{"event":"MarketBuy","Type":"gold","Count":10,"BuyPrice":9000,"TotalCost":90000}""",
            """{"event":"EjectCargo","Type":"gold","Count":4,"Abandoned":true}""");
        Assert.Equal(9000, t.AvgPaid("gold"));
        t.Observe("Died", T0.AddHours(1), JsonDocument.Parse("""{"event":"Died"}""").RootElement);
        Assert.Null(t.AvgPaid("gold"));
        Assert.Empty(t.Hold!);
    }

    [Fact]
    public void The_hold_size_comes_from_the_loadout()
    {
        var t = Feed("""{"event":"Loadout","Ship":"type9","CargoCapacity":784}""");
        Assert.Equal(784, t.CargoCapacity);
        Assert.Equal("type9", t.Ship);
        Assert.Equal('L', EdVektor.Journal.Fleet.ShipCatalog.PadOf(t.Ship));
        Assert.Equal('M', EdVektor.Journal.Fleet.ShipCatalog.PadOf("python"));
        Assert.Equal('S', EdVektor.Journal.Fleet.ShipCatalog.PadOf("cobramkiii"));
        Assert.False(t.Observe("Loadout", T0, JsonDocument.Parse("""{"event":"Loadout","CargoCapacity":784}""").RootElement));
    }

    [Fact]
    public void Docked_stations_are_kept_with_their_services()
    {
        var t = Feed(
            """{"event":"Docked","StationName":"Jameson Memorial","StationType":"Orbis","StarSystem":"Shinrarta Dezhra","MarketID":128666762,"StationEconomy":"$economy_HighTech;","StationEconomy_Localised":"High Tech","StationServices":["dock","commodities","materialtrader","techBroker","facilitator","exploration","shipyard","outfitting"],"DistFromStarLS":346.0,"LandingPads":{"Small":17,"Medium":18,"Large":9}}""",
            """{"event":"Location","Docked":true,"StationName":"Ore Point","StationType":"Outpost","StarSystem":"Ross 33","MarketID":42,"StationEconomy":"$economy_Extraction;","StationServices":["materialtrader"]}""",
            """{"event":"Location","Docked":false,"StarSystem":"Sol"}""");
        Assert.Equal(2, t.Stations.Count);
        var j = t.Stations[128666762];
        Assert.Equal("Jameson Memorial", j.Name);
        Assert.Equal("High Tech", j.Economy);
        Assert.Equal(TraderKind.Encoded, j.Trader);
        Assert.Equal(BrokerKind.Guardian, j.Broker);
        Assert.Equal('L', j.Pad);
        Assert.Equal(346.0, j.DistanceLs);
        Assert.True(j.Services.HasFlag(StationServices.InterstellarFactors | StationServices.UniversalCartographics | StationServices.Shipyard));
        Assert.Equal(TraderKind.Raw, t.Stations[42].Trader);
        Assert.Null(t.Stations[42].Pad);
    }
}
