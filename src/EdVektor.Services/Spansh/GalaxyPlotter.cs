using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EdVektor.Services.Spansh;

/// <summary>How Spansh's galaxy plotter looks for a route.</summary>
public enum GalaxyAlgorithm
{
    /// <summary>Favours neutron jumps; usually the fastest route (Spansh's default).</summary>
    Optimistic,
    /// <summary>Assumes stars are further apart: quicker to work out, maybe a little longer.</summary>
    Pessimistic,
    /// <summary>Follows a neutron plotter route as a guide.</summary>
    Guided,
    /// <summary>Least fuel: no scooping, no boosts.</summary>
    Fuel,
    /// <summary>Least fuel, then fewer jumps using the whole tank.</summary>
    FuelJumps,
}

/// <summary>When to use FSD injections (synthesis).</summary>
public enum InjectionUse { Never, WhenRequired, Always }

/// <summary>A galaxy plotter question.</summary>
public sealed record GalaxyRequest(
    string From,
    string To,
    ShipProfile Ship,
    int Cargo = 0,
    double ReserveFuel = 0,
    bool AlreadySupercharged = false,
    bool UseSupercharge = true,
    InjectionUse Injections = InjectionUse.Never,
    bool ExcludeSecondary = false,
    bool RefuelEveryScoopable = true,
    GalaxyAlgorithm Algorithm = GalaxyAlgorithm.Optimistic,
    int MaxTimeSeconds = 60);

/// <summary>One system of a plotted route; the first is where it starts.</summary>
/// <param name="Distance">Length of the jump into this system, ly.</param>
/// <param name="FuelInTank">Fuel on arrival, t.</param>
/// <param name="FuelUsed">Fuel the jump into it used, t.</param>
/// <param name="MustRefuel">Scoop here.</param>
/// <param name="HasNeutron">A neutron star to boost from.</param>
/// <param name="MustInject">Use an FSD injection for the next jump.</param>
public sealed record GalaxyJump(string Name, long? Id64, (double X, double Y, double Z)? Position, double Distance,
    double DistanceToDestination, double FuelInTank, double FuelUsed, bool MustRefuel, bool HasNeutron, bool IsScoopable, bool MustInject);

/// <summary>A route from the galaxy plotter.</summary>
/// <param name="Incomplete">Spansh ran out of time or options: the route stops early.</param>
public sealed record GalaxyRoute(string Job, IReadOnlyList<GalaxyJump> Jumps, bool Incomplete)
{
    public int JumpCount => Math.Max(0, Jumps.Count - 1);
    public double Distance => Jumps.Sum(j => j.Distance);
    public double FuelUsed => Jumps.Sum(j => j.FuelUsed);
    public int RefuelStops => Jumps.Count(j => j.MustRefuel);
    public int NeutronBoosts => Jumps.Count(j => j.HasNeutron);
    public int Injections => Jumps.Count(j => j.MustInject);
    public string WebUrl => $"{ServiceEndpoints.Spansh.Site}exact-plotter/results/{Job}";
}

/// <summary>Why a plot failed, in words for the user.</summary>
public sealed class PlotException(string message) : Exception(message);

