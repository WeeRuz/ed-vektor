using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace EdVektor.Services.Spansh;

/// <summary>A question for Spansh's exobiology planner: bodies near you with species already on record.</summary>
/// <param name="Range">Jump range, ly.</param>
/// <param name="Radius">How far around the start to look, ly (Spansh allows up to 1,000).</param>
/// <param name="MaxSystems">Systems on the route (Spansh allows up to 2,000).</param>
/// <param name="MinValue">Least value of the species on a body, cr.</param>
public sealed record ExobiologyRequest(string From, double Range, int Radius = 50, int MaxSystems = 25, long MinValue = 5_000_000,
    int MaxDistance = 50_000, bool AvoidThargoids = true);

/// <summary>A species on record on a body (Spansh's landmarks, repeats summed).</summary>
public sealed record ExobiologySpecies(string Genus, string Species, int Count, long Value);

/// <summary>A body with species on record.</summary>
public sealed record ExobiologyBody(string Name, long? Id64, string? Type, double Distance, long Value, IReadOnlyList<ExobiologySpecies> Species);

/// <summary>A system of an exobiology route.</summary>
public sealed record ExobiologySystem(string Name, long? Id64, (double X, double Y, double Z)? Position, int Jumps, IReadOnlyList<ExobiologyBody> Bodies)
{
    public long Value => Bodies.Sum(b => b.Value);
}

/// <summary>A route from Spansh's exobiology planner.</summary>
public sealed record ExobiologyRoute(string Job, IReadOnlyList<ExobiologySystem> Systems)
{
    public int Jumps => Systems.Sum(s => s.Jumps);
    public int Bodies => Systems.Sum(s => s.Bodies.Count);
    public long Value => Systems.Sum(s => s.Value);
    public string WebUrl => $"{ServiceEndpoints.Spansh.Site}exobiology/results/{Job}";
}

/// <summary>A page of a Spansh search: the results and how many match in all.</summary>
public sealed record SearchPage(long Count, IReadOnlyList<JsonObject> Results);

public sealed partial class SpanshPlotter
{
    /// <summary>Plots an exobiology route. <paramref name="progress"/> gets the time waited so far.</summary>
    /// <exception cref="PlotException">Spansh said no, or could not be reached.</exception>
    public async Task<ExobiologyRoute> PlotAsync(ExobiologyRequest request, IProgress<TimeSpan>? progress = null, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(request.From)) throw new PlotException("Spansh needs to know where you are.");
        if (request.Range <= 0) throw new PlotException("The jump range must be more than 0 ly.");
        var (job, result) = await RunJobAsync(ServiceEndpoints.Spansh.ExobiologyRoute, ExobiologyForm(request), TimeSpan.FromSeconds(180), progress, cancel);
        return ParseExobiology(job, result);
    }

    /// <summary>The form Spansh's exobiology planner sends (a loop from where you are).</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> ExobiologyForm(ExobiologyRequest r)
    {
        static string Int(long i) => i.ToString(CultureInfo.InvariantCulture);
        return
        [
            new("from", r.From.Trim()),
            new("range", Math.Round(r.Range, 2).ToString("R", CultureInfo.InvariantCulture)),
            new("radius", Int(Math.Clamp(r.Radius, 1, 1000))),
            new("max_results", Int(Math.Clamp(r.MaxSystems, 1, 2000))),
            new("max_distance", Int(Math.Max(1, r.MaxDistance))),
            new("min_value", Int(Math.Max(1, r.MinValue))),
            new("avoid_thargoids", r.AvoidThargoids ? "1" : "0"),
            new("loop", "1"),
        ];
    }

    internal static ExobiologyRoute ParseExobiology(string job, JsonNode result)
    {
        var list = result as JsonArray ?? result["systems"] as JsonArray ?? [];
        var systems = new List<ExobiologySystem>();
        foreach (var s in list.OfType<JsonObject>())
        {
            if (Str(s["name"]) is not { Length: > 0 } name) continue;
            (double, double, double)? pos = Num(s["x"]) is { } x && Num(s["y"]) is { } y && Num(s["z"]) is { } z ? (x, y, z) : null;
            var bodies = new List<ExobiologyBody>();
            foreach (var b in (s["bodies"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (Str(b["name"]) is not { Length: > 0 } bodyName) continue;
                var species = (b["landmarks"] as JsonArray ?? []).OfType<JsonObject>()
                    .Where(l => Str(l["subtype"]) is { Length: > 0 })
                    .GroupBy(l => Str(l["subtype"])!, StringComparer.OrdinalIgnoreCase)
                    .Select(g => new ExobiologySpecies(Str(g.First()["type"]) ?? "", g.Key,
                        g.Sum(l => (int)(Num(l["count"]) ?? 1)), g.Max(l => (long)(Num(l["value"]) ?? 0))))
                    .OrderByDescending(x => x.Value)
                    .ToList();
                var value = (long)(Num(b["landmark_value"]) ?? 0);
                if (value == 0) value = species.Sum(x => x.Value);
                bodies.Add(new ExobiologyBody(bodyName, Long(b["id64"]), Str(b["subtype"]) ?? Str(b["type"]), Num(b["distance_to_arrival"]) ?? 0, value, species));
            }
            systems.Add(new ExobiologySystem(name, Long(s["id64"]), pos, (int)(Num(s["jumps"]) ?? 0), bodies));
        }
        if (systems.Count == 0) throw new PlotException("Spansh found no bodies with species on record worth that much. Try a bigger radius or a lower value.");
        return new ExobiologyRoute(job, systems);
    }

    /// <summary>Runs one page of a Spansh search (<see cref="ServiceEndpoints.Spansh.BodySearch"/> or the systems search).</summary>
    /// <exception cref="PlotException">Spansh said no, or could not be reached.</exception>
    public async Task<SearchPage> SearchAsync(string endpoint, JsonObject query, CancellationToken cancel = default)
    {
        var json = query.ToJsonString();
        var (status, body) = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        }, cancel);
        var answer = Parse(body);
        if (status is < 200 or >= 300)
            throw new PlotException(Failure(answer) ?? $"Spansh's search answered HTTP {status}.");
        if (answer is null) throw new PlotException("Spansh's answer could not be read.");
        var results = (answer["results"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        return new SearchPage((long)(Num(answer["count"]) ?? results.Count), results);
    }
}
