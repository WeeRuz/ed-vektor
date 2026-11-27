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

/// <summary>A neutron plotter question.</summary>
/// <param name="Range">Laden jump range, ly.</param>
/// <param name="Efficiency">1–100: how closely to keep to the straight line (100 never detours for a neutron star).</param>
/// <param name="SuperchargeMultiplier">4, or 6 for the SCO Mk II drive.</param>
/// <param name="Via">Systems to pass on the way, in order.</param>
public sealed record NeutronRequest(string From, string To, double Range, int Efficiency = 60, int SuperchargeMultiplier = 4,
    IReadOnlyList<string>? Via = null)
{
    public IReadOnlyList<string> Via { get; init; } = Via ?? [];
}

/// <summary>One waypoint of a neutron route: plot to it in the galaxy map, boost if it is a neutron star.</summary>
/// <param name="Distance">From the previous waypoint, ly.</param>
/// <param name="Jumps">Spansh's estimate of the jumps from the previous waypoint.</param>
public sealed record NeutronStop(string Name, long? Id64, (double X, double Y, double Z)? Position, double Distance,
    double DistanceToDestination, int Jumps, bool IsNeutron);

/// <summary>A route from the neutron plotter.</summary>
public sealed record NeutronRoute(string Job, IReadOnlyList<NeutronStop> Stops, double Range, int Efficiency)
{
    public int Waypoints => Math.Max(0, Stops.Count - 1);
    public int Jumps => Stops.Sum(s => s.Jumps);
    public double Distance => Stops.Sum(s => s.Distance);
    public int Neutrons => Stops.Count(s => s.IsNeutron);
    public string WebUrl => $"{ServiceEndpoints.Spansh.Site}plotter/results/{Job}";
}

/// <summary>A fleet carrier plotter question.</summary>
/// <param name="Destinations">Where to go, in order; the last is the final destination.</param>
/// <param name="Squadron">A squadron carrier (60 000 t capacity, 15 000 t mass) rather than your own.</param>
/// <param name="CapacityUsed">Market and services in use, t (the carrier management screen).</param>
/// <param name="FuelLoaded">Tritium in the tank, t; null lets Spansh work out what you need.</param>
/// <param name="TritiumStored">Tritium in the carrier market, t (only with <paramref name="FuelLoaded"/>).</param>
public sealed record CarrierRequest(string From, IReadOnlyList<string> Destinations, bool Squadron = false, int CapacityUsed = 0,
    int? FuelLoaded = null, int TritiumStored = 0)
{
    public int Capacity => Squadron ? 60_000 : 25_000;
    public int Mass => Squadron ? 15_000 : 25_000;
}

/// <summary>One system of a carrier route; the first is where it starts.</summary>
/// <param name="Distance">Length of the jump into this system, ly.</param>
/// <param name="DistanceToDestination">To the next of your destinations, ly.</param>
/// <param name="FuelInTank">Tritium in the tank on arrival, t.</param>
/// <param name="FuelUsed">Tritium the jump into it used, t.</param>
/// <param name="TritiumInMarket">Tritium left in the carrier market, t.</param>
/// <param name="RestockAmount">Move this much tritium from the market to the tank here (0: none).</param>
/// <param name="IsDestination">The start or one of your destinations, not a hop on the way.</param>
public sealed record CarrierJump(string Name, long? Id64, (double X, double Y, double Z)? Position, double Distance,
    double DistanceToDestination, int FuelInTank, int FuelUsed, int TritiumInMarket, bool HasIcyRing, bool IsPristine,
    int RestockAmount, bool IsDestination);

/// <summary>A route from the fleet carrier plotter.</summary>
public sealed record CarrierRoute(string Job, IReadOnlyList<CarrierJump> Jumps)
{
    public int JumpCount => Jumps.Count(j => j.Distance > 0);
    public double Distance => Jumps.Sum(j => j.Distance);
    public int TritiumUsed => Jumps.Sum(j => j.FuelUsed);
    public int Restocks => Jumps.Count(j => j.RestockAmount > 0);
    /// <summary>About 20 minutes a jump (countdown, jump and cooldown).</summary>
    public TimeSpan Duration => TimeSpan.FromMinutes(20 * JumpCount);
    public string WebUrl => $"{ServiceEndpoints.Spansh.Site}fleet-carrier/results/{Job}";
}

