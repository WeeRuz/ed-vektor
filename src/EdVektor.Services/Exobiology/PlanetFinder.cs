using System.Globalization;
using System.Text.Json.Nodes;
using EdVektor.Journal.Exo;
using EdVektor.Services.Spansh;

namespace EdVektor.Services.Exobiology;

/// <summary>What the record says about a planet found.</summary>
public enum FinderEvidence
{
    /// <summary>No commander who shares data has mapped or sampled it: the species is predicted from its conditions.</summary>
    NoRecord,
    /// <summary>Mapped with the DSS (the genus is confirmed) but no samples on record: the bonus may be gone.</summary>
    Mapped,
}

/// <summary>A species worth hunting for the first footfall bonus.</summary>
public sealed record FinderTarget(string Id, string Name, string Genus, long Value)
{
    public long FirstLoggedValue => Value * 5;
}

/// <summary>A planet where the target species probably grows and nobody seems to have claimed the bonus.</summary>
/// <param name="Chance">Chance the species is there, 0–1 (the prediction).</param>
/// <param name="FirstLoggedValue">The species' value with the first footfall bonus (×5).</param>
public sealed record FinderCandidate(
    string System, long? SystemId64, (double X, double Y, double Z)? Position, string Body, double DistanceLy, double? DistanceLs,
    string Atmosphere, double? TemperatureK, double? GravityG, int BioSignals, FinderEvidence Evidence, double Chance,
    long FirstLoggedValue, DateTimeOffset? LastData)
{
    /// <summary>Best first: expected bonus value, a little less where someone has mapped, and a gentle distance penalty.</summary>
    public double Score => Chance * FirstLoggedValue * (Evidence == FinderEvidence.NoRecord ? 1.0 : 0.85) / (1.0 + DistanceLy / 250.0);
}

/// <summary>How a search went: what was looked at and why planets were left out.</summary>
public sealed record FinderStats
{
    /// <summary>Planets in range with the right conditions and biological signals (Spansh's count).</summary>
    public long Matched { get; set; }
    public int Examined { get; set; }
    /// <summary>Someone logged samples there.</summary>
    public int Sampled { get; set; }
    /// <summary>Mapped, and the target genus is not there.</summary>
    public int MappedWithout { get; set; }
    public int Populated { get; set; }
    /// <summary>Your own journal says someone has landed there.</summary>
    public int Footfalled { get; set; }
    /// <summary>The prediction rules the species out.</summary>
    public int RuledOut { get; set; }
    /// <summary>Distance of the farthest planet examined (Spansh answers nearest first).</summary>
    public double ReachLy { get; set; }
}

/// <summary>A bonus hunt: one species, from a point (or a system by name), within a radius.</summary>
/// <param name="Origin">Where to measure from; when null, <paramref name="ReferenceSystem"/> is looked up by Spansh.</param>
/// <param name="Limit">Candidates to collect before the search stops reading further out.</param>
public sealed record FinderQuery(string SpeciesId, (double X, double Y, double Z)? Origin, double RadiusLy, int Limit = 200,
    string? ReferenceSystem = null);

/// <summary>
/// Bonus hunt: planets where a valuable species should grow and that show no trace of a commander who shares data
/// having mapped or sampled them, so the first footfall bonus (×5) is likely still there. Spansh's bodies search finds
/// planets in the species' conditions with biological signals, nearest first; the record rules some out (samples on
/// record, mapped without the genus, populated systems) and EDEXO's prediction gives the chance for the rest.
/// </summary>
/// <remarks>
/// Only the opposite can be known for sure: someone without a data-sharing tool, or who already had the species in
/// their codex for the region, leaves no record. So a planet here is a strong lead, not a guarantee.
/// </remarks>
public sealed class PlanetFinder(SpanshPlotter spansh)
{
    public const int PageSize = 500;
    /// <summary>Pages of 500 planets read at most (nearest first).</summary>
    public const int MaxPages = 4;

