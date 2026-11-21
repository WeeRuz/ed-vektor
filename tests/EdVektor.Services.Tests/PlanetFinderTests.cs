using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using EdVektor.Journal.Exo;
using EdVektor.Services.Exobiology;
using EdVektor.Services.Spansh;

namespace EdVektor.Services.Tests;

public class PlanetFinderTests
{
    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private const string Sys = "Blau Eur MN-R d5-9";

    // A planet from EDEXO's test set, as Spansh's bodies search writes it (g, atm, km, AU, days).
    private static string Planet(string name, int bodyId, string extra = "") => $$"""
        {"id64":{{bodyId}},"body_id":{{bodyId}},"name":"{{Sys}} {{name}}","type":"Planet","subtype":"High metal content world","distance":12.5,
         "distance_to_arrival":7697.58,"gravity":0.2317,"radius":1578.64,"earth_masses":0.014207,"surface_temperature":167.8,
         "surface_pressure":0.0023866,"atmosphere":"Thin Ammonia","atmosphere_composition":[{"name":"Ammonia","share":100}],
         "solid_composition":[{"name":"Rock","share":65.87},{"name":"Metal","share":34.13}],
         "materials":[{"name":"Iron","share":21.8},{"name":"Nickel","share":16.49},{"name":"Sulphur","share":15.27},{"name":"Carbon","share":12.84}],
         "volcanism_type":"No volcanism","is_landable":true,"semi_major_axis":0.000364,"orbital_eccentricity":0.17,"orbital_period":60.66,
         "rotational_period":-164.6,"is_rotational_period_tidally_locked":false,
         "parents":[{"id64":{{14L << 55}},"type":"Null"},{"id64":{{2L << 55}},"type":"Star"},{"id64":0,"type":"Null"}],
         "signals":[{"name":"Biological","count":3}],"updated_at":"2026-10-01 12:00:00+00",
         "system_name":"{{Sys}}","system_id64":320688278323,"system_x":4593.59,"system_y":862.94,"system_z":4579.28{{extra}}}
        """;

    private static readonly string Bodies = $$"""
        {"count":4,"results":[
          {{Planet("B 3", 15)}},
          {{Planet("B 4", 16, ",\"landmarks\":[{\"type\":\"Stratum\",\"subtype\":\"Stratum Tectonicas\",\"value\":19010800}]")}},
          {{Planet("B 5", 17, ",\"genuses\":[\"Bacterium\",\"Osseus\"]")}},
          {{Planet("B 6", 18, ",\"genuses\":[{\"name\":\"Stratum\"}]")}}
        ]}
        """;

    private const string Stars = """
        {"count":2,"results":[
          {"name":"Blau Eur MN-R d5-9 A","body_id":1,"type":"Star","subtype":"F (White) Star","spectral_class":"F0","luminosity_class":"VI",
           "solar_masses":1.363,"solar_radius":1.1826,"surface_temperature":7457,"absolute_magnitude":3.357,"distance_to_arrival":0,
           "system_id64":320688278323},
          {"name":"Blau Eur MN-R d5-9 B","body_id":2,"type":"Star","subtype":"M (Red dwarf) Star","spectral_class":"M5","luminosity_class":"Va",
           "solar_masses":0.375,"solar_radius":0.4986,"surface_temperature":2823,"absolute_magnitude":9.452,"distance_to_arrival":7475.93,
           "system_id64":320688278323}
        ]}
        """;

    private static FakeHttp Spansh(string systems = """{"count":1,"results":[{"id64":320688278323,"name":"Blau Eur MN-R d5-9","population":0}]}""") => new()
    {
        Answer = r =>
        {
            var body = r.Content!.ReadAsStringAsync().Result;
            if (r.RequestUri!.ToString().EndsWith("/systems/search", StringComparison.Ordinal)) return Json(systems);
            return Json(body.Contains("\"Star\"") ? Stars : Bodies);
        },
    };

    private static readonly FinderQuery Query = new("stratum_stratum_tectonicas", (4590, 860, 4570), 250);

    [Fact]
    public async Task Finds_untouched_planets_and_says_why_the_others_are_left_out()
    {
        var http = Spansh();
        var finder = new PlanetFinder(new SpanshPlotter(new HttpClient(http), new TestReporter()));

        var (found, stats) = await finder.FindAsync(Query);

        var first = JsonNode.Parse(http.Requests[0].Body)!.AsObject();
        Assert.Equal("https://spansh.co.uk/api/bodies/search", http.Requests[0].Request.RequestUri!.ToString());
        Assert.Equal("Biological", first["filters"]!["signals"]![0]!["name"]!.GetValue<string>());
        Assert.Contains("High metal content world", first["filters"]!["subtype"]!["value"]!.AsArray().Select(v => v!.GetValue<string>()));
        Assert.Contains("Thin Ammonia", first["filters"]!["atmosphere"]!["value"]!.AsArray().Select(v => v!.GetValue<string>()));
        Assert.Equal(4590, first["reference_coords"]!["x"]!.GetValue<double>());

        Assert.Equal(4, stats.Examined);
        Assert.Equal(1, stats.Sampled);       // B 4: samples on record
        Assert.Equal(1, stats.MappedWithout); // B 5: mapped, no Stratum
        Assert.Equal(2, found.Count);
        Assert.Equal(FinderEvidence.NoRecord, found.Single(c => c.Body.EndsWith(" B 3")).Evidence);
        Assert.Equal(FinderEvidence.Mapped, found.Single(c => c.Body.EndsWith(" B 6")).Evidence);
        Assert.All(found, c => Assert.InRange(c.Chance, 0.01, 1));
        Assert.Equal(19_010_800 * 5, found[0].FirstLoggedValue);
        Assert.True(found[0].Score >= found[1].Score); // best first
    }