/// <summary>What a Road to Riches route looks for.</summary>
public enum RichesKind
{
    /// <summary>Any body worth the minimum value (the classic route).</summary>
    Valuable,
    EarthLike,
    Ammonia,
    /// <summary>Rocky bodies and high metal content worlds (terraformable ones pay well).</summary>
    RockyMetal,
}

/// <summary>A Road to Riches question: systems near a line (or around the start) with bodies worth scanning.</summary>
/// <param name="To">End here; null loops back to the start.</param>
/// <param name="Range">Jump range, ly.</param>
/// <param name="Radius">How far from the line to look, ly.</param>
/// <param name="MaxSystems">At most this many systems.</param>
/// <param name="MaxDistance">Leave out bodies further than this from the arrival star, ls.</param>
/// <param name="MinValue">Leave out bodies worth less than this, cr.</param>
/// <param name="UseMappingValue">Rank by the value with a surface scan (DSS) as well.</param>
public sealed record RichesRequest(string From, string? To, double Range, RichesKind Kind = RichesKind.Valuable, int Radius = 25,
    int MaxSystems = 100, int MaxDistance = 50_000, int MinValue = 100_000, bool UseMappingValue = false, bool AvoidThargoids = true)
{
    /// <summary>The body sub-types Spansh is asked for (none: any).</summary>
    public IReadOnlyList<string> BodyTypes => Kind switch
    {
        RichesKind.EarthLike => ["Earth-like world"],
        RichesKind.Ammonia => ["Ammonia world"],
        RichesKind.RockyMetal => ["Rocky body", "High metal content world"],
        _ => [],
    };
}

/// <summary>A body worth scanning.</summary>
/// <param name="Distance">From the arrival star, ls.</param>
/// <param name="ScanValue">Paid for the FSS scan, cr.</param>
/// <param name="MappingValue">Paid with a surface scan (DSS) as well, cr.</param>
public sealed record RichesBody(string Name, long? Id64, string? Type, bool IsTerraformable, double Distance, long ScanValue, long MappingValue)
{
    public long Value => Math.Max(ScanValue, MappingValue);
}

/// <summary>A system on a Road to Riches route, with the bodies to scan there.</summary>
/// <param name="Jumps">Spansh's estimate of the jumps from the previous system.</param>
public sealed record RichesSystem(string Name, long? Id64, (double X, double Y, double Z)? Position, int Jumps, IReadOnlyList<RichesBody> Bodies)
{
    public long Value => Bodies.Sum(b => b.Value);
}

/// <summary>A Road to Riches route.</summary>
public sealed record RichesRoute(string Job, IReadOnlyList<RichesSystem> Systems, RichesKind Kind)
{
    public int Jumps => Systems.Sum(s => s.Jumps);
    public int Bodies => Systems.Sum(s => s.Bodies.Count);
    public long Value => Systems.Sum(s => s.Value);
    public string WebUrl => $"{ServiceEndpoints.Spansh.Site}{Kind switch
    {
        RichesKind.EarthLike => "earth",
        RichesKind.Ammonia => "ammonia",
        RichesKind.RockyMetal => "rocky-metal",
        _ => "riches",
    }}/results/{Job}";
}

/// <summary>Why a plot failed, in words for the user.</summary>
public sealed class PlotException(string message) : Exception(message)
{
    /// <summary>What a search says when Spansh does not know the system it searches from.</summary>
    public const string UnknownSystemText = "Your current system is not known by Spansh.";