/// <summary>
/// Spansh's galaxy plotter ("exact plotter"): a job is submitted with the ship's FSD and tank, then polled until
/// Spansh has the route. Spansh keeps improving the route for the whole time it is given, so a plot takes about that
/// long. Every request is reported on the Spansh channel (status bar counts).
/// </summary>
public sealed class GalaxyPlotter(HttpClient http, IServiceReporter reporter, TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>Shortest pause between two polls; tests set it to zero.</summary>
    internal TimeSpan FirstPoll { get; init; } = TimeSpan.FromSeconds(1);
    internal TimeSpan MaxPoll { get; init; } = TimeSpan.FromSeconds(8);

    /// <summary>The form Spansh's website sends.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Form(GalaxyRequest r)
    {
        static string Num(double d) => d.ToString("R", CultureInfo.InvariantCulture);
        static string Flag(bool b) => b ? "1" : "0";
        var s = r.Ship;
        var form = new List<KeyValuePair<string, string>>
        {
            new("source", r.From.Trim()),
            new("destination", r.To.Trim()),
            new("is_supercharged", Flag(r.AlreadySupercharged)),
            new("use_supercharge", Flag(r.UseSupercharge)),
            new("use_injections", Flag(r.Injections == InjectionUse.Always)),
            new("use_injections_when_required", Flag(r.Injections == InjectionUse.WhenRequired)),
            new("exclude_secondary", Flag(r.ExcludeSecondary)),
            new("refuel_every_scoopable", Flag(r.RefuelEveryScoopable)),
            new("fuel_power", Num(s.Fsd.FuelPower)),
            new("fuel_multiplier", Num(s.Fsd.FuelMultiplier)),
            new("optimal_mass", Num(s.Fsd.OptimalMass)),
            new("base_mass", Num(s.BaseMass)),
            new("tank_size", Num(s.TankSize)),
            new("internal_tank_size", Num(s.ReservoirSize)),
            new("max_fuel_per_jump", Num(s.Fsd.MaxFuelPerJump)),
            new("reserve_size", Num(r.ReserveFuel)),
            new("cargo", r.Cargo.ToString(CultureInfo.InvariantCulture)),
            new("max_time", r.MaxTimeSeconds.ToString(CultureInfo.InvariantCulture)),
            new("algorithm", Algorithm(r.Algorithm)),
            new("supercharge_multiplier", s.Fsd.SuperchargeMultiplier.ToString(CultureInfo.InvariantCulture)),
            new("injection_multiplier", "2"),
        };
        if (s.RangeBoost is > 0 and var boost) form.Add(new("range_boost", Num(boost)));
        form.Add(new("ship_build", s.ShipBuild));
        return form;
    }

    public static string Algorithm(GalaxyAlgorithm a) => a switch
    {
        GalaxyAlgorithm.Pessimistic => "pessimistic",
        GalaxyAlgorithm.Guided => "guided",
        GalaxyAlgorithm.Fuel => "fuel",
        GalaxyAlgorithm.FuelJumps => "fuel_jumps",
        _ => "optimistic",
    };

    /// <summary>Plots a route. <paramref name="progress"/> gets the time waited so far.</summary>
    /// <exception cref="PlotException">Spansh said no, or could not be reached.</exception>
    public async Task<GalaxyRoute> PlotAsync(GalaxyRequest request, IProgress<TimeSpan>? progress = null, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(request.From) || string.IsNullOrWhiteSpace(request.To))
            throw new PlotException("Choose where the route starts and where it goes.");
        var started = _time.GetUtcNow();
        var limit = TimeSpan.FromSeconds(request.MaxTimeSeconds + 90);

        var (status, body) = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, ServiceEndpoints.Spansh.GalaxyRoute)
        {
            Content = new FormUrlEncodedContent(Form(request)),
        }, cancel);
        var envelope = Parse(body);
        if (status is < 200 or >= 300)
            throw new PlotException(Failure(envelope) ?? $"Spansh did not take the request (HTTP {status}).");
        if (envelope is null) throw new PlotException("Spansh's answer could not be read.");

        var job = Str(envelope["job"]) ?? "";
        var delay = FirstPoll;
        while (envelope["result"] is not JsonObject)
        {
            if (Failure(envelope) is { } failed) throw new PlotException(failed);
            if (job.Length == 0 || !job.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
                throw new PlotException("Spansh did not give the job a usable id.");
            var waited = _time.GetUtcNow() - started;
            if (waited > limit) throw new PlotException("Spansh took too long. Try again, or give it less time.");
            progress?.Report(waited);
            if (delay > TimeSpan.Zero) await Task.Delay(delay, _time, cancel);
            delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaxPoll.Ticks));

            (status, body) = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, $"{ServiceEndpoints.Spansh.Results}/{job}"), cancel);
            if (status == 404) throw new PlotException("Spansh forgot the job (it expired). Plot again.");
            if (status == 202) continue; // still working
            if (status is < 200 or >= 300)
            {
                // A busy server now and then: keep polling a little longer.
                if (status >= 500) continue;
                throw new PlotException(Failure(Parse(body)) ?? $"Spansh answered HTTP {status}.");
            }
            envelope = Parse(body) ?? throw new PlotException("Spansh's answer could not be read.");
        }
        progress?.Report(_time.GetUtcNow() - started);
        return ParseRoute(job, (JsonObject)envelope["result"]!);
    }

    internal static GalaxyRoute ParseRoute(string job, JsonObject result)
    {
        var jumps = new List<GalaxyJump>();
        foreach (var j in (result["jumps"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (Str(j["name"]) is not { Length: > 0 } name) continue;
            (double, double, double)? pos = Num(j["x"]) is { } x && Num(j["y"]) is { } y && Num(j["z"]) is { } z ? (x, y, z) : null;
            jumps.Add(new GalaxyJump(name, Long(j["id64"]), pos, Num(j["distance"]) ?? 0, Num(j["distance_to_destination"]) ?? 0,
                Num(j["fuel_in_tank"]) ?? 0, Num(j["fuel_used"]) ?? 0, Bool(j["must_refuel"]), Bool(j["has_neutron"]),
                Bool(j["is_scoopable"]), Bool(j["must_inject"])));
        }
        if (jumps.Count == 0) throw new PlotException("Spansh found no route.");
        return new GalaxyRoute(job, jumps, Bool(result["incomplete"]));
    }

    private async Task<(int Status, string Body)> SendAsync(Func<HttpRequestMessage> make, CancellationToken cancel)
    {
        reporter.RequestSent();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            using var request = make();
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await http.SendAsync(request, timeout.Token);
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            reporter.DataReceived(body.Length);
            return ((int)response.StatusCode, body);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested)
        {
            reporter.Failed("Spansh could not be reached: " + ex.Message);
            throw new PlotException("Spansh could not be reached: " + ex.Message);
        }
    }

    private static JsonObject? Parse(string body)
    {
        try { return JsonNode.Parse(body) as JsonObject; }
        catch (JsonException) { return null; }
    }

    private static string? Failure(JsonObject? o)
    {
        if (o is null) return null;
        if (Str(o["error"]) is { Length: > 0 } e) return e;
        return Str(o["status"]) == "error" || Str(o["state"]) == "failed" ? "Spansh could not plot this route." : null;
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static double? Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;
    private static long? Long(JsonNode? n) => n is JsonValue v && v.TryGetValue<long>(out var l) ? l
        : n is JsonValue s && s.TryGetValue<string>(out var t) && long.TryParse(t, out var p) ? p : null;
    private static bool Bool(JsonNode? n) => n is JsonValue v && (v.TryGetValue<bool>(out var b) ? b : v.TryGetValue<long>(out var l) && l != 0);
}
