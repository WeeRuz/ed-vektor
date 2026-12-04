namespace EdVektor.Services.Accolades;

/// <summary>
/// What kind of reward an accolade is. Accolades › Personal Records gives the first three; later Accolades pages add
/// their own kinds here (and a caption for the toast).
/// </summary>
public enum AccoladeKind
{
    /// <summary>A personal record beaten: the largest icy body, the longest jump...</summary>
    Record,
    /// <summary>A rare find made for the first time: an Earth-like world at a neutron star, a moon of a moon...</summary>
    Find,
    /// <summary>A tier of a milestone reached: 1,000 jumps, 100 Earth-like worlds...</summary>
    Milestone,
    /// <summary>An Vektor Mission completed (Accolades › Vektor Mission Board); its tier is the difficulty, 1 to 4.</summary>
    Mission,
}

/// <summary>
/// Something besides Personal Records that earns accolades (Vektor Missions...). Accolades adds its points to the score
/// and its accolades to the timeline.
/// </summary>
public interface IAccoladeSource
{
    /// <summary>All points it has given.</summary>
    long Points { get; }

    /// <summary>How many accolades it has given.</summary>
    int Count { get; }

    /// <summary>The accolades it gave, any order (all it keeps: Earned history lists them).</summary>
    IEnumerable<Accolade> Earned { get; }

    /// <summary>Points or accolades changed (on the UI thread).</summary>
    event Action? Changed;
}

/// <summary>
/// One reward: something new you found or achieved. Everything that gives accolades hands them out as these, so the
/// accolade toast, the voice and the pages show them all the same way.
/// </summary>
/// <param name="Kind">What kind of reward.</param>
/// <param name="Key">What it is about, stable ("record:Icy body:Largest", "find:MoonOfMoon", "milestone:jumps:3").</param>
/// <param name="Title">"Largest icy body", "A moon of a moon", "1,000 jumps".</param>
/// <param name="Detail">Where or what: "Synuefe AB-C d1-2 A 3", "Jumps · tier III of V".</param>
/// <param name="Value">The figure: "4,212 km"; null when there is none (a find).</param>
/// <param name="Was">The record it beat: "was 3,980 km"; null when nothing was beaten.</param>
/// <param name="Tier">The milestone's tier (1 to 5); for a find, 1 when it is extremely rare; 0 otherwise.</param>
/// <param name="Points">What it adds to your accolade score.</param>
/// <param name="Time">When it happened (the journal's time).</param>
public sealed record Accolade(AccoladeKind Kind, string Key, string Title, string Detail, string? Value, string? Was, int Tier,
    int Points, DateTimeOffset Time)
{
    /// <summary>"NEW RECORD", "RARE FIND", "MILESTONE": the toast's caption.</summary>
    public string Caption => Kind switch
    {
        AccoladeKind.Record => "NEW RECORD",
        AccoladeKind.Find => Tier > 0 ? "EXTREMELY RARE FIND" : "RARE FIND",
        AccoladeKind.Mission => "VEKTOR MISSION COMPLETE",
        _ => "MILESTONE",
    };

    /// <summary>What the voice says: "New record. Largest icy body, 4,212 km."</summary>
    public string Speech => Kind switch
    {
        AccoladeKind.Record => "New record. " + Title + (Value is { Length: > 0 } v ? ", " + v : "") + ".",
        AccoladeKind.Find => Tier > 0 ? "Extremely rare find. " + Title + ". Worth reporting to explorer groups." : "Rare find. " + Title + ".",
        AccoladeKind.Mission => "Vektor Mission complete. " + Title + ". " + Points + " points.",
        _ => "Milestone reached. " + Title + ".",
    };
}

/// <summary>The points each kind of accolade is worth, and the levels they add up to.</summary>
public static class AccoladePoints
{
    public const int Find = 50;
    public const int ExtremelyRareFind = 100;
    public const int Record = 2;

    /// <summary>A milestone's tier: 10, 20, 40, 80, 160.</summary>
    public static int Milestone(int tier) => 10 << Math.Clamp(tier - 1, 0, 8);

    /// <summary>The level a score gives: level n needs 25·(n-1)² points (level 2 at 25, 3 at 100, 10 at 2,025).</summary>
    public static int Level(long score) => (int)Math.Floor(Math.Sqrt(Math.Max(0, score) / 25.0)) + 1;

    /// <summary>The score a level starts at.</summary>
    public static long LevelStart(int level) => 25L * (level - 1) * (level - 1);
}
