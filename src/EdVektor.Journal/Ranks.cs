namespace EdVektor.Journal;

/// <summary>The commander's ranks, in the order the game lists them in the journal's Rank and Progress events.</summary>
public enum RankKind { Combat, Trade, Explore, Soldier, Exobiologist, Cqc, Empire, Federation }

/// <summary>Rank names as the game shows them (facts from the game, nothing taken from another tool).</summary>
public static class Ranks
{
    public static readonly IReadOnlyList<RankKind> All = Enum.GetValues<RankKind>();

    private static readonly string[] EliteTail = ["Elite", "Elite I", "Elite II", "Elite III", "Elite IV", "Elite V"];

    private static readonly Dictionary<RankKind, string[]> Names = new()
    {
        [RankKind.Combat] = ["Harmless", "Mostly Harmless", "Novice", "Competent", "Expert", "Master", "Dangerous", "Deadly", .. EliteTail],
        [RankKind.Trade] = ["Penniless", "Mostly Penniless", "Peddler", "Dealer", "Merchant", "Broker", "Entrepreneur", "Tycoon", .. EliteTail],
        [RankKind.Explore] = ["Aimless", "Mostly Aimless", "Scout", "Surveyor", "Trailblazer", "Pathfinder", "Ranger", "Pioneer", .. EliteTail],
        [RankKind.Soldier] = ["Defenceless", "Mostly Defenceless", "Rookie", "Soldier", "Gunslinger", "Warrior", "Gladiator", "Deadeye", .. EliteTail],
        [RankKind.Exobiologist] = ["Directionless", "Mostly Directionless", "Compiler", "Collector", "Cataloguer", "Taxonomist", "Ecologist", "Geneticist", .. EliteTail],
        [RankKind.Cqc] = ["Helpless", "Mostly Helpless", "Amateur", "Semi Professional", "Professional", "Champion", "Hero", "Legend", .. EliteTail],
        [RankKind.Empire] = ["None", "Outsider", "Serf", "Master", "Squire", "Knight", "Lord", "Baron", "Viscount", "Count", "Earl", "Marquis", "Duke", "Prince", "King"],
        [RankKind.Federation] = ["None", "Recruit", "Cadet", "Midshipman", "Petty Officer", "Chief Petty Officer", "Warrant Officer", "Ensign", "Lieutenant",
            "Lieutenant Commander", "Post Commander", "Post Captain", "Rear Admiral", "Vice Admiral", "Admiral"],
    };

    /// <summary>The journal's key for the rank ("Combat", "Explore", "CQC"…).</summary>
    public static string JournalKey(this RankKind kind) => kind == RankKind.Cqc ? "CQC" : kind.ToString();

    /// <summary>What the menu calls it ("Exploration", "Mercenary"…).</summary>
    public static string Label(this RankKind kind) => kind switch
    {
        RankKind.Explore => "Exploration",
        RankKind.Soldier => "Mercenary",
        RankKind.Cqc => "CQC",
        _ => kind.ToString(),
    };

    /// <summary>The rank's name, e.g. Explore 6 = "Ranger"; "Rank 20" past the known names.</summary>
    public static string Name(RankKind kind, int rank)
    {
        var names = Names[kind];
        return rank >= 0 && rank < names.Length ? names[rank] : $"Rank {rank}";
    }

    /// <summary>The highest rank there is (Elite V, King, Admiral).</summary>
    public static int Max(RankKind kind) => Names[kind].Length - 1;
}
