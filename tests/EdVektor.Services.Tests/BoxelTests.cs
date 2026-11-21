using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EdVektor.Journal;
using EdVektor.Services.Boxels;
using EdVektor.Services.Spansh;

namespace EdVektor.Services.Tests;

public class BoxelTests
{
    private static BoxelName B(string s) => BoxelName.Parse(s)!;

    private static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static string Systems(long count, params string[] names) =>
        new JsonObject
        {
            ["count"] = count,
            ["results"] = new JsonArray([.. names.Select((n, i) => (JsonNode)new JsonObject { ["name"] = n, ["x"] = 1.0 + i, ["y"] = 2.0, ["z"] = 3.0, ["distance"] = 10.0 + i })]),
        }.ToJsonString();

    private static (BoxelLookup Lookup, FakeHttp Http, TestReporter Spansh, TestReporter Edsm) Fake(Func<HttpRequestMessage, string, HttpResponseMessage> answer)
    {
        var http = new FakeHttp();
        http.Answer = r => answer(r, r.Content?.ReadAsStringAsync().Result ?? "");
        var client = new HttpClient(http);
        var spansh = new TestReporter();
        var edsm = new TestReporter();
        return (new BoxelLookup(new SpanshPlotter(client, spansh), client, edsm), http, spansh, edsm);
    }

    // ---- Names ----

    [Fact]
    public void Reads_a_boxel_name_and_a_system_in_it()
    {
        var b = B("Dryeia Prao DB-U d4-18");
        Assert.Equal("Dryeia Prao DB-U d4", b.Label);
        Assert.Equal("Dryeia Prao DB-U d4-", b.Prefix);
        Assert.Equal("Dryeia Prao DB-U d4-40", b.SystemName(40));
        Assert.Equal(b, B("dryeia prao db-u D4"));
        Assert.Equal("Col 285 Sector AB-C d3", B("Col 285 Sector AB-C d3-1").Label);
        Assert.Equal("Eorgh Prou JH-V c", B("Eorgh Prou JH-V c").Prefix);
        Assert.Equal(('d', "4", "DB-U"), (b.Mass, b.Number, b.Letters));
    }

