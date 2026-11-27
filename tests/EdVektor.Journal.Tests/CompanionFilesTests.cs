namespace EdVektor.Journal.Tests;

public class CompanionFilesTests
{
    [Fact]
    public void Spells_out_status_flags()
    {
        // Docked (bit 0) + Landing gear (2) + Shields up (3) + In main ship (24)
        var flags = 1 | 4 | 8 | (1 << 24);
        var c = CompanionFiles.Parse("Status.json",
            $$"""{ "timestamp":"2026-11-27T20:00:00Z", "event":"Status", "Flags":{{flags}}, "Flags2":0, "Pips":[4,8,0], "Fuel":{ "FuelMain":31.5, "FuelReservoir":0.6 } }""");

        Assert.Equal("Docked, fuel 31.5 t", c.Summary);
        Assert.Contains(c.Fields, f => f.Key == "Flags set" && f.Value == "Docked, Landing gear down, Shields up, In main ship");
        Assert.Contains(c.Fields, f => f.Key == "Fuel › FuelMain" && f.Value == "31.5");
        Assert.Null(c.ListName);
        Assert.Contains(c.Fields, f => f.Key == "Pips" && f.Value == "4, 8, 0");
    }

    [Fact]
    public void Status_without_flags_means_not_in_the_game() =>
        Assert.Equal("Not in the game", CompanionFiles.Parse("Status.json", """{ "event":"Status", "Flags":0 }""").Summary);

    [Fact]
    public void Lists_the_route()
    {
        var c = CompanionFiles.Parse("NavRoute.json",
            """{ "event":"NavRoute", "Route":[ { "StarSystem":"Sol", "StarClass":"G" }, { "StarSystem":"Alpha Centauri", "StarClass":"G" }, { "StarSystem":"Barnard's Star", "StarClass":"M" } ] }""");

        Assert.Equal("2 jumps to Barnard's Star", c.Summary);
        Assert.Equal("Route", c.ListName);
        Assert.Equal(["Sol", "Alpha Centauri", "Barnard's Star"], c.Items.Select(i => i.Label));
        Assert.Equal("StarClass M", c.Items[2].Details);
    }

    [Fact]
    public void Uses_localised_names_for_market_items()
    {
        var c = CompanionFiles.Parse("Market.json",
            """{ "event":"Market", "StationName":"Gasparde's Progress", "Items":[ { "id":128049154, "Name":"$gold_name;", "Name_Localised":"Gold", "Category":"$MARKET_category_metals;", "Category_Localised":"Metals", "BuyPrice":9000, "SellPrice":8800 } ] }""");

        Assert.Equal("Gasparde's Progress: 1 commodity", c.Summary);
        Assert.Contains("\"Gasparde's Progress\"", c.Json);
        Assert.Equal("Gold", c.Items[0].Label);
        Assert.Equal("Category Metals · BuyPrice 9,000 · SellPrice 8,800", c.Items[0].Details);
    }

    [Fact]
    public void Counts_everything_in_the_ship_locker() =>
        Assert.Equal("7 items", CompanionFiles.Parse("ShipLocker.json",
            """{ "event":"ShipLocker", "Items":[ { "Name":"a", "Count":2 } ], "Components":[ { "Name":"b", "Count":5 } ], "Data":[] }""").Summary);

    [Fact]
    public void A_half_written_file_is_shown_as_text()
    {
        var c = CompanionFiles.Parse("Market.json", """{ "event":"Market", "Items":[ """);
        Assert.StartsWith("Not readable", c.Summary);
        Assert.False(c.IsReadable);
        Assert.Contains("\"Market\"", c.Json);
    }

    [Fact]
    public void An_empty_file_is_empty() =>
        Assert.Same(CompanionContent.Empty, CompanionFiles.Parse("Cargo.json", "  "));
}
