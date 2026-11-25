using System.Net;
using EdVektor.Services.Gec;

namespace EdVektor.Services.Tests;

public class GecCatalogTests : IDisposable
{
    // Shaped like edastro.com/gec/json/all (EDSM's GMP format); made up for the test.
    private const string Answer = """
        [
          {"id":10,"type":"Sights and Scenery","type2":"","categoryId":7,"name":"The Test Lyceum","region":"Empyrean Straits",
           "galMapSearch":"Athaip WR-H d11-7577","coordinates":[334.969,-55.4375,23014.3],"summary":"A nested moon.",
           "poiUrl":"https://edastro.com/gec/view/10","rare":true,"rating":5.35,"source":"GEC"},
          {"id":11,"type":"Nebulae","name":"No coordinates","galMapSearch":"Nowhere"},
          {"id":12,"type":"","name":"Odd one","coordinates":["1.5","2","3"]}
        ]
        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "edvektor-gec-" + Guid.NewGuid().ToString("N"));
    private string Cache => Path.Combine(_folder, "gec-pois.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [Fact]
    public void Reads_the_catalog()
    {
        var pois = GecCatalog.Parse(Answer);
        Assert.Equal(2, pois.Count);
        var p = pois[0];
        Assert.Equal("The Test Lyceum", p.Name);
        Assert.Equal("Athaip WR-H d11-7577", p.System);
        Assert.Equal("Sights and Scenery", p.Type);
        Assert.Null(p.Type2);
        Assert.Equal(23014.3, p.Z, 3);
        Assert.True(p.Rare);
        Assert.Equal("https://edastro.com/gec/view/10", p.Url);
        // A POI without a type or system still shows, under "Other" and its own name.
        Assert.Equal(("Other", "Odd one", 1.5), (pois[1].Type, pois[1].System, pois[1].X));
    }

    [Fact]
    public async Task Fetches_once_a_week_and_keeps_the_file_when_EDAstro_is_down()
    {
        var http = new FakeHttp { Answer = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Answer) } };
        var clock = new TestClock(DateTimeOffset.Parse("2026-11-22T12:00:00Z"));
        var catalog = new GecCatalog(new HttpClient(http), Cache, clock);

        var first = await catalog.LoadAsync();
        Assert.Equal(2, first.Pois.Count);
        Assert.Single(http.Requests);

        clock.Now = clock.Now.AddDays(3);
        Assert.Equal(2, (await catalog.LoadAsync()).Pois.Count);
        Assert.Single(http.Requests); // from the file

        clock.Now = clock.Now.AddDays(5);
        http.Answer = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        var down = await catalog.LoadAsync();
        Assert.Equal(2, down.Pois.Count); // still the file
        Assert.Equal("EDAstro answered 503", down.Error);
        Assert.Equal(2, http.Requests.Count);

        // A new run reads the file too.
        var again = await new GecCatalog(new HttpClient(new FakeHttp { Answer = _ => throw new HttpRequestException("offline") }), Cache, clock)
            .LoadAsync();
        Assert.Equal(2, again.Pois.Count);
        Assert.Equal("EDAstro could not be reached", again.Error);
    }
}