    /// <summary>Species worth a trip, most valuable first (10 M cr or more).</summary>
    public static IReadOnlyList<FinderTarget> Targets(ExoDb? db = null)
    {
        db ??= ExoDb.Instance;
        return [.. db.Species.Where(s => s.Price >= 10_000_000)
            .OrderByDescending(s => s.Price).ThenBy(s => s.Name, StringComparer.Ordinal)
            .Select(s => new FinderTarget(s.Id, s.Name, s.Genus, s.Price ?? 0))];
    }

    /// <summary>Searches nearest first until enough candidates turn up; returns them best first, with what was left out.</summary>
    /// <param name="footfalled">Planets your own data says someone has landed on.</param>
    /// <exception cref="PlotException">Spansh said no, or could not be reached.</exception>
    public async Task<(List<FinderCandidate> Candidates, FinderStats Stats)> FindAsync(FinderQuery q, Func<string, bool>? footfalled = null,
        IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        var db = ExoDb.Instance;
        var species = db.ById.TryGetValue(q.SpeciesId, out var i) ? db.Species[i] : throw new PlotException("Unknown species.");
        var stats = new FinderStats();
        var found = new List<FinderCandidate>();
        for (var page = 0; page < MaxPages; page++)
        {
            progress?.Report(page == 0 ? "Asking Spansh for planets…" : $"Looking further out ({page * PageSize:#,0} planets read)…");
            var res = await spansh.SearchAsync(ServiceEndpoints.Spansh.BodySearch, Search(species, q, page), cancel);
            if (page == 0) stats.Matched = res.Count;
            var bodies = res.Results.Select(o => new SpanshBody(o)).ToList();
            stats.Examined += bodies.Count;
            if (bodies.LastOrDefault()?.Distance is { } reach) stats.ReachLy = reach;

            var open = new List<(SpanshBody Body, FinderEvidence Evidence)>();
            foreach (var b in bodies)
            {
                switch (Judge(b, species))
                {
                    case Verdict.Sampled: stats.Sampled++; break;
                    case Verdict.MappedWithout: stats.MappedWithout++; break;
                    case Verdict.Mapped: open.Add((b, FinderEvidence.Mapped)); break;
                    default: open.Add((b, FinderEvidence.NoRecord)); break;
                }
            }
            if (open.Count > 0)
            {
                progress?.Report("Reading the stars of the systems…");
                var stars = await StarsAsync(open.Select(o => o.Body.SystemId64).OfType<long>(), cancel);
                var populated = await PopulatedAsync(open.Select(o => o.Body.SystemId64).OfType<long>(), cancel);
                foreach (var (b, evidence) in open)
                {
                    if (b.SystemId64 is { } sid && populated.Contains(sid)) { stats.Populated++; continue; }
                    if (footfalled?.Invoke(b.Name) == true) { stats.Footfalled++; continue; }
                    var here = b.SystemId64 is { } id && stars.TryGetValue(id, out var s) ? s : [];
                    if (Chance(b, here, species) is not { } chance) { stats.RuledOut++; continue; }
                    found.Add(Candidate(b, evidence, chance, species));
                }
            }
            if (found.Count >= q.Limit || bodies.Count < PageSize) break;
        }
        return ([.. found.OrderByDescending(c => c.Score)], stats);
    }

    internal enum Verdict { Open, Mapped, MappedWithout, Sampled }

    /// <summary>What the record says without predicting: samples logged, or the DSS found other genera.</summary>
    internal static Verdict Judge(SpanshBody b, ExoSpecies species)
    {
        // A biology landmark means someone logged samples there, on foot (surface stations and the like are landmarks too).
        if (b.Landmarks.Any(l => l.Value > 0 || IsGenus(l.Type))) return Verdict.Sampled;
        var genera = b.Genuses;
        if (genera.Count == 0) return Verdict.Open;
        return ExoMatcher.GenusNamed(species, ExoMatcher.HintKeys(genera)) ? Verdict.Mapped : Verdict.MappedWithout;
    }

    private static bool IsGenus(string name)
    {
        if (name.Trim().Length == 0) return false;
        var keys = ExoMatcher.HintKeys([name]);
        return ExoDb.Instance.Species.Any(sp => ExoMatcher.GenusNamed(sp, keys));
    }

