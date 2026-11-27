using System.Text.Json;

namespace EdVektor.Services.AppMissions;

/// <summary>
/// Where you are and what fits there, when the board makes up missions: how far from Sol and Colonia, whether you play
/// Odyssey, whether you docked lately (a carrier in the black counts) and how far your ship jumps.
/// </summary>
public sealed record MissionContext(double? DistSol, double? DistColonia, bool Odyssey, bool DockedLately, double BestJump)
{
    public static readonly MissionContext Unknown = new(null, null, false, false, 0);

    /// <summary>Within this of Sol is the Bubble (colonisation has spread it).</summary>
    public const double BubbleRadius = 800;
    /// <summary>Within this of Colonia is the Colonia region.</summary>
    public const double ColoniaRadius = 400;

    public bool Known => DistSol is not null;
    public bool Populated => DistSol < BubbleRadius || DistColonia < ColoniaRadius;
    public bool CanSell => Populated || DockedLately;

    public bool Allows(MissionNeeds needs) => needs switch
    {
        MissionNeeds.Odyssey => Odyssey,
        MissionNeeds.SellPoint => CanSell,
        MissionNeeds.Populated => Populated,
        _ => true,
    };

    /// <summary>"The Bubble", "Colonia", "Deep space".</summary>
    public string Region => !Known ? "Unknown" : DistSol < BubbleRadius ? "The Bubble" : DistColonia < ColoniaRadius ? "Colonia" : "Deep space";
}

/// <summary>
/// What the board follows in the journal besides the missions: your position, the game, when you last docked, your
/// recent jumps, and the bodies and stars of the system you are in (a mapping or a landing needs to know what the body
/// is). Only the current system is kept, so this stays small whatever the journal holds.
/// </summary>
public sealed class MissionWorld
{
    public static readonly (double X, double Y, double Z) Colonia = (-9530.5, -910.28125, 19808.125);
    private const int JumpMemory = 60;

    /// <summary>What a body in the current system is.</summary>
    public sealed record BodyFacts(string? PlanetClass, bool WasMapped, double Gravity, bool Atmosphere);

    private readonly Queue<double> _jumps = new();

    public double[]? Position { get; private set; }
    public long? SystemAddress { get; private set; }
    public bool Odyssey { get; private set; }
    public DateTimeOffset? LastDocked { get; private set; }

    /// <summary>The current system's bodies by BodyID.</summary>
    public Dictionary<int, BodyFacts> Bodies { get; } = [];

    /// <summary>The star groups seen in the current system (the arrival star and every star scanned).</summary>
    public HashSet<string> SystemStars { get; } = [];

    public double? DistSol => Position is { } p ? Math.Sqrt(p[0] * p[0] + p[1] * p[1] + p[2] * p[2]) : null;

    public double? DistColonia => Position is { } p
        ? Math.Sqrt(Sq(p[0] - Colonia.X) + Sq(p[1] - Colonia.Y) + Sq(p[2] - Colonia.Z)) : null;

    private static double Sq(double v) => v * v;

    /// <summary>The longest of your recent jumps (0 when none).</summary>
    public double BestJump => _jumps.Count == 0 ? 0 : _jumps.Max();

    public MissionContext Context(DateTimeOffset now) =>
        new(DistSol, DistColonia, Odyssey, LastDocked is { } d && now - d < TimeSpan.FromDays(3), BestJump);

    /// <summary>Takes in a journal line. Runs before the missions count it.</summary>
    public void Observe(string ev, DateTimeOffset ts, JsonElement e)
    {
        switch (ev)
        {
            case "LoadGame":
                if (e.TryGetProperty("Odyssey", out var o) && o.ValueKind == JsonValueKind.True) Odyssey = true;
                break;
            case "Disembark" or "ScanOrganic":
                Odyssey = true;
                break;
            case "Location" or "FSDJump" or "CarrierJump":
                Arrive(e);
                if (ev == "FSDJump" && Num(e, "JumpDist") is { } d and > 0)
                {
                    _jumps.Enqueue(d);
                    while (_jumps.Count > JumpMemory) _jumps.Dequeue();
                }
                if (ev == "Location" && e.TryGetProperty("Docked", out var docked) && docked.ValueKind == JsonValueKind.True) LastDocked = ts;
                break;
            case "StartJump":
                if (Str(e, "JumpType") == "Hyperspace" && Str(e, "StarClass") is { } cls)
                {
                    // The star of the system you are about to arrive in.
                    _arrivalStar = cls;
                }
                break;
            case "Docked":
                LastDocked = ts;
                break;
            case "Scan":
                Scan(e);
                break;
        }
    }

    private string? _arrivalStar;

    private void Arrive(JsonElement e)
    {
        if (e.TryGetProperty("StarPos", out var p) && p.ValueKind == JsonValueKind.Array && p.GetArrayLength() == 3)
            Position = [p[0].GetDouble(), p[1].GetDouble(), p[2].GetDouble()];
        var address = Long(e, "SystemAddress");
        if (address != SystemAddress)
        {
            SystemAddress = address;
            Bodies.Clear();
            SystemStars.Clear();
            if (_arrivalStar is { } star) SystemStars.UnionWith(MissionText.GroupsOf(star, null));
        }
        _arrivalStar = null;
    }

    private void Scan(JsonElement e)
    {
        if (Long(e, "SystemAddress") is { } a && a != SystemAddress) return;
        if (Str(e, "StarType") is { } star) SystemStars.UnionWith(MissionText.GroupsOf(star, Str(e, "Luminosity")));
        if (Num(e, "BodyID") is not { } id) return;
        var cls = Str(e, "PlanetClass");
        Bodies[(int)id] = new BodyFacts(cls, Bool(e, "WasMapped"), (Num(e, "SurfaceGravity") ?? 0) / 9.80665,
            Str(e, "Atmosphere") is { Length: > 0 });
    }

    internal static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    internal static double? Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    internal static long? Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l) ? l : null;

    internal static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