    /// <summary>Spansh answered "invalid request": what its searches say about a reference system it does not know.</summary>
    public bool UnknownSystem => Message.Contains("invalid request", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Spansh's galaxy plotter ("exact plotter"): a job is submitted with the ship's FSD and tank, then polled until
/// Spansh has the route. Spansh keeps improving the route for the whole time it is given, so a plot takes about that
/// long. Every request is reported on the Spansh channel (status bar counts).
/// </summary>
public sealed partial class SpanshPlotter(HttpClient http, IServiceReporter reporter, TimeProvider? time = null)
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

    /// <summary>Plots a galaxy route. <paramref name="progress"/> gets the time waited so far.</summary>
    /// <exception cref="PlotException">Spansh said no, or could not be reached.</exception>
    public async Task<GalaxyRoute> PlotAsync(GalaxyRequest request, IProgress<TimeSpan>? progress = null, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(request.From) || string.IsNullOrWhiteSpace(request.To))
            throw new PlotException("Choose where the route starts and where it goes.");
        var (job, result) = await RunJobAsync(ServiceEndpoints.Spansh.GalaxyRoute, Form(request),
            TimeSpan.FromSeconds(request.MaxTimeSeconds + 90), progress, cancel);
        return ParseRoute(job, (JsonObject)result);
    }