    /// <summary>The prediction's chance for the species on the body; null when it is not offered there.</summary>
    internal static double? Chance(SpanshBody b, IEnumerable<SpanshBody> stars, ExoSpecies species)
    {
        var db = ExoDb.Instance;
        var body = b.ToExoBody();
        var ctx = ExoContextBuilder.Build(db, b.ToSystem(stars), b.BodyId ?? int.MaxValue, b.SignalNames);
        var bio = b.Signal("Biological");
        var state = new ExoState { Signals = bio > 0 ? bio : null, Genera = [.. b.Genuses] };
        return Exo.Predict(body, ctx, state)
            .Where(c => !c.Unlikely && db.Species[c.Species].Id == species.Id)
            .Select(c => c.Chance)
            .FirstOrDefault() is > 0 and var chance ? chance : null;
    }

    private static FinderCandidate Candidate(SpanshBody b, FinderEvidence evidence, double chance, ExoSpecies species) =>
        new(b.SystemName, b.SystemId64, b.SystemPosition, b.Name, b.Distance ?? 0, b.DistanceToArrival, b.Atmosphere ?? "",
            b.SurfaceTemperature, b.Gravity, b.Signal("Biological"), evidence, chance, (species.Price ?? 0) * 5, b.LastData);

    // ---- The searches ----

    /// <summary>The bodies search: landable planets in the species' conditions with biological signals, nearest first.</summary>
    public static JsonObject Search(ExoSpecies species, FinderQuery q, int page)
    {
        var c = species.Criteria;
        var filters = new JsonObject
        {
            ["distance"] = new JsonObject { ["min"] = "0", ["max"] = q.RadiusLy.ToString("0.##", CultureInfo.InvariantCulture) },
            ["is_landable"] = new JsonObject { ["value"] = true },
            ["signals"] = new JsonArray(new JsonObject { ["comparison"] = "<=>", ["count"] = new JsonArray(1, 99), ["name"] = "Biological" }),
        };
        if (c.PlanetClassAnyOf.Count > 0)
            filters["subtype"] = new JsonObject { ["value"] = Array(c.PlanetClassAnyOf.Select(SpanshBody.SpanshSubtype)) };
        if (SpanshAtmospheres(c.AtmosphereTypeAnyOf) is { } atmospheres)
            filters["atmosphere"] = new JsonObject { ["value"] = Array(atmospheres) };
        // The codex limits, widened a little: the prediction has the last word.
        if (c.SurfaceGravity is { Max: { } gMax })
            filters["gravity"] = Between(0, gMax * 1.05);
        var tMin = Min(c.SurfaceTemperatureK?.Min, species.ObservedTemperatureK?.Min);
        var tMax = Max(c.SurfaceTemperatureK?.Max, species.ObservedTemperatureK?.Max);
        if (tMin is not null || tMax is not null)
            filters["surface_temperature"] = Between(Math.Max(0, (tMin ?? 0) - 5), (tMax ?? 10_000) + 5);
        var search = new JsonObject
        {
            ["filters"] = filters,
            ["sort"] = new JsonArray(new JsonObject { ["distance"] = new JsonObject { ["direction"] = "asc" } }),
            ["size"] = PageSize,
            ["page"] = page,
        };
        if (q.Origin is { } o) search["reference_coords"] = new JsonObject { ["x"] = o.X, ["y"] = o.Y, ["z"] = o.Z };
        else search["reference_system"] = q.ReferenceSystem?.Trim() ?? throw new PlotException("Say where to search from.");
        return search;
    }

    /// <summary>
    /// The codex's atmospheres in Spansh's spellings ("Thin Carbon dioxide", "Hot thin Argon-rich"), each with its
    /// -rich kind too; null when any atmosphere (or none) will do.
    /// </summary>
    public static List<string>? SpanshAtmospheres(IReadOnlyList<string> journal)
    {
        if (journal.Count == 0) return null;
        var names = new List<string>();
        foreach (var raw in journal)
        {
            var key = ExoText.Letters(raw);
            if (key.Length == 0 || key.StartsWith("any", StringComparison.Ordinal) || key == "none") return null;
            if (key.EndsWith("rich", StringComparison.Ordinal)) key = key[..^4];
            if (!AtmosphereNames.TryGetValue(key, out var name)) return null;
            names.Add(name);
            names.Add(name + "-rich");
        }
        return [.. names.Distinct().SelectMany(n => new[] { "", "Thin ", "Hot thin ", "Hot " }.Select(p => p + n))];
    }