    [Fact]
    public async Task Leaves_out_populated_systems_and_planets_you_know_were_landed_on()
    {
        var finder = new PlanetFinder(new SpanshPlotter(new HttpClient(Spansh(
            """{"count":1,"results":[{"id64":320688278323,"population":12000}]}""")), new TestReporter()));
        var (found, stats) = await finder.FindAsync(Query);
        Assert.Empty(found);
        Assert.Equal(2, stats.Populated);

        finder = new PlanetFinder(new SpanshPlotter(new HttpClient(Spansh()), new TestReporter()));
        (found, stats) = await finder.FindAsync(Query, name => name.EndsWith(" B 3"));
        Assert.Single(found);
        Assert.Equal(1, stats.Footfalled);
    }

    [Fact]
    public void Searches_from_a_system_by_name_when_there_are_no_coordinates()
    {
        var species = EdVektor.Journal.Exo.ExoDb.Instance.Species.First(s => s.Id == "stratum_stratum_tectonicas");
        var byName = PlanetFinder.Search(species, new FinderQuery(species.Id, null, 300, ReferenceSystem: " Colonia "), 0);
        Assert.Equal("Colonia", (string)byName["reference_system"]!);
        Assert.Null(byName["reference_coords"]);
        var byCoords = PlanetFinder.Search(species, Query, 1);
        Assert.Equal(4590, (double)byCoords["reference_coords"]!["x"]!);
        Assert.Equal(1, (int)byCoords["page"]!);
        Assert.Throws<PlotException>(() => PlanetFinder.Search(species, new FinderQuery(species.Id, null, 300), 0));
    }

    [Fact]
    public void Turns_spansh_names_into_the_journals()
    {
        Assert.Equal("CarbonDioxide", SpanshBody.JournalAtmosphere("Thin Carbon dioxide"));
        Assert.Equal("NeonRich", SpanshBody.JournalAtmosphere("Hot thin Neon-rich"));
        Assert.Null(SpanshBody.JournalAtmosphere("No atmosphere"));
        Assert.Equal("High metal content body", SpanshBody.JournalPlanetClass("High metal content world"));
        Assert.Equal("Sudarsky class II gas giant", SpanshBody.JournalPlanetClass("Class II gas giant"));
        Assert.Equal("DA", SpanshBody.JournalStarType("White Dwarf (DA) Star"));
        Assert.Equal("M_RedGiant", SpanshBody.JournalStarType("M (Red giant) Star"));
        Assert.Equal("K", SpanshBody.JournalStarType("K (Yellow-Orange) Star"));
        Assert.Null(PlanetFinder.SpanshAtmospheres(["", "Ammonia"]));
        Assert.Contains("Hot thin Sulphur dioxide-rich", PlanetFinder.SpanshAtmospheres(["SulphurDioxide"])!);
    }

    [Fact]
    public void Targets_are_the_valuable_species_most_valuable_first()
    {
        var t = PlanetFinder.Targets();
        Assert.All(t, x => Assert.True(x.Value >= 10_000_000));
        Assert.Contains(t, x => x.Id == "stratum_stratum_tectonicas");
        Assert.True(t.SequenceEqual(t.OrderByDescending(x => x.Value)));
    }

    [Fact]
    public async Task Plots_spanshs_exobiology_route_with_the_species_on_record()
    {
        const string result = """
            {"job":"EX-1","status":"ok","result":[
              {"name":"Here","id64":1,"x":0,"y":0,"z":0,"jumps":0,"bodies":[]},
              {"name":"There","id64":2,"x":10,"y":0,"z":0,"jumps":1,"bodies":[
                {"name":"There 1","id64":5,"subtype":"High metal content world","distance_to_arrival":120,"landmark_value":24000000,
                 "landmarks":[{"type":"Stratum","subtype":"Stratum Tectonicas","count":1,"value":19010800},
                              {"type":"Bacterium","subtype":"Bacterium Aurasus","count":1,"value":1000000},
                              {"type":"Bacterium","subtype":"Bacterium Aurasus","count":2,"value":1000000}]}]}
            ]}
            """;
        var http = new FakeHttp
        {
            Answer = r => r.Method == HttpMethod.Post ? new HttpResponseMessage(HttpStatusCode.Accepted) { Content = new StringContent("""{"job":"EX-1"}""") } : Json(result),
        };
        var plotter = new SpanshPlotter(new HttpClient(http), new TestReporter()) { FirstPoll = TimeSpan.Zero };

        var route = await plotter.PlotAsync(new ExobiologyRequest("Here", 60, Radius: 100, MinValue: 10_000_000));

        Assert.Equal("https://spansh.co.uk/api/exobiology/route", http.Requests[0].Request.RequestUri!.ToString());
        var form = Encoding.UTF8.GetString(http.Requests[0].Body);
        Assert.Contains("radius=100", form);
        Assert.Contains("min_value=10000000", form);
        Assert.Equal(2, route.Systems.Count);
        var body = route.Systems[1].Bodies.Single();
        Assert.Equal(24_000_000, body.Value);
        Assert.Equal(2, body.Species.Count);
        Assert.Equal("Stratum Tectonicas", body.Species[0].Species);
        Assert.Equal(3, body.Species[1].Count);
        Assert.Equal("https://spansh.co.uk/exobiology/results/EX-1", route.WebUrl);
    }
}