    /// <summary>Plots a neutron route. <paramref name="progress"/> gets the time waited so far.</summary>
    /// <exception cref="PlotException">Spansh said no, or could not be reached.</exception>
    public async Task<NeutronRoute> PlotAsync(NeutronRequest request, IProgress<TimeSpan>? progress = null, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(request.From) || string.IsNullOrWhiteSpace(request.To))
            throw new PlotException("Choose where the route starts and where it goes.");
        if (request.Range <= 0) throw new PlotException("The jump range must be more than 0 ly.");
        var (job, result) = await RunJobAsync(ServiceEndpoints.Spansh.NeutronRoute, NeutronForm(request), TimeSpan.FromSeconds(120), progress, cancel);
        return ParseNeutron(job, (JsonObject)result);
    }

    /// <summary>Plots a fleet carrier route. <paramref name="progress"/> gets the time waited so far.</summary>
    /// <exception cref="PlotException">Spansh said no, or could not be reached.</exception>
    public async Task<CarrierRoute> PlotAsync(CarrierRequest request, IProgress<TimeSpan>? progress = null, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(request.From) || !request.Destinations.Any(d => !string.IsNullOrWhiteSpace(d)))
            throw new PlotException("Choose where the carrier starts and where it goes.");
        if (request.FuelLoaded is > 1000) throw new PlotException("A carrier's tank holds at most 1 000 t of tritium.");
        if (request.CapacityUsed > request.Capacity) throw new PlotException($"The carrier only holds {request.Capacity:#,0} t.");
        var (job, result) = await RunJobAsync(ServiceEndpoints.Spansh.CarrierRoute, CarrierForm(request), TimeSpan.FromSeconds(180), progress, cancel);
        return ParseCarrier(job, (JsonObject)result);
    }

    /// <summary>The form Spansh's fleet carrier plotter sends.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> CarrierForm(CarrierRequest r)
    {
        static string Int(int i) => i.ToString(CultureInfo.InvariantCulture);
        var form = new List<KeyValuePair<string, string>> { new("source", r.From.Trim()) };
        foreach (var d in r.Destinations.Where(d => !string.IsNullOrWhiteSpace(d))) form.Add(new("destinations", d.Trim()));
        form.Add(new("capacity", Int(r.Capacity)));
        form.Add(new("mass", Int(r.Mass)));
        form.Add(new("capacity_used", Int(Math.Max(0, r.CapacityUsed))));
        if (r.FuelLoaded is { } fuel)
        {
            form.Add(new("calculate_starting_fuel", "0"));
            form.Add(new("fuel_loaded", Int(Math.Clamp(fuel, 0, 1000))));
            form.Add(new("tritium_stored", Int(Math.Max(0, r.TritiumStored))));
        }
        else form.Add(new("calculate_starting_fuel", "1"));
        return form;
    }

    /// <summary>The rows of a carrier job. Spansh lists each destination on the way twice (arriving, then a 0 ly
    /// "leaving" row); the two are folded into one.</summary>
    internal static CarrierRoute ParseCarrier(string job, JsonObject result)
    {
        var jumps = new List<CarrierJump>();
        foreach (var j in (result["jumps"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (Str(j["name"]) is not { Length: > 0 } name) continue;
            (double, double, double)? pos = Num(j["x"]) is { } x && Num(j["y"]) is { } y && Num(j["z"]) is { } z ? (x, y, z) : null;
            var restock = Bool(j["must_restock"]) ? Math.Max(1, (int)(Num(j["restock_amount"]) ?? 0)) : 0;
            var jump = new CarrierJump(name, Long(j["id64"]), pos, Num(j["distance"]) ?? 0, Num(j["distance_to_destination"]) ?? 0,
                (int)(Num(j["fuel_in_tank"]) ?? 0), (int)(Num(j["fuel_used"]) ?? 0), (int)(Num(j["tritium_in_market"]) ?? 0),
                Bool(j["has_icy_ring"]), Bool(j["is_system_pristine"]), restock, Bool(j["is_desired_destination"]));
            if (jumps.Count > 0 && jump.Distance <= 0 && jumps[^1] is var last
                && (last.Id64 is { } a && jump.Id64 is { } b ? a == b : string.Equals(last.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                jumps[^1] = last with
                {
                    FuelInTank = jump.FuelInTank,
                    TritiumInMarket = jump.TritiumInMarket,
                    RestockAmount = last.RestockAmount + jump.RestockAmount,
                };
                continue;
            }
            jumps.Add(jump);
        }
        if (jumps.Count == 0) throw new PlotException("Spansh found no route.");
        return new CarrierRoute(job, jumps);
    }

    /// <summary>Plots a Road to Riches route. <paramref name="progress"/> gets the time waited so far.</summary>
    /// <exception cref="PlotException">Spansh said no, or could not be reached.</exception>
    public async Task<RichesRoute> PlotAsync(RichesRequest request, IProgress<TimeSpan>? progress = null, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(request.From)) throw new PlotException("Choose where the route starts.");
        if (request.Range <= 0) throw new PlotException("The jump range must be more than 0 ly.");
        if (request.Radius <= 0 || request.MaxSystems <= 0) throw new PlotException("The radius and the number of systems must be more than 0.");
        var (job, result) = await RunJobAsync(ServiceEndpoints.Spansh.RichesRoute, RichesForm(request), TimeSpan.FromSeconds(180), progress, cancel);
        return ParseRiches(job, result, request.Kind);
    }

    /// <summary>The form Spansh's Road to Riches sends (the specialised planners only add body types and a minimum of 1 cr).</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> RichesForm(RichesRequest r)
    {
        static string Int(long i) => i.ToString(CultureInfo.InvariantCulture);
        var form = new List<KeyValuePair<string, string>> { new("from", r.From.Trim()) };
        var loop = string.IsNullOrWhiteSpace(r.To);
        if (!loop) form.Add(new("to", r.To!.Trim()));
        form.Add(new("range", Math.Round(r.Range, 2).ToString("R", CultureInfo.InvariantCulture)));
        form.Add(new("radius", Int(r.Radius)));
        form.Add(new("max_results", Int(r.MaxSystems)));
        form.Add(new("max_distance", Int(r.MaxDistance)));
        form.Add(new("min_value", Int(r.Kind == RichesKind.Valuable ? Math.Max(1, r.MinValue) : 1)));
        form.Add(new("use_mapping_value", r.UseMappingValue ? "1" : "0"));
        form.Add(new("avoid_thargoids", r.AvoidThargoids ? "1" : "0"));
        form.Add(new("loop", loop ? "1" : "0"));
        foreach (var t in r.BodyTypes) form.Add(new("body_types", t));
        return form;
    }

    internal static RichesRoute ParseRiches(string job, JsonNode result, RichesKind kind)
    {
        // The result is the list of systems itself (some answers wrap it in "systems").
        var list = result as JsonArray ?? result["systems"] as JsonArray ?? [];
        var systems = new List<RichesSystem>();
        foreach (var s in list.OfType<JsonObject>())
        {
            if (Str(s["name"]) is not { Length: > 0 } name) continue;
            (double, double, double)? pos = Num(s["x"]) is { } x && Num(s["y"]) is { } y && Num(s["z"]) is { } z ? (x, y, z) : null;
            var bodies = (s["bodies"] as JsonArray ?? []).OfType<JsonObject>()
                .Where(b => Str(b["name"]) is { Length: > 0 })
                .Select(b => new RichesBody(Str(b["name"])!, Long(b["id64"]), Str(b["subtype"]) ?? Str(b["type"]), Bool(b["is_terraformable"]),
                    Num(b["distance_to_arrival"]) ?? 0, (long)(Num(b["estimated_scan_value"]) ?? 0), (long)(Num(b["estimated_mapping_value"]) ?? 0)))
                .ToList();
            systems.Add(new RichesSystem(name, Long(s["id64"]), pos, (int)(Num(s["jumps"]) ?? 0), bodies));
        }
        if (systems.Count == 0) throw new PlotException("Spansh found no systems worth the trip. Try a bigger radius or a lower minimum value.");
        return new RichesRoute(job, systems, kind);
    }

    /// <summary>The form Spansh's neutron plotter sends.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> NeutronForm(NeutronRequest r)
    {
        var form = new List<KeyValuePair<string, string>>
        {
            new("efficiency", Math.Clamp(r.Efficiency, 1, 100).ToString(CultureInfo.InvariantCulture)),
            new("range", Math.Round(r.Range, 2).ToString("R", CultureInfo.InvariantCulture)),
            new("from", r.From.Trim()),
            new("to", r.To.Trim()),
            new("supercharge_multiplier", r.SuperchargeMultiplier.ToString(CultureInfo.InvariantCulture)),
        };
        foreach (var v in r.Via.Where(v => !string.IsNullOrWhiteSpace(v))) form.Add(new("via", v.Trim()));
        return form;
    }

    /// <summary>Submits a job and polls until Spansh has the answer; returns the job id and its "result".</summary>
    private async Task<(string Job, JsonNode Result)> RunJobAsync(string endpoint, IReadOnlyList<KeyValuePair<string, string>> form,
        TimeSpan limit, IProgress<TimeSpan>? progress, CancellationToken cancel)
    {
        var started = _time.GetUtcNow();
        var (status, body) = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new FormUrlEncodedContent(form),
        }, cancel);
        var envelope = Parse(body);
        if (status is < 200 or >= 300)
            throw new PlotException(Failure(envelope) ?? $"Spansh did not take the request (HTTP {status}).");
        if (envelope is null) throw new PlotException("Spansh's answer could not be read.");

        var job = Str(envelope["job"]) ?? "";
        var delay = FirstPoll;
        while (envelope["result"] is not (JsonObject or JsonArray))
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
        return (job, envelope["result"]!);
    }

    internal static NeutronRoute ParseNeutron(string job, JsonObject result)
    {
        var stops = new List<NeutronStop>();
        foreach (var j in (result["system_jumps"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (Str(j["system"]) is not { Length: > 0 } name) continue;
            (double, double, double)? pos = Num(j["x"]) is { } x && Num(j["y"]) is { } y && Num(j["z"]) is { } z ? (x, y, z) : null;
            stops.Add(new NeutronStop(name, Long(j["id64"]), pos, Num(j["distance_jumped"]) ?? 0, Num(j["distance_left"]) ?? 0,
                (int)(Num(j["jumps"]) ?? 0), Bool(j["neutron_star"])));
        }
        if (stops.Count == 0) throw new PlotException("Spansh found no route.");
        return new NeutronRoute(job, stops, Num(result["range"]) ?? 0, (int)(Num(result["efficiency"]) ?? 0));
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
            var sent = request.Content is null ? "" : await request.Content.ReadAsStringAsync(timeout.Token);
            using var response = await http.SendAsync(request, timeout.Token);
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            reporter.DataReceived(body.Length);
            reporter.Exchange($"{request.Method} {request.RequestUri}" + (sent.Length > 0 ? "\n\n" + sent : ""), (int)response.StatusCode, body);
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
    private static double? Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d
        : n is JsonValue s && s.TryGetValue<string>(out var t) && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : null;
    private static long? Long(JsonNode? n) => n is JsonValue v && v.TryGetValue<long>(out var l) ? l
        : n is JsonValue s && s.TryGetValue<string>(out var t) && long.TryParse(t, out var p) ? p : null;
    private static bool Bool(JsonNode? n) => n is JsonValue v && (v.TryGetValue<bool>(out var b) ? b : v.TryGetValue<long>(out var l) && l != 0);
}