    private static readonly Dictionary<string, string> AtmosphereNames = new(StringComparer.Ordinal)
    {
        ["ammonia"] = "Ammonia", ["argon"] = "Argon", ["carbondioxide"] = "Carbon dioxide", ["helium"] = "Helium",
        ["methane"] = "Methane", ["neon"] = "Neon", ["nitrogen"] = "Nitrogen", ["oxygen"] = "Oxygen",
        ["silicatevapour"] = "Silicate vapour", ["sulphurdioxide"] = "Sulphur dioxide", ["water"] = "Water",
    };

    /// <summary>The stars of the systems (the prediction needs them: which star colours the planet, the light on it).</summary>
    private async Task<Dictionary<long, List<SpanshBody>>> StarsAsync(IEnumerable<long> systems, CancellationToken cancel)
    {
        var ids = systems.Distinct().ToList();
        var stars = new Dictionary<long, List<SpanshBody>>();
        if (ids.Count == 0) return stars;
        for (var page = 0; page < 3; page++)
        {
            var query = new JsonObject
            {
                ["filters"] = new JsonObject
                {
                    ["system_id64"] = new JsonObject { ["value"] = Array(ids.Select(i => i.ToString(CultureInfo.InvariantCulture))) },
                    ["type"] = new JsonObject { ["value"] = new JsonArray("Star") },
                },
                ["sort"] = new JsonArray(),
                ["size"] = PageSize,
                ["page"] = page,
            };
            SearchPage res;
            try { res = await spansh.SearchAsync(ServiceEndpoints.Spansh.BodySearch, query, cancel); }
            catch (PlotException) { break; } // Without stars the prediction is less sure, not wrong.
            foreach (var s in res.Results.Select(o => new SpanshBody(o)))
                if (s.SystemId64 is { } id)
                {
                    if (!stars.TryGetValue(id, out var list)) stars[id] = list = [];
                    list.Add(s);
                }
            if (res.Results.Count < PageSize) break;
        }
        return stars;
    }

    /// <summary>The systems with people: no first footfall bonus there.</summary>
    private async Task<HashSet<long>> PopulatedAsync(IEnumerable<long> systems, CancellationToken cancel)
    {
        var ids = systems.Distinct().ToList();
        var populated = new HashSet<long>();
        if (ids.Count == 0) return populated;
        var query = new JsonObject
        {
            ["filters"] = new JsonObject { ["id64"] = new JsonObject { ["value"] = Array(ids.Select(i => i.ToString(CultureInfo.InvariantCulture))) } },
            ["sort"] = new JsonArray(),
            ["size"] = PageSize,
            ["page"] = 0,
        };
        try
        {
            var res = await spansh.SearchAsync(ServiceEndpoints.Spansh.SystemSearch, query, cancel);
            foreach (var s in res.Results)
                if (s["population"] is JsonValue p && p.TryGetValue<double>(out var n) && n > 0 && s["id64"] is JsonValue v && v.TryGetValue<long>(out var id))
                    populated.Add(id);
        }
        catch (PlotException)
        {
            // Unknown: keep them; a populated system is rare out where explorers hunt.
        }
        return populated;
    }

    private static JsonArray Array(IEnumerable<string> values) => new([.. values.Select(v => (JsonNode)JsonValue.Create(v)!)]);

    private static JsonObject Between(double min, double max) => new()
    {
        ["comparison"] = "<=>",
        ["value"] = new JsonArray(Math.Round(min, 3), Math.Round(max, 3)),
    };

    private static double? Min(double? a, double? b) => a is null ? b : b is null ? a : Math.Min(a.Value, b.Value);
    private static double? Max(double? a, double? b) => a is null ? b : b is null ? a : Math.Max(a.Value, b.Value);
}
