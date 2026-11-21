namespace EdVektor.Journal;

/// <summary>
/// A body's place in its system, read from its name. Procedurally named bodies say where they are:
/// "AB 3 a" is moon a of planet 3 around the A-B pair, "C" is star C, "ABC 4" is planet 4 around stars A, B and C.
/// </summary>
/// <param name="Stars">The star letters ("", "A", "AB", "ABC"…).</param>
/// <param name="Planet">The planet number; null for a star.</param>
/// <param name="Moons">Moon letters, outermost first ("a", or "a a" for a moon of a moon).</param>
/// <param name="Parsed">False for named bodies ("Earth") whose names say nothing.</param>
public sealed record Designation(string Stars, int? Planet, IReadOnlyList<string> Moons, bool Parsed)
{
    public bool IsStar => Parsed && Planet is null;
    public bool IsMoon => Moons.Count > 0;

    /// <summary>The planet this one is a moon of, as a designation key ("AB 3").</summary>
    public string PlanetKey => Planet is { } p ? (Stars.Length > 0 ? Stars + " " : "") + p : Stars;

    /// <summary>Reads the part of a body's name after the system's name.</summary>
    public static Designation Parse(string systemName, string bodyName)
    {
        if (bodyName.Equals(systemName, StringComparison.OrdinalIgnoreCase)) return new Designation("", null, [], true);
        if (!bodyName.StartsWith(systemName + " ", StringComparison.OrdinalIgnoreCase)) return new Designation("", null, [], false);
        var tokens = bodyName[(systemName.Length + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var i = 0;
        var stars = "";
        if (i < tokens.Length && tokens[i].All(c => c is >= 'A' and <= 'Z')) stars = tokens[i++];
        int? planet = null;
        if (i < tokens.Length && int.TryParse(tokens[i], out var n)) { planet = n; i++; }
        var moons = new List<string>();
        while (i < tokens.Length && tokens[i].All(c => c is >= 'a' and <= 'z')) moons.Add(tokens[i++]);
        var ok = i == tokens.Length && (stars.Length > 0 || planet is not null) && (moons.Count == 0 || planet is not null);
        return ok ? new Designation(stars, planet, moons, true) : new Designation("", null, [], false);
    }
}

/// <summary>One body in system order, with how deep it sits (star 0, planet 1, moon 2, moon of a moon 3).</summary>
public sealed record OrderedBody(ScannedBody Body, Designation Designation, int Depth);

/// <summary>Puts a system's bodies in the order of the system map.</summary>
public static class BodyOrder
{
    /// <summary>
    /// Each star, then the planets around it, then planets around it and the stars before it ("AB 1" after B), each
    /// planet followed by its moons. Bodies whose names say nothing come last, by distance.
    /// </summary>
    public static IReadOnlyList<OrderedBody> Of(SystemScan sys)
    {
        var bodies = sys.Scanned
            .Where(b => b.IsStar || b.IsPlanet)
            .Select(b => (Body: b, D: Designation.Parse(sys.Name, b.Name)))
            .ToList();
        // Where each star letter comes in the system ("A" 0, "B" 1…), from the stars actually scanned.
        var letters = bodies.Where(x => x.D.IsStar).SelectMany(x => x.D.Stars).Distinct().OrderBy(c => c).ToList();
        int Anchor(string stars) => stars.Length == 0 ? 0 : stars.Max(c => letters.IndexOf(c) is >= 0 and var i ? i : c - 'A');

        return bodies
            .OrderBy(x => x.D.Parsed ? 0 : 1)
            .ThenBy(x => x.D.Parsed ? Anchor(x.D.Stars) : 0)
            .ThenBy(x => x.D.IsStar ? 0 : Math.Max(1, x.D.Stars.Length))
            .ThenBy(x => x.D.Stars, StringComparer.Ordinal)
            .ThenBy(x => x.D.Planet ?? 0)
            .ThenBy(x => string.Join(" ", x.D.Moons), StringComparer.Ordinal)
            .ThenBy(x => x.Body.DistanceLs)
            .Select(x => new OrderedBody(x.Body, x.D, x.D.IsStar ? 0 : x.D.Parsed ? 1 + x.D.Moons.Count : x.Body.IsMoon ? 2 : 1))
            .ToList();
    }
}
