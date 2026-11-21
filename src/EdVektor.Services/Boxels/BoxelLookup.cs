using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using EdVektor.Journal;
using EdVektor.Services.Spansh;

namespace EdVektor.Services.Boxels;

/// <summary>
/// What Spansh and EDSM have logged of a boxel: the system numbers they know, with positions where they have them.
/// They only know systems commanders have logged, so the boxel can hold more. Spansh lists 500 a page and counts to
/// about 10 000; a number missing from the pages read is "not known yet", not "not logged".
/// </summary>
public sealed class BoxelKnown
{
    /// <summary>System number → position (x, y, z) when a database has it.</summary>
    public Dictionary<int, double[]?> Systems { get; set; } = [];
    public bool SpanshOk { get; set; }
    public bool EdsmOk { get; set; }
    /// <summary>Rows of Spansh's list read so far, and how many hits Spansh says there are (its name search is loose, so
    /// the hits can be of other systems too: only the names say what is in the boxel).</summary>
    public long SpanshRows { get; set; }
    public long SpanshTotal { get; set; }
    /// <summary>The highest number Spansh knows in the boxel (null: none).</summary>
    public int? SpanshHighest { get; set; }
    /// <summary>When it was asked.</summary>
    public DateTimeOffset Asked { get; set; }

    /// <summary>Spansh lists more than has been read, and will page further.</summary>
    public bool MoreToLoad => SpanshOk && SpanshRows < SpanshTotal && SpanshRows < BoxelLookup.SpanshWindow;

    /// <summary>A database answered and knows not a single system of the boxel: it may not exist at all.</summary>
    public bool NothingLogged => Systems.Count == 0 && (SpanshOk || EdsmOk);

    /// <summary>Every system Spansh lists has been read, so a number not in the list is not logged.</summary>
    public bool Complete => SpanshOk && SpanshRows >= SpanshTotal;

    public int? HighestLogged => Systems.Count == 0 ? null : Systems.Keys.Max();

    /// <summary>
    /// How many systems the boxel holds by Spansh: its highest known number plus one (numbers start at 0). 0 when
    /// Spansh knows none. Spansh's hit count is never used: its name search also counts other systems.
    /// </summary>
    public int SizeGuess => SpanshHighest is { } h ? Math.Min(BoxelLookup.MaxIndex, h + 1) : 0;

    /// <summary>A system a database knows; <paramref name="spansh"/> when it came from Spansh (only those set the size).</summary>
    public void Add(BoxelName boxel, string? name, double[]? position, bool spansh)
    {
        if (boxel.IndexOf(name) is not { } i) return;
        if (!Systems.TryGetValue(i, out var had) || had is null) Systems[i] = position;
        if (spansh && (SpanshHighest is not { } h || i > h)) SpanshHighest = i;
    }

}

/// <summary>Asks Spansh (systems search) and EDSM (name prefix) which systems of a boxel they have logged.</summary>
public sealed class BoxelLookup(SpanshPlotter spansh, HttpClient http, IServiceReporter edsm)
{
    /// <summary>Rows a Spansh page holds (its most).</summary>
    public const int PageSize = 500;
    /// <summary>Spansh will not page past its first 10 000 hits.</summary>
    public const int SpanshWindow = 10_000;
    /// <summary>The most pages of Spansh's list one lookup reads by itself.</summary>
    public const int MaxPages = 20;

    /// <summary>The pause between two pages; tests skip it.</summary>
    public Func<CancellationToken, Task> PagePause { get; init; } = c => Task.Delay(TimeSpan.FromSeconds(1), c);

    /// <summary>The highest system number the app works with.</summary>
    public const int MaxIndex = 1_000_000;

    /// <summary>Spansh's systems search for the names that start with the boxel's prefix ("Dryeia Prao DB-U d4-*").</summary>
    public static JsonObject NameQuery(BoxelName boxel, int page) => new()
    {
        ["filters"] = new JsonObject { ["name"] = new JsonObject { ["value"] = boxel.Prefix + "*" } },
        ["sort"] = new JsonArray(),
        ["size"] = PageSize,
        ["page"] = page,
    };

    /// <summary>Spansh's systems search for every logged system within <paramref name="radius"/> ly, nearest first.</summary>
    public static JsonObject RadiusQuery((double X, double Y, double Z) centre, double radius, int page) => new()
    {
        ["filters"] = new JsonObject
        {
            ["distance"] = new JsonObject { ["min"] = "0", ["max"] = radius.ToString("0.##", CultureInfo.InvariantCulture) },
        },
        ["sort"] = new JsonArray(new JsonObject { ["distance"] = new JsonObject { ["direction"] = "asc" } }),
        ["size"] = PageSize,
        ["page"] = page,
        ["reference_coords"] = new JsonObject { ["x"] = centre.X, ["y"] = centre.Y, ["z"] = centre.Z },
    };

    /// <summary>One page of a Spansh systems search.</summary>
    /// <exception cref="PlotException">Spansh said no, or could not be reached.</exception>
    public Task<SearchPage> Search(JsonObject query, CancellationToken cancel = default) =>
        spansh.SearchAsync(ServiceEndpoints.Spansh.SystemSearch, query, cancel);

