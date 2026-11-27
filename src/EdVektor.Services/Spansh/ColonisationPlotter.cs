using System.Text.Json.Nodes;

namespace EdVektor.Services.Spansh;

/// <summary>A colonisation plotter question.</summary>
/// <param name="From">A colonised system to start from; empty: Spansh picks the colonised system that gives the shortest chain.</param>
/// <param name="To">The system you want to reach.</param>
public sealed record ColonisationRequest(string? From, string To);

/// <summary>One system of a colonisation route; the first is where it starts.</summary>
/// <param name="Distance">From the system before, ly.</param>
/// <param name="DistanceToDestination">Left to the target, ly.</param>
/// <param name="Bodies">Bodies in the system, when Spansh knows.</param>
/// <param name="ScanValue">Spansh's estimate of what scanning the system is worth.</param>
public sealed record ColonisationHop(string Name, long? Id64, (double X, double Y, double Z)? Position, double Distance,
    double DistanceToDestination, int? Bodies, long? ScanValue);

/// <summary>A route from the colonisation plotter: each system after the first is one to claim and build in, to bring
/// the next one into colonisation range.</summary>
public sealed record ColonisationRoute(string Job, IReadOnlyList<ColonisationHop> Hops)
{
    /// <summary>Systems to claim on the way, the target included.</summary>
    public int Claims => Math.Max(0, Hops.Count - 1);
    public double Distance => Hops.Sum(h => h.Distance);
    public string WebUrl => $"{ServiceEndpoints.Spansh.Site}colonisation/results/{Job}";
}

public sealed partial class SpanshPlotter
{
    /// <summary>Plots a colonisation route. <paramref name="progress"/> gets the time waited so far.</summary>
    /// <exception cref="PlotException">Spansh said no, or could not be reached.</exception>
    public async Task<ColonisationRoute> PlotAsync(ColonisationRequest request, IProgress<TimeSpan>? progress = null, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(request.To)) throw new PlotException("Choose the system you want to reach.");
        var (job, result) = await RunJobAsync(ServiceEndpoints.Spansh.ColonisationRoute, ColonisationForm(request), TimeSpan.FromSeconds(180), progress, cancel);
        return ParseColonisation(job, result);
    }

    /// <summary>The form Spansh's colonisation plotter sends (an empty source: the shortest route from any colonised system).</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> ColonisationForm(ColonisationRequest r) =>
    [
        new("source_system", r.From?.Trim() ?? ""),
        new("destination_system", r.To.Trim()),
    ];

    /// <summary>The systems of a colonisation job. The answer's shape is read from Spansh's own site; both "jumps" and
    /// "system_jumps", "name" and "system" are taken, in case it differs.</summary>
    internal static ColonisationRoute ParseColonisation(string job, JsonNode result)
    {
        var list = result as JsonArray ?? result["jumps"] as JsonArray ?? result["system_jumps"] as JsonArray ?? [];
        var hops = new List<ColonisationHop>();
        foreach (var j in list.OfType<JsonObject>())
        {
            if ((Str(j["name"]) ?? Str(j["system"])) is not { Length: > 0 } name) continue;
            (double, double, double)? pos = Num(j["x"]) is { } x && Num(j["y"]) is { } y && Num(j["z"]) is { } z ? (x, y, z) : null;
            hops.Add(new ColonisationHop(name, Long(j["id64"]), pos, Num(j["distance"]) ?? Num(j["distance_jumped"]) ?? 0,
                Num(j["distance_to_destination"]) ?? Num(j["distance_left"]) ?? 0,
                Num(j["body_count"]) is { } b ? (int)b : null, Long(j["estimated_scan_value"])));
        }
        if (hops.Count == 0) throw new PlotException("Spansh found no route.");
        return new ColonisationRoute(job, hops);
    }
}
