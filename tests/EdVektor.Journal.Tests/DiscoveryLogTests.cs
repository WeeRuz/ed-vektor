using System.Text.Json;

namespace EdVektor.Journal.Tests;

public class DiscoveryLogTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private static DiscoveryLog Feed(params string[] lines)
    {
        var log = new DiscoveryLog();
        var i = 0;
        foreach (var line in lines)
        {
            using var doc = JsonDocument.Parse(line);
            var name = doc.RootElement.GetProperty("event").GetString()!;
            if (DiscoveryLog.Events.Contains(name)) log.Observe(name, T0.AddMinutes(i++), doc.RootElement);
        }
        return log;
    }

    [Fact]
    public void Sales_keep_station_systems_and_earnings()
    {
        var log = Feed(
            """{"event":"Docked","StationName":"Chelbin Service Station","StarSystem":"Wolf 397"}""",
            """{"event":"MultiSellExplorationData","Discovered":[{"SystemName":"Crab Pulsar","NumBodies":9},{"SystemName":"HD 46264","NumBodies":2}],"BaseValue":491653,"Bonus":27000,"TotalEarnings":518653}""",
            """{"event":"SellOrganicData","BioData":[{"Species_Localised":"Bacterium Acies","Variant_Localised":"Bacterium Acies - Magenta","Value":1000000,"Bonus":4000000}]}""",
            """{"event":"Undocked","StationName":"Chelbin Service Station"}""",
            """{"event":"SellExplorationData","Systems":["Sol"],"BaseValue":100,"Bonus":0,"TotalEarnings":100}""");

        Assert.Equal(3, log.Sales.Count);
        var carto = log.Sales[0];
        Assert.Equal(SaleKind.Cartographics, carto.Kind);
        Assert.Equal("Chelbin Service Station", carto.Station);
        Assert.Equal("Wolf 397", carto.System);
        Assert.Equal(518653, carto.Total);
        Assert.Equal(27000, carto.Bonus);
        Assert.Equal(["Crab Pulsar", "HD 46264"], carto.Items.Select(i => i.Name));
        Assert.Equal(9, carto.Items[0].Count);

        var bio = log.Sales[1];
        Assert.Equal(SaleKind.Exobiology, bio.Kind);
        Assert.Equal(5_000_000, bio.Total);
        Assert.Equal("Bacterium Acies - Magenta", bio.Items[0].Name);

        Assert.Null(log.Sales[2].Station);
    }

    [Fact]
    public void Deaths_keep_place_killers_and_rebuy()
    {
        var log = Feed(
            """{"event":"LoadGame","Ship":"explorer_nx","Ship_Localised":"Caspian Explorer","ShipName":""}""",
            """{"event":"FSDJump","StarSystem":"Bleia AB-C d1","SystemAddress":10}""",
            """{"event":"Touchdown","Body":"Bleia AB-C d1 3 a","BodyID":5}""",
            """{"event":"Died","Killers":[{"Name":"Cmdr Pirate","Ship":"vulture","Rank":"Elite"}]}""",
            """{"event":"Resurrect","Option":"rebuy","Cost":2500000,"Bankrupt":false}""",
            """{"event":"Died"}""");

        Assert.Equal(2, log.Deaths.Count);
        var d = log.Deaths[0];
        Assert.Equal("Bleia AB-C d1", d.System);
        Assert.Equal("Bleia AB-C d1 3 a", d.Body);
        Assert.Equal("Caspian Explorer", d.Ship);
        Assert.Equal(["Cmdr Pirate"], d.Killers);
        Assert.Equal(2_500_000, d.RebuyCost);
        Assert.Empty(log.Deaths[1].Killers);
        Assert.Null(log.Deaths[1].RebuyCost);
    }

    [Fact]
    public void Footfalls_count_once_per_body_and_only_on_planets()
    {
        var log = Feed(
            """{"event":"Disembark","OnPlanet":true,"OnStation":false,"SystemAddress":10,"Body":"Bleia AB-C d1 3 a","BodyID":5}""",
            """{"event":"Disembark","OnPlanet":true,"OnStation":false,"SystemAddress":10,"Body":"Bleia AB-C d1 3 a","BodyID":5}""",
            """{"event":"Disembark","OnPlanet":false,"OnStation":true,"SystemAddress":10,"Body":"Some Station","BodyID":9}""");

        var f = Assert.Single(log.Footfalls);
        Assert.Equal(5, f.BodyId);
        Assert.Equal(T0, f.Timestamp);
    }
}