    /// <summary>One page of Spansh's list of the boxel's logged systems: (name, position) rows and the total hits.</summary>
    /// <exception cref="PlotException">Spansh said no, or could not be reached.</exception>
    public async Task<(List<(string Name, double[]? Position)> Rows, long Total)> SpanshPageAsync(BoxelName boxel, int page, CancellationToken cancel = default)
    {
        var res = await spansh.SearchAsync(ServiceEndpoints.Spansh.SystemSearch, NameQuery(boxel, page), cancel);
        return ([.. res.Results.Select(r => (Str(r["name"]) ?? "", Position(r)))], res.Count);
    }

    /// <summary>
    /// Spansh's list (every page, up to <see cref="MaxPages"/>) and EDSM's list. Only Spansh sets the size. One of them failing is fine; when both fail (or are off),
    /// <see cref="PlotException"/> says why.
    /// </summary>
    public async Task<BoxelKnown> FetchAsync(BoxelName boxel, bool useSpansh, bool useEdsm, CancellationToken cancel = default)
    {
        var known = new BoxelKnown { Asked = DateTimeOffset.UtcNow };
        var errors = new List<string>();
        if (useSpansh)
            try
            {
                var (rows, total) = await SpanshPageAsync(boxel, 0, cancel);
                known.SpanshOk = true;
                known.SpanshRows = rows.Count;
                known.SpanshTotal = total;
                foreach (var (name, pos) in rows) known.Add(boxel, name, pos, spansh: true);
                // Every page Spansh has (a few at most), a pause between: the highest number can be on any of them.
                for (var page = 1; page < MaxPages && rows.Count == PageSize && known.MoreToLoad; page++)
                {
                    await PagePause(cancel);
                    (rows, _) = await SpanshPageAsync(boxel, page, cancel);
                    known.SpanshRows += rows.Count;
                    foreach (var (name, pos) in rows) known.Add(boxel, name, pos, spansh: true);
                }
            }
            catch (PlotException ex) when (!known.SpanshOk) { errors.Add(ex.Message); }
            catch (PlotException) { /* the pages read so far stand; Load more goes on */ }
        if (useEdsm)
            try
            {
                foreach (var (name, pos) in await EdsmAsync(boxel, cancel)) known.Add(boxel, name, pos, spansh: false);
                known.EdsmOk = true;
            }
            catch (PlotException ex) { errors.Add(ex.Message); }
        if (!known.SpanshOk && !known.EdsmOk)
            throw new PlotException(errors.Count > 0 ? string.Join(" ", errors) : "Spansh and EDSM lookups are both switched off in Connections.");
        return known;
    }

    /// <summary>Reads the next page of Spansh's list into <paramref name="known"/>.</summary>
    /// <exception cref="PlotException">Spansh said no, or could not be reached.</exception>
    public async Task LoadMoreAsync(BoxelName boxel, BoxelKnown known, CancellationToken cancel = default)
    {
        var page = (int)(known.SpanshRows / PageSize);
        var (rows, _) = await SpanshPageAsync(boxel, page, cancel);
        if (rows.Count == 0) known.SpanshTotal = known.SpanshRows; // nothing more to give
        known.SpanshRows += rows.Count;
        foreach (var (name, pos) in rows) known.Add(boxel, name, pos, spansh: true);
    }

    /// <summary>EDSM's systems whose names start with the boxel's prefix.</summary>
    private async Task<List<(string Name, double[]? Position)>> EdsmAsync(BoxelName boxel, CancellationToken cancel)
    {
        var url = $"{ServiceEndpoints.Edsm.Systems}?systemName={Uri.EscapeDataString(boxel.Prefix)}&showCoordinates=1";
        edsm.RequestSent();
        string body;
        int status;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            using var response = await http.GetAsync(url, timeout.Token);
            body = await response.Content.ReadAsStringAsync(timeout.Token);
            status = (int)response.StatusCode;
            edsm.DataReceived(body.Length);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested)
        {
            edsm.Failed("EDSM could not be reached: " + ex.Message);
            throw new PlotException("EDSM could not be reached.");
        }
        if (status is < 200 or >= 300) throw new PlotException($"EDSM answered HTTP {status}.");
        return ParseEdsm(body);
    }

    /// <summary>EDSM's answer to a name prefix query: an array of {name, coords?} (or {} / null for none).</summary>
    public static List<(string Name, double[]? Position)> ParseEdsm(string body)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(body); }
        catch (JsonException) { throw new PlotException("EDSM's answer could not be read."); }
        if (node is null or JsonObject { Count: 0 }) return [];
        if (node is not JsonArray list) throw new PlotException("EDSM's answer was not what was expected.");
        var rows = new List<(string, double[]?)>();
        foreach (var s in list.OfType<JsonObject>())
        {
            if (Str(s["name"]) is not { } name) continue;
            double[]? pos = s["coords"] is JsonObject c && Num(c["x"]) is { } x && Num(c["y"]) is { } y && Num(c["z"]) is { } z ? [x, y, z] : null;
            rows.Add((name, pos));
        }
        return rows;
    }

    private static double[]? Position(JsonObject r) =>
        Num(r["x"]) is { } x && Num(r["y"]) is { } y && Num(r["z"]) is { } z && (x != 0 || y != 0 || z != 0) ? [x, y, z] : null;

    internal static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    internal static double? Num(JsonNode? n) => n is JsonValue v && (v.TryGetValue<double>(out var d) || (v.TryGetValue<string>(out var s)
        && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d))) ? d : null;
}
