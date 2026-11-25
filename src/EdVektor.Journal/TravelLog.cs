using System.Text.Json;

namespace EdVektor.Journal;

/// <summary>How you got to a place on your travels.</summary>
public enum TravelKind
{
    /// <summary>A hyperspace jump of your own (or a taxi's).</summary>
    Jump,

    /// <summary>A fleet carrier jumped with you on board.</summary>
    Carrier,

    /// <summary>
    /// You turned up somewhere else without a jump the journal tells of: the game was loaded in another system, you
    /// were rebought at a station, your ship was transferred. Nothing is drawn from the place before.
    /// </summary>
    Arrival,
}

/// <summary>One place on your travels, in the order you were there.</summary>
/// <param name="Name">The system.</param>
/// <param name="Address">Its id64, when the journal gives one.</param>
/// <param name="X">Galactic x, ly (right on the galaxy map).</param>
/// <param name="Y">Galactic y, ly (up out of the disc).</param>
/// <param name="Z">Galactic z, ly (towards the galactic centre).</param>
/// <param name="Time">When you got there.</param>
/// <param name="Kind">How you got there.</param>
public readonly record struct TravelPoint(string Name, long? Address, double X, double Y, double Z, DateTimeOffset Time, TravelKind Kind)
{
    public double DistanceTo(in TravelPoint other) =>
        Math.Sqrt((X - other.X) * (X - other.X) + (Y - other.Y) * (Y - other.Y) + (Z - other.Z) * (Z - other.Z));
}

/// <summary>
/// Your path through the galaxy: every system you arrived in, from Location, FSDJump and CarrierJump. Loading the game
/// where you left it adds nothing; turning up somewhere else without a jump starts a new leg.
/// </summary>
/// <remarks>Not thread safe. Feed it events oldest first.</remarks>
public sealed class TravelLog
{
    public static readonly IReadOnlySet<string> Events = new HashSet<string>(StringComparer.Ordinal) { "Location", "FSDJump", "CarrierJump" };

    private readonly List<TravelPoint> _points = [];

    public IReadOnlyList<TravelPoint> Points => _points;

    /// <summary>Where you are now (the last place), or null before the first.</summary>
    public TravelPoint? Last => _points.Count > 0 ? _points[^1] : null;

    /// <summary>Takes in one journal event; true when it added a place.</summary>
    public bool Observe(string eventName, DateTimeOffset timestamp, JsonElement e)
    {
        if (!Events.Contains(eventName)) return false;
        if (!e.TryGetProperty("StarSystem", out var n) || n.ValueKind != JsonValueKind.String || n.GetString() is not { Length: > 0 } name)
            return false;
        if (!e.TryGetProperty("StarPos", out var p) || p.ValueKind != JsonValueKind.Array || p.GetArrayLength() != 3) return false;
        long? address = e.TryGetProperty("SystemAddress", out var a) && a.TryGetInt64(out var av) ? av : null;
        var (x, y, z) = (p[0].GetDouble(), p[1].GetDouble(), p[2].GetDouble());

        TravelKind kind;
        switch (eventName)
        {
            case "FSDJump":
                kind = TravelKind.Jump;
                break;
            case "CarrierJump":
                // Written also when a carrier you are docked on jumps; a repeat in the same system is not a move.
                if (IsHere(address, name)) return false;
                kind = TravelKind.Carrier;
                break;
            default: // Location: after loading, docking on a carrier, a rebuy...
                if (IsHere(address, name)) return false;
                kind = TravelKind.Arrival;
                break;
        }
        _points.Add(new TravelPoint(name, address, x, y, z, timestamp, kind));
        return true;
    }

    private bool IsHere(long? address, string name) =>
        Last is { } last && (last.Address is { } mine && address is { } theirs
            ? mine == theirs
            : string.Equals(last.Name, name, StringComparison.OrdinalIgnoreCase));
}