    [Fact]
    public void A_boxel_numbered_0_has_no_dash_in_its_system_names()
    {
        // "Eord Ploe BW-C d769" is system 769 of boxel "Eord Ploe BW-C d" (the game leaves out "0-").
        Assert.Equal((B("Eord Ploe BW-C d"), 769), BoxelName.Split("Eord Ploe BW-C d769"));
        var zero = B("Eord Ploe BW-C d");
        Assert.True(zero.IsZero);
        Assert.Equal(zero, B("Eord Ploe BW-C d0"));
        Assert.Equal("Eord Ploe BW-C d", zero.Prefix);
        Assert.Equal("Eord Ploe BW-C d12", zero.SystemName(12));
        Assert.Equal(769, zero.IndexOf("Eord Ploe BW-C d769"));
        Assert.Null(zero.IndexOf("Eord Ploe BW-C d7-69"));
        Assert.Null(B("Eord Ploe BW-C d7").IndexOf("Eord Ploe BW-C d769"));
        Assert.Null(BoxelName.Split("Eord Ploe BW-C d7-"));
        // Written by a person, "… d4" is the boxel, not system 4.
        Assert.False(B("Dryeia Prao DB-U d4").IsZero);
        // Spansh's count for "… d*" is of every number, so it says nothing of the size.
        var k = new BoxelKnown { SpanshOk = true, SpanshRows = 3, SpanshTotal = 900 };
        k.Add(zero, "Eord Ploe BW-C d769", null, true);
        k.Add(zero, "Eord Ploe BW-C d4-1000", null, true);
        Assert.Equal(770, k.SizeGuess);
        Assert.Equal(770, BoxelFinder.SizeFrom(zero, ["Eord Ploe BW-C d769", "Eord Ploe BW-C d4-1000"], 900));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Sol")]
    [InlineData("Proxima Centauri")]
    [InlineData("Dryeia Prao DB-U")]
    [InlineData("Dryeia Prao DB-U x4")]
    [InlineData("Dryeia Prao DB-U d4x")]
    [InlineData("Dryeia Prao DB-U d4-x")]
    [InlineData("Dryeia Prao DBU d4")]
    public void Refuses_what_is_not_a_boxel(string name) => Assert.Null(BoxelName.Parse(name));

    [Fact]
    public void Finds_the_number_only_in_the_same_boxel()
    {
        var b = B("Dryeia Prao DB-U d4");
        Assert.Equal(18, b.IndexOf("Dryeia Prao DB-U d4-18"));
        Assert.Equal(0, b.IndexOf("dryeia prao db-u d4-0"));
        Assert.Null(b.IndexOf("Dryeia Prao DB-U d44-3"));
        Assert.Null(b.IndexOf("Dryeia Prao DB-U d4-"));
        Assert.Null(b.IndexOf("Dryeia Prao DB-U d4-1x"));
        Assert.Null(b.IndexOf("Sol"));
        Assert.Equal((B("A BC-D e1"), 7), BoxelName.Split("A BC-D e1-7"));
        Assert.Equal((B("A BC-D e"), 1), BoxelName.Split("A BC-D e1"));
    }

    // ---- What the game shows exists ----

    [Fact]
    public void A_target_or_jump_proves_every_lower_number()
    {
        var proofs = new BoxelProofs();
        static JsonElement E(string json) => JsonDocument.Parse(json).RootElement;
        Assert.True(proofs.Observe("FSDTarget", default, E("""{"Name":"Dryeia Prao DB-U d4-40","SystemAddress":1}""")));
        Assert.False(proofs.Observe("FSDJump", default, E("""{"StarSystem":"Dryeia Prao DB-U d4-12"}""")));
        Assert.False(proofs.Observe("FSDJump", default, E("""{"StarSystem":"Sol"}""")));
        Assert.False(proofs.Observe("Scan", default, E("""{"StarSystem":"Dryeia Prao DB-U d4-90"}""")));
        Assert.True(proofs.Add("Dryeia Prao DB-U d4-41"));
        Assert.Equal(41, proofs.HighestIn(B("Dryeia Prao DB-U d4")));
        Assert.Null(proofs.HighestIn(B("Dryeia Prao DB-U d5")));
    }

    // ---- What is logged ----

    [Fact]
    public void The_size_is_the_highest_logged_number_plus_one_and_nothing_else()
    {
        var b = B("Dryeia Prao DB-U d4");
        Assert.Equal(0, new BoxelKnown().SizeGuess);
        // Spansh's name search is loose: 200 hits, of which two are in the boxel; EDSM has a higher one.
        var k = new BoxelKnown { SpanshOk = true, EdsmOk = true, SpanshRows = 200, SpanshTotal = 200 };
        k.Add(b, "Dryeia Prao DB-U d4-18", null, true);
        k.Add(b, "Dryeia Prao DB-U d4-3", [1, 2, 3], true);
        k.Add(b, "Dryeia Prao DB-U d44-900", null, true);
        k.Add(b, "Dryeia Prao DB-U d4-19", null, false);
        Assert.Equal(20, k.SizeGuess); // EDSM's 19 counts too
        Assert.Equal(18, k.SpanshHighest);
        Assert.Contains(19, k.Systems.Keys); // still marked as logged
        // Hit counts never set the size.
        Assert.Equal(0, new BoxelKnown { SpanshOk = true, SpanshRows = 500, SpanshTotal = 800 }.SizeGuess);
        // A later answer with a position fills a gap but never loses one.
        k.Add(b, "Dryeia Prao DB-U d4-3", null, true);
        Assert.Equal([1, 2, 3], k.Systems[3]!);
    }

    [Fact]
    public async Task Asks_spansh_and_edsm_and_one_failing_is_fine()
    {
        var (lookup, http, _, edsm) = Fake((r, body) => r.RequestUri!.Host.Contains("edsm")
            ? Json("""[{"name":"Dryeia Prao DB-U d4-25","coords":{"x":1,"y":2,"z":3}},{"name":"Dryeia Prao DB-U d4-2"}]""")
            : Json(Systems(2, "Dryeia Prao DB-U d4-18", "Dryeia Prao DB-U d4-0")));
        var b = B("Dryeia Prao DB-U d4");
        var k = await lookup.FetchAsync(b, true, true);
        Assert.True(k.SpanshOk && k.EdsmOk);
        Assert.Equal(26, k.SizeGuess); // EDSM's 25 is higher than Spansh's 18
        Assert.Equal([0, 2, 18, 25], k.Systems.Keys.Order());
        // The Spansh search asks for every name with the boxel's prefix.
        var sent = JsonNode.Parse(http.Requests.First(r => r.Request.RequestUri!.Host.Contains("spansh")).Body)!;
        Assert.Equal("Dryeia Prao DB-U d4-*", (string)sent["filters"]!["name"]!["value"]!);
        Assert.Equal(500, (int)sent["size"]!);
        var edsmUrl = http.Requests.First(r => r.Request.RequestUri!.Host.Contains("edsm")).Request.RequestUri!.Query;
        Assert.Contains("systemName=Dryeia%20Prao%20DB-U%20d4-", edsmUrl);
        Assert.Equal(1, edsm.Sent);

        var (down, _, _, _) = Fake((r, _) => r.RequestUri!.Host.Contains("edsm") ? Json("", HttpStatusCode.ServiceUnavailable) : Json(Systems(1, "Dryeia Prao DB-U d4-5")));
        var half = await down.FetchAsync(b, true, true);
        Assert.True(half.SpanshOk);
        Assert.False(half.EdsmOk);
        Assert.Equal(6, half.SizeGuess);
        var (edsmOnly, _, _, _) = Fake((r, _) => r.RequestUri!.Host.Contains("edsm") ? Json("""[{"name":"Dryeia Prao DB-U d4-25"}]""") : Json("", HttpStatusCode.BadGateway));
        var e = await edsmOnly.FetchAsync(b, true, true);
        Assert.Equal(26, e.SizeGuess);

        var (dead, _, _, _) = Fake((_, _) => Json("oops", HttpStatusCode.BadGateway));
        await Assert.ThrowsAsync<PlotException>(() => dead.FetchAsync(b, true, true));
        await Assert.ThrowsAsync<PlotException>(() => lookup.FetchAsync(b, false, false));
    }

    [Fact]
    public async Task Loading_more_pages_of_spansh_adds_systems_and_an_empty_page_stops_the_offer()
    {
        var page = 0;
        var (lookup, _, _, _) = Fake((_, _) => page++ == 0 ? Json(Systems(700, "Dryeia Prao DB-U d4-650")) : Json(Systems(700)));
        var b = B("Dryeia Prao DB-U d4");
        var k = new BoxelKnown { SpanshOk = true, SpanshRows = 500, SpanshTotal = 700 };
        Assert.True(k.MoreToLoad);
        await lookup.LoadMoreAsync(b, k);
        Assert.Equal(501, k.SpanshRows);
        Assert.Contains(650, k.Systems.Keys);
        Assert.True(k.MoreToLoad);
        await lookup.LoadMoreAsync(b, k);
        Assert.False(k.MoreToLoad);
        Assert.True(k.Complete);
    }

    [Fact]
    public void Reads_edsm_prefix_answers()
    {
        var list = BoxelLookup.ParseEdsm("""[{"name":"A BC-D e1-0","coords":{"x":1,"y":2,"z":3}},{"name":"A BC-D e1-1"},{"id":5}]""");
        Assert.Equal(2, list.Count);
        Assert.Equal([1, 2, 3], list[0].Position!);
        Assert.Null(list[1].Position);
        Assert.Empty(BoxelLookup.ParseEdsm("[]"));
        Assert.Empty(BoxelLookup.ParseEdsm("{}"));
        Assert.Throws<PlotException>(() => BoxelLookup.ParseEdsm("<html>"));
        Assert.Throws<PlotException>(() => BoxelLookup.ParseEdsm("42"));
    }

    // ---- Flying through it ----

    [Fact]
    public void A_new_boxel_takes_its_batch_from_the_first_lookup_and_keeps_its_place_after()
    {
        var b = B("Hypio Prao OY-G d11");
        var known = new BoxelKnown { SpanshOk = true, SpanshRows = 483, SpanshTotal = 483 };
        known.Add(b, b.SystemName(482), null, true);
        var w = BoxelWork.New(b);
        w.LookupDone(known);
        Assert.Equal((0, 483, 483, false), (w.Start, w.Batch, w.Size, w.Fresh));
        (w.Start, w.Batch) = (100, 50);
        w.Grow(569); // the game showed 569
        w.LookupDone(known);
        Assert.Equal((100, 50, 570), (w.Start, w.Batch, w.Size));
        // Worked out again (after a restart): Spansh's 482 and the game's 569.
        w.Recompute(569);
        Assert.Equal(570, w.Size);
        w.Recompute(null);
        Assert.Equal(483, w.Size);
        // Not all of Spansh's list read: the usual batch.
        var partial = new BoxelKnown { SpanshOk = true, SpanshRows = 500, SpanshTotal = 9000 };
        partial.Add(b, b.SystemName(7000), null, true);
        Assert.Equal(BoxelWork.DefaultBatch, BoxelWork.DefaultBatchFor(partial));
    }

    [Fact]
    public void A_boxel_nobody_has_logged_is_one_system_to_probe()
    {
        var w = BoxelWork.New(B("Hypio Prao OY-G d12"));
        w.LookupDone(new BoxelKnown { SpanshOk = true, EdsmOk = true });
        Assert.Equal((0, 1, 0), (w.Start, w.Batch, w.Size));
        Assert.Equal(1, w.End);
        w.Grow(40);
        w.LookupDone(new BoxelKnown { SpanshOk = true, EdsmOk = true });
        Assert.Equal(41, w.Size);
    }

    [Fact]
    public void The_game_grows_the_boxel_and_never_shrinks_it()
    {
        var w = BoxelWork.New(B("Dryeia Prao DB-U d4"));
        w.Size = 19;
        Assert.False(w.Grow(12));
        Assert.False(w.Grow(null));
        Assert.True(w.Grow(40));
        Assert.Equal((41, 40), (w.Size, w.LastFound));
    }

    [Fact]
    public void Batches_stop_at_the_size_and_progress_finds_the_first_gap()
    {
        var w = BoxelWork.New(B("Dryeia Prao DB-U d4"));
        (w.Size, w.Batch) = (19, 10);
        Assert.Equal(10, w.End);
        w.Next();
        Assert.Equal((10, 19, true), (w.Start, w.End, w.AtEnd));
        w.Next();
        Assert.Equal(10, w.Start);
        w.Previous();
        Assert.Equal(0, w.Start);
        Assert.Equal((3, 2), w.Progress(new HashSet<int> { 0, 1, 3, 40 }));
        Assert.Equal((19, null), w.Progress(Enumerable.Range(0, 19).ToHashSet()));
        w.Size = 0;
        Assert.Equal((4, null), w.Progress(new HashSet<int> { 0, 1, 3, 40 }));
    }

    [Fact]
    public void Find_end_halves_its_way_to_the_end()
    {
        var w = BoxelWork.New(B("Dryeia Prao DB-U d4"));
        w.Size = 19; // d4-18 is the highest logged
        Assert.Equal(29, w.NextProbe);
        w.ProbeMissing(29);
        Assert.Equal(24, w.Probe);
        w.ProbeFound(24);
        Assert.Equal(19, w.Size); // found in the map only: the size waits for the journal
        Assert.Equal(27, w.Probe);
        w.ProbeMissing(27);
        Assert.Equal(26, w.Probe);
        w.ProbeMissing(26);
        Assert.Equal(25, w.Probe);
        w.ProbeMissing(25);
        Assert.True(w.EndFound);
        Assert.True(w.EndNeedsTarget);
        Assert.Equal(24, w.EndSystem);
        // Set as target: the journal proves it.
        w.Grow(24);
        Assert.Equal(25, w.Size);
        Assert.True(w.EndFound);
        Assert.False(w.EndNeedsTarget);
        // The journal shows a higher one later: the end moves on.
        w.Grow(40);
        Assert.False(w.EndFound);
        Assert.Null(w.Missing);
    }

    // ---- The finder ----

    private static readonly string[] Near =
    [
        "Dryeia Prao DB-U d4-18", "Sol", "Dryeia Prao DB-U d4-3", "Dryeia Prao AA-A h7-2", "Dryeia Prao XY-Z c3-120",
    ];

    private static (BoxelFinder Finder, FakeHttp Http) Finder(Func<HttpRequestMessage, string, HttpResponseMessage> answer, TestClock? clock = null)
    {
        var (lookup, http, _, _) = Fake(answer);
        return (new BoxelFinder(lookup, clock) { Delay = (_, c) => { c.ThrowIfCancellationRequested(); return Task.CompletedTask; } }, http);
    }

    private static HttpResponseMessage FinderAnswer(string body)
    {
        var q = JsonNode.Parse(body)!;
        if (q["reference_coords"] is not null) return Json(Systems(5, Near));
        var prefix = ((string)q["filters"]!["name"]!["value"]!).TrimEnd('*');
        return prefix switch
        {
            "Dryeia Prao DB-U d4-" => Json(Systems(19, "Dryeia Prao DB-U d4-0", "Dryeia Prao DB-U d4-18")),
            "Dryeia Prao AA-A h7-" => Json(Systems(1, "Dryeia Prao AA-A h7-2")),
            _ => Json(Systems(400, "Dryeia Prao XY-Z c3-120")),
        };
    }

    [Fact]
    public async Task The_finder_reads_the_radius_then_checks_each_boxel_nearest_first()
    {
        var (finder, http) = Finder((_, body) => FinderAnswer(body));
        var search = BoxelFinder.NewSearch((1, 2, 3), "Here", 100, DateTimeOffset.UtcNow);
        var sizes = new Dictionary<string, FinderSize>();
        await finder.RunAsync(search, sizes, _ => true, 25);
        Assert.True(search.Finished);
        Assert.Equal(["Dryeia Prao DB-U d4", "Dryeia Prao AA-A h7", "Dryeia Prao XY-Z c3"], search.Boxels.Select(b => b.Name));
        Assert.Equal([19, 3, 121], search.Boxels.Select(b => b.Size));
        Assert.All(search.Boxels, b => Assert.True(b.Exact));
        Assert.Equal(10, search.Boxels[0].Distance); // its nearest system
        Assert.Equal(4, http.Requests.Count);
        var radius = JsonNode.Parse(http.Requests[0].Body)!;
        Assert.Equal("100", (string)radius["filters"]!["distance"]!["max"]!);
        Assert.Equal("asc", (string)radius["sort"]![0]!["distance"]!["direction"]!);
        Assert.Equal(3, sizes.Count);

        // Again within a day: the sizes are kept, only the radius is asked.
        var again = BoxelFinder.NewSearch((1, 2, 3), "Here", 100, DateTimeOffset.UtcNow);
        await finder.RunAsync(again, sizes, _ => true, 25);
        Assert.Equal(5, http.Requests.Count);
        Assert.Equal([19, 3, 121], again.Boxels.Select(b => b.Size));
    }

    [Fact]
    public async Task The_finder_stops_when_enough_boxels_fit()
    {
        var (finder, http) = Finder((_, body) => FinderAnswer(body));
        var search = BoxelFinder.NewSearch((1, 2, 3), "Here", 100, DateTimeOffset.UtcNow);
        await finder.RunAsync(search, new Dictionary<string, FinderSize>(), b => b.Size >= 10, 1);
        Assert.True(search.Finished);
        Assert.Equal(2, http.Requests.Count); // the radius and the first boxel
        Assert.False(search.Boxels[2].Exact);
    }

    [Fact]
    public async Task A_stopped_search_keeps_what_it_found_and_goes_on_where_it_stopped()
    {
        using var stop = new CancellationTokenSource();
        var (finder, http) = Finder((_, body) =>
        {
            if (JsonNode.Parse(body)!["reference_coords"] is null) stop.Cancel(); // stop during the first size check
            return FinderAnswer(body);
        });
        var search = BoxelFinder.NewSearch((1, 2, 3), "Here", 100, DateTimeOffset.UtcNow);
        var sizes = new Dictionary<string, FinderSize>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => finder.RunAsync(search, sizes, _ => true, 25, cancel: stop.Token));
        Assert.False(finder.IsRunning);
        Assert.False(search.Finished);
        Assert.Null(search.NextPage);
        Assert.Equal(3, search.Boxels.Count);
        var before = http.Requests.Count;

        await finder.RunAsync(search, sizes, _ => true, 25);
        Assert.True(search.Finished);
        Assert.All(search.Boxels, b => Assert.True(b.Exact));
        Assert.DoesNotContain(http.Requests.Skip(before), r => JsonNode.Parse(r.Body)!["reference_coords"] is not null);
    }

