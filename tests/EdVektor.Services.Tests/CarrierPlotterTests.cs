using System.Net;
using System.Text;
using EdVektor.Services.Spansh;

namespace EdVektor.Services.Tests;

public class CarrierPlotterTests
{
    private static HttpResponseMessage Answer(HttpStatusCode code, string body) => new(code) { Content = new StringContent(body) };

    // Sol → Achenar (a stop, listed twice: arriving and a 0 ly "leaving" row with a restock) → Colonia.
    private const string Result = """
        {"job":"FC-1","state":"completed","status":"ok","result":{"jumps":[
          {"name":"Sol","id64":10477373803,"x":0,"y":0,"z":0,"distance":0,"distance_to_destination":179,"fuel_in_tank":1000,"fuel_used":0,
           "tritium_in_market":500,"has_icy_ring":false,"is_system_pristine":false,"must_restock":false,"restock_amount":0,"is_desired_destination":true},
          {"name":"Achenar","id64":164098653,"x":67.5,"y":-119.4,"z":24.8,"distance":179,"distance_to_destination":0,"fuel_in_tank":960,"fuel_used":40,
           "tritium_in_market":500,"has_icy_ring":true,"is_system_pristine":true,"must_restock":false,"restock_amount":0,"is_desired_destination":true},
          {"name":"Achenar","id64":164098653,"x":67.5,"y":-119.4,"z":24.8,"distance":0,"distance_to_destination":21900,"fuel_in_tank":1000,"fuel_used":0,
           "tritium_in_market":460,"has_icy_ring":true,"is_system_pristine":true,"must_restock":true,"restock_amount":40,"is_desired_destination":true},
          {"name":"Colonia","id64":3238296097059,"x":-9530.5,"y":-910.3,"z":19808.1,"distance":499.8,"distance_to_destination":0,"fuel_in_tank":890,"fuel_used":110,
           "tritium_in_market":460,"has_icy_ring":false,"is_system_pristine":false,"must_restock":false,"restock_amount":0,"is_desired_destination":true}
        ]}}
        """;

    [Fact]
    public void Sends_the_form_spansh_expects()
    {
        var calculate = SpanshPlotter.CarrierForm(new CarrierRequest(" Sol ", ["Achenar", " ", "Colonia"], CapacityUsed: 3200));
        Assert.Equal(
            [("source", "Sol"), ("destinations", "Achenar"), ("destinations", "Colonia"), ("capacity", "25000"), ("mass", "25000"),
             ("capacity_used", "3200"), ("calculate_starting_fuel", "1")],
            calculate.Select(kv => (kv.Key, kv.Value)));

        var aboard = SpanshPlotter.CarrierForm(new CarrierRequest("Sol", ["Colonia"], Squadron: true, FuelLoaded: 800, TritiumStored: 12000))
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        Assert.Equal("60000", aboard["capacity"]);
        Assert.Equal("15000", aboard["mass"]);
        Assert.Equal("0", aboard["calculate_starting_fuel"]);
        Assert.Equal("800", aboard["fuel_loaded"]);
        Assert.Equal("12000", aboard["tritium_stored"]);
    }

    [Fact]
    public async Task Plots_and_folds_the_stops_on_the_way()
    {
        var http = new FakeHttp
        {
            Answer = r => r.Method == HttpMethod.Post ? Answer(HttpStatusCode.Accepted, """{"job":"FC-1","status":"queued"}""") : Answer(HttpStatusCode.OK, Result),
        };
        var plotter = new SpanshPlotter(new HttpClient(http), new TestReporter()) { FirstPoll = TimeSpan.Zero };

        var route = await plotter.PlotAsync(new CarrierRequest("Sol", ["Achenar", "Colonia"]));

        Assert.Equal("https://spansh.co.uk/api/fleetcarrier/route", http.Requests[0].Request.RequestUri!.ToString());
        Assert.Contains("destinations=Achenar", Encoding.UTF8.GetString(http.Requests[0].Body));
        Assert.Equal(["Sol", "Achenar", "Colonia"], route.Jumps.Select(j => j.Name));
        var achenar = route.Jumps[1];
        Assert.Equal(40, achenar.RestockAmount);
        Assert.Equal(1000, achenar.FuelInTank);
        Assert.Equal(460, achenar.TritiumInMarket);
        Assert.Equal(179, achenar.Distance);
        Assert.True(achenar.HasIcyRing && achenar.IsPristine);
        Assert.Equal(2, route.JumpCount);
        Assert.Equal(150, route.TritiumUsed);
        Assert.Equal(1, route.Restocks);
        Assert.Equal(TimeSpan.FromMinutes(40), route.Duration);
        Assert.Equal("https://spansh.co.uk/fleet-carrier/results/FC-1", route.WebUrl);
    }

    [Theory]
    [InlineData(1001, 0)]
    [InlineData(null, 30000)]
    public async Task Refuses_what_a_carrier_can_not_hold(int? fuel, int used)
    {
        var plotter = new SpanshPlotter(new HttpClient(new FakeHttp()), new TestReporter());
        await Assert.ThrowsAsync<PlotException>(() => plotter.PlotAsync(new CarrierRequest("Sol", ["Colonia"], CapacityUsed: used, FuelLoaded: fuel)));
    }
}
