using System.Globalization;
using System.Text.Json.Nodes;

namespace EdVektor.Services.Spansh;

/// <summary>The system Spansh knows that is nearest to a point in the galaxy.</summary>
/// <param name="Distance">From the point asked about, ly.</param>
public sealed record NearestSystem(string Name, long? Id64, (double X, double Y, double Z)? Position, double Distance);

public sealed partial class SpanshPlotter
{
    /// <summary>How many times the nearest-system search is tried before giving up.</summary>
    public const int NearestTries = 3;

    /// <summary>First pause before trying again (doubles each time); tests set it to zero.</summary>
    internal TimeSpan NearestRetry { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The nearest system Spansh knows to <paramref name="position"/>: where to plot from when Spansh does not know
    /// the system you are in (deep space). Tried <see cref="NearestTries"/> times while Spansh is unreachable or busy.
    /// </summary>
    public async Task<NearestSystem> NearestAsync((double X, double Y, double Z) position, CancellationToken cancel = default)
    {
        var url = string.Create(CultureInfo.InvariantCulture,
            $"{ServiceEndpoints.Spansh.Nearest}?x={position.X:0.###}&y={position.Y:0.###}&z={position.Z:0.###}");
        var delay = NearestRetry;
        for (var attempt = 1; ; attempt++)
        {
            int status;
            string body;
            try
            {
                (status, body) = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url), cancel);
            }
            catch (PlotException) when (attempt < NearestTries)
            {
                await Wait();
                continue;
            }
            if (status is >= 500 or 429 && attempt < NearestTries)
            {
                await Wait();
                continue;
            }
            if (status is < 200 or >= 300)
                throw new PlotException(Failure(Parse(body)) ?? $"Spansh could not find a system near you (HTTP {status}).");
            return ParseNearest(body) ?? throw new PlotException("Spansh knows no system near you.");
        }

        async Task Wait()
        {
            if (delay > TimeSpan.Zero) await Task.Delay(delay, _time, cancel);
            delay *= 2;
        }
    }

    internal static NearestSystem? ParseNearest(string body)
    {
        if (Parse(body)?["system"] is not JsonObject s || Str(s["name"]) is not { Length: > 0 } name) return null;
        (double, double, double)? pos = Num(s["x"]) is { } x && Num(s["y"]) is { } y && Num(s["z"]) is { } z ? (x, y, z) : null;
        return new NearestSystem(name, Long(s["id64"]), pos, Num(s["distance"]) ?? 0);
    }
}