    [Fact]
    public async Task Spansh_down_is_asked_again_a_few_times_then_the_search_pauses()
    {
        var fail = true;
        var (finder, http) = Finder((_, body) => fail ? Json("", HttpStatusCode.ServiceUnavailable) : FinderAnswer(body));
        var search = BoxelFinder.NewSearch((1, 2, 3), "Here", 100, DateTimeOffset.UtcNow);
        var ex = await Assert.ThrowsAsync<PlotException>(() => finder.RunAsync(search, new Dictionary<string, FinderSize>(), _ => true, 25));
        Assert.Contains("paused", ex.Message);
        Assert.Equal(1 + BoxelFinder.RetryWaits.Length, http.Requests.Count);
        Assert.Equal(0, search.NextPage);
        fail = false;
        await finder.RunAsync(search, new Dictionary<string, FinderSize>(), _ => true, 25);
        Assert.True(search.Finished);
    }

    [Fact]
    public async Task Only_one_search_runs_at_a_time()
    {
        var gate = new TaskCompletionSource();
        var (lookup, _, _, _) = Fake((_, body) => FinderAnswer(body));
        var finder = new BoxelFinder(lookup) { Delay = async (_, c) => await gate.Task.WaitAsync(c) };
        var search = BoxelFinder.NewSearch((1, 2, 3), "Here", 100, DateTimeOffset.UtcNow);
        var sizes = new Dictionary<string, FinderSize>();
        var first = finder.RunAsync(search, sizes, _ => true, 25);
        // The first request goes out at once; the second waits for the pause, which the test holds.
        await Task.Delay(50);
        Assert.True(finder.IsRunning);
        await Assert.ThrowsAsync<InvalidOperationException>(() => finder.RunAsync(BoxelFinder.NewSearch((0, 0, 0), "", 10, DateTimeOffset.UtcNow), sizes, _ => true, 25));
        gate.SetResult();
        await first;
        Assert.False(finder.IsRunning);
    }

    [Fact]
    public void A_search_survives_being_saved()
    {
        var search = BoxelFinder.NewSearch((1, 2, 3), "Here", 250, DateTimeOffset.UnixEpoch);
        search.Boxels.Add(new FinderBoxel { Name = "Dryeia Prao DB-U d4", Distance = 3.5, Size = 19, Exact = true });
        search.NextPage = null;
        var back = JsonSerializer.Deserialize<FinderSearch>(JsonSerializer.Serialize(search))!;
        Assert.Equal((250, (int?)null, 19, true), (back.Radius, back.NextPage, back.Boxels[0].Size, back.Boxels[0].Exact));
        var work = BoxelWork.New(B("Dryeia Prao DB-U d4"));
        work.LookupDone(new BoxelKnown { SpanshOk = true, SpanshHighest = 18, Systems = { [18] = [1, 2, 3], [2] = null } });
        var w2 = JsonSerializer.Deserialize<BoxelWork>(JsonSerializer.Serialize(work))!;
        Assert.Equal((19, false, 2), (w2.Size, w2.Fresh, w2.Known!.Systems.Count));
        Assert.Equal([1, 2, 3], w2.Known.Systems[18]!);
    }
}
