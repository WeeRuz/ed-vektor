using EdVektor.Journal;
using EdVektor.Services.Market;

namespace EdVektor.Services.Tests;

public class SupplyTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private static void Market(PriceBook book, long id, string station, string system, (double, double, double) pos, char pad,
        params (string Symbol, int Buy, int Stock)[] items)
    {
        book.PutSystem(system, pos);
        book.Put(new StoredMarket(id, station, system, "Coriolis", pad, 500, PriceSource.Eddn, Now.AddHours(-2),
            book.Rows(items.Select(i => (i.Symbol, (long)i.Buy, 0L, (long)i.Buy, (long)i.Stock, 0L, 2, 0)))));
    }

    private static PriceBook Book()
    {
        var book = new PriceBook();
        Market(book, 1, "Near Steel", "Near", (1, 0, 0), 'L', ("steel", 3000, 10_000));
        Market(book, 2, "Far Hub", "Far", (20, 0, 0), 'L', ("steel", 2900, 50_000), ("aluminium", 400, 30_000), ("liquidoxygen", 600, 8_000));
        Market(book, 3, "Small Pad", "Close", (0.5, 0, 0), 'M', ("aluminium", 300, 10_000));
        Market(book, 4, "Too Little", "Close", (0.6, 0, 0), 'L', ("liquidoxygen", 500, 20));
        return book;
    }

    private static readonly DepotResource[] Needs =
    [
        new("steel", "Steel", 5000, 1000, 1250),
        new("aluminium", "Aluminium", 2000, 0, 3239),
        new("liquidoxygen", "Liquid oxygen", 1500, 0, 1900),
        new("titanium", "Titanium", 100, 100, 5000), // done: not looked for
    ];

    [Fact]
    public void Nearest_seller_of_each_with_enough_stock_for_a_hold()
    {
        var plan = Book().FindSuppliers(new SupplyQuery(Needs, (0, 0, 0), 0, 720, LargePadOnly: true, IncludeCarriers: true, MaxAge: null), Now);
        Assert.Equal(3, plan.Supplies.Count);
        Assert.Equal("Near Steel", plan.Supplies[0].Nearest!.Market.Station);
        Assert.Equal(2, plan.Supplies[0].Sellers.Count);
        // The medium-pad station is left out.
        Assert.Equal("Far Hub", plan.Supplies[1].Nearest!.Market.Station);
        // 20 t of stock is not a hold's worth.
        Assert.Equal("Far Hub", plan.Supplies[2].Nearest!.Market.Station);
        Assert.Equal(20, plan.Supplies[2].Nearest!.DistanceLy!.Value, 3);
    }

    [Fact]
    public void Stations_that_sell_several_of_the_list()
    {
        var plan = Book().FindSuppliers(new SupplyQuery(Needs, (0, 0, 0), 0, 720, false, true, null), Now);
        var stop = Assert.Single(plan.Stops);
        Assert.Equal("Far Hub", stop.Market.Station);
        Assert.Equal(3, stop.Items.Count);
        Assert.Equal(4000 + 2000 + 1500, stop.Tons);
    }

    [Fact]
    public void Distance_limit_and_price_age()
    {
        var book = Book();
        var near = book.FindSuppliers(new SupplyQuery(Needs, (0, 0, 0), 5, 720, false, true, null), Now);
        Assert.Null(near.Supplies[2].Nearest);
        var fresh = book.FindSuppliers(new SupplyQuery(Needs, (0, 0, 0), 0, 720, false, true, TimeSpan.FromHours(1)), Now);
        Assert.All(fresh.Supplies, s => Assert.Null(s.Nearest));
    }
}
