using System.Text.Json.Nodes;
using EdVektor.Journal;
using EdVektor.Services.Alerts;
using EdVektor.Services.Spansh;

namespace EdVektor.Services.Tests;

public class MiningTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Hotspot_search_asks_for_ring_signals_nearest_first()
    {
        var q = SpanshHotspots.Query("Painite", " Hip 21991 ", 2);
        var f = q["filters"]!["ring_signals"]![0]!;
        Assert.Equal("Painite", (string)f["name"]!);
        Assert.Equal(2, (int)f["count"]![0]!);
        Assert.Null(f["value"]);
        Assert.Equal("<=>", (string)f["comparison"]!);
        Assert.Equal("asc", (string)q["sort"]![0]!["distance"]!["direction"]!);
        Assert.Equal("Hip 21991", (string)q["reference_system"]!);
    }

    [Fact]
    public void Hotspot_search_goes_from_coordinates_when_known()
    {
        var q = SpanshHotspots.Query("Painite", "Unknown far system", 1, (-1234.5, 10, 31000.25));
        Assert.Null(q["reference_system"]);
        Assert.Equal(-1234.5, (double)q["reference_coords"]!["x"]!);
        Assert.Equal(31000.25, (double)q["reference_coords"]!["z"]!);
    }

    [Fact]
    public async Task Hotspot_search_reports_the_request_and_answer_word_for_word()
    {
        var http = new FakeHttp
        {
            Answer = _ => new HttpResponseMessage(System.Net.HttpStatusCode.BadRequest) { Content = new StringContent("""{"error":"invalid request"}""") },
        };
        var reporter = new TestReporter();
        var spansh = new SpanshPlotter(new HttpClient(http), reporter);
        await Assert.ThrowsAsync<PlotException>(() => spansh.FindHotspotsAsync("Painite", "Sol", origin: (0, 0, 0)));
        var x = reporter.LastExchange!.Value;
        Assert.StartsWith("POST https://", x.Request);
        Assert.Contains("ring_signals", x.Request);
        Assert.Contains("reference_coords", x.Request);
        Assert.Equal(400, x.Status);
        Assert.Contains("invalid request", x.Answer);
    }

    [Fact]
    public void Hotspot_answers_are_read_in_each_shape_spansh_uses()
    {
        var bodies = new[]
        {
            JsonNode.Parse("""
                { "name":"Far 1", "system_name":"Far", "distance":42.5, "distance_to_arrival":300,
                  "rings":[ { "name":"Far 1 A Ring", "type":"Icy", "signals":[ { "name":"Painite", "count":1 }, { "name":"Void Opals", "count":2 } ] } ] }
                """)!.AsObject(),
            JsonNode.Parse("""
                { "name":"Near 2", "system_name":"Near", "distance":"8.25", "distance_to_arrival":1200, "reserve_level":"Pristine",
                  "rings":[
                    { "name":"Near 2 A Ring", "type":"Metal Rich", "signals":{ "signals":{ "Painite":3, "Platinum":1 }, "updateTime":"2026-01-01" } },
                    { "name":"Near 2 B Ring", "type":"Rocky", "signals":{ "Alexandrite":1 } } ] }
                """)!.AsObject(),
        };
        var hits = SpanshHotspots.Parse(bodies, "Painite");
        Assert.Equal(2, hits.Count);
        Assert.Equal("Near 2 A Ring", hits[0].Ring); // nearest first; B Ring has no Painite
        Assert.Equal(8.25, hits[0].DistanceLy);
        Assert.Equal(3, hits[0].CountOf("Painite"));
        Assert.Equal("Pristine", hits[0].Reserve);
        Assert.Equal("Far", hits[1].System);
        Assert.Equal(2, hits[1].CountOf("Void Opal")); // journal name vs Spansh's
    }

    private static Prospect P(string? core = null, double pct = 30) =>
        new(Now, ProspectContent.High, core, core is null ? null : "opal", [new ProspectMaterial("platinum", "Platinum", pct)], 100);

    [Fact]
    public void Mining_alerts_say_what_the_asteroid_holds()
    {
        var notices = new List<MiningNotice>
        {
            new(MiningNoticeKind.Motherlode, P("Void Opal"), 0, 0, "Hip 21991 2 A Ring", Now),
            new(MiningNoticeKind.Prospect, P(pct: 32.4), 0, 0, "Hip 21991 2 A Ring", Now),
            new(MiningNoticeKind.HoldFull, null, 256, 256, "Hip 21991 2 A Ring", Now),
        };
        var a = MiningAlerts.From(notices, _ => true, Now);
        Assert.Equal(["Motherlode · Void Opal", "Good asteroid · Platinum 32%", "Cargo hold full"], a.Select(x => x.Title));
        Assert.Equal("Motherlode. Void Opal. Crack it.", a[0].Speech);
        Assert.Equal("Good asteroid. Platinum, 32 percent.", a[1].Speech);
        Assert.Equal("Material content: High · Hip 21991 2 A Ring", a[1].Text);
        Assert.Equal("256 of 256 t · Hip 21991 2 A Ring", a[2].Text);
        Assert.Equal(AlertTone.Gold, a[0].Tone);
    }

    [Fact]
    public void Mining_alerts_follow_their_switches()
    {
        var notices = new List<MiningNotice> { new(MiningNoticeKind.Motherlode, P("Void Opal"), 0, 0, null, Now) };
        Assert.Empty(MiningAlerts.From(notices, k => k != AlertKind.MiningMotherlode, Now));
        Assert.Contains(AlertKind.MiningHoldFull, AlertKind.All);
        Assert.Equal(AlertKind.MiningProspect, AlertKind.Find("mining_prospect"));
    }
}
