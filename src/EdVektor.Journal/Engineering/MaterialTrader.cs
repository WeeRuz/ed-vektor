namespace EdVektor.Journal.Engineering;

/// <summary>One trade at a material trader: give so many of one material, get so many of another.</summary>
public sealed record TraderTrade(string Give, int GiveCount, string Receive, int ReceiveCount, MaterialKind Trader)
{
    /// <summary>Whether the two are in different families (six times dearer).</summary>
    public bool CrossCategory => Materials.Find(Give)?.Category != Materials.Find(Receive)?.Category;
}

/// <summary>Why the trader cannot cover a shortfall.</summary>
public enum ShortReason
{
    /// <summary>Not a material (a commodity or something unknown): traders do not deal in it.</summary>
    NotAMaterial,

    /// <summary>Guardian or Thargoid material: no trader takes or sells it.</summary>
    NotTradeable,

    /// <summary>Not enough to spare of anything that could be traded for it.</summary>
    NotEnoughToTrade,

    /// <summary>More than the ship can hold of it at once.</summary>
    OverCap,
}

public sealed record Shortfall(string Symbol, int Count, ShortReason Reason);

/// <summary>What is missing and how a material trader can make it up.</summary>
public sealed record TraderPlan(IReadOnlyList<(string Symbol, int Count)> Missing, IReadOnlyList<TraderTrade> Trades, IReadOnlyList<Shortfall> StillToCollect)
{
    public bool IsComplete => StillToCollect.Count == 0;
}

/// <summary>
/// Material trader rules and a planner that fills a shopping list from what you have to spare.
/// Within a family: one up a grade costs 6, one down a grade gives 3. Across families of the same kind it costs six
/// times more. Raw, manufactured and encoded never mix, and Guardian and Thargoid materials are not traded.
/// </summary>
public static class MaterialTrader
{
    /// <summary>Kept back of every material the planner trades away: a tenth of what the ship can hold.</summary>
    public const int ReservePercent = 10;

    /// <summary>How many of <paramref name="from"/> buy how many of <paramref name="to"/>; null when they cannot be traded.</summary>
    public static (int Give, int Receive)? Ratio(string from, string to) =>
        Materials.Find(from) is { } a && Materials.Find(to) is { } b ? Ratio(a, b) : null;

    public static (int Give, int Receive)? Ratio(Material from, Material to)
    {
        if (from.Symbol == to.Symbol || from.Kind != to.Kind || !from.Tradeable || !to.Tradeable) return null;
        if (from.Grade < 1 || to.Grade < 1 || from.Grade > Materials.MaxGrade(from.Kind) || to.Grade > Materials.MaxGrade(to.Kind)) return null;
        int give, receive;
        if (to.Grade > from.Grade) (give, receive) = (Pow(6, to.Grade - from.Grade), 1);
        else (give, receive) = (1, Pow(3, from.Grade - to.Grade));
        if (from.Category != to.Category) give *= 6;
        var g = Gcd(give, receive);
        return (give / g, receive / g);
    }

    /// <summary>
    /// Works out what is missing for <paramref name="needed"/> and which trades make it up from what is spare in
    /// <paramref name="have"/>. Materials on the list are never traded away; the rarest shortfalls are planned first;
    /// trades in the same family are preferred, then the ones that use the smallest share of a stock.
    /// </summary>
    public static TraderPlan Plan(IEnumerable<(string Symbol, int Count)> needed, IReadOnlyDictionary<string, int> have, bool crossCategory = true)
    {
        var need = new List<(string Symbol, int Count)>();
        foreach (var (symbol, count) in needed)
        {
            var key = Materials.Key(symbol);
            var i = need.FindIndex(n => n.Symbol == key);
            if (i >= 0) need[i] = (key, need[i].Count + count);
            else need.Add((key, count));
        }
        int Held(string s) => have.TryGetValue(s, out var n) ? Math.Max(0, n) : 0;

        var missing = new List<(string, int)>();
        foreach (var (symbol, count) in need)
            if (count > Held(symbol)) missing.Add((symbol, count - Held(symbol)));

        // What can be traded away: everything held that is not on the list, less the reserve.
        var pool = new List<(Material Material, int Spare)>();
        foreach (var (symbol, count) in have)
        {
            if (need.Exists(n => n.Symbol == symbol) || Materials.Find(symbol) is not { Tradeable: true } m) continue;
            var spare = count - m.Cap * ReservePercent / 100;
            if (spare > 0) pool.Add((m, spare));
        }
        pool.Sort((a, b) => string.CompareOrdinal(a.Material.Symbol, b.Material.Symbol));

        var trades = new List<TraderTrade>();
        var still = new List<Shortfall>();
        foreach (var (symbol, short_) in missing.OrderByDescending(m => Materials.Find(m.Item1)?.Grade ?? 0))
        {
            if (Materials.Find(symbol) is not { } target)
            {
                still.Add(new Shortfall(symbol, short_, ShortReason.NotAMaterial));
                continue;
            }
            if (!target.Tradeable)
            {
                still.Add(new Shortfall(symbol, short_, ShortReason.NotTradeable));
                continue;
            }
            var room = Math.Max(0, target.Cap - Held(symbol));
            var remaining = Math.Min(short_, room);
            var overCap = short_ - remaining;
            while (remaining > 0)
            {
                var best = -1;
                (bool Cross, bool Partial, long Share, int Spend) bestScore = default;
                int bestUnits = 0, bestGive = 0, bestReceive = 0;
                for (var p = 0; p < pool.Count; p++)
                {
                    var (src, spare) = pool[p];
                    if (Ratio(src, target) is not { } ratio) continue;
                    var (give, receive) = ratio;
                    var cross = src.Category != target.Category;
                    if (cross && !crossCategory) continue;
                    var wanted = (remaining + receive - 1) / receive;
                    var units = Math.Min(wanted, Math.Min(spare / give, room / receive));
                    if (units == 0) continue;
                    var score = (cross, units < wanted, (long)units * give * 1_000_000 / spare, units * give);
                    if (best < 0 || Less(score, bestScore))
                    {
                        best = p;
                        bestScore = score;
                        (bestUnits, bestGive, bestReceive) = (units, give, receive);
                    }
                }
                if (best < 0) break;
                var (m, left) = pool[best];
                pool[best] = (m, left - bestUnits * bestGive);
                var got = bestUnits * bestReceive;
                var same = trades.FindIndex(t => t.Give == m.Symbol && t.Receive == target.Symbol);
                if (same >= 0) trades[same] = trades[same] with { GiveCount = trades[same].GiveCount + bestUnits * bestGive, ReceiveCount = trades[same].ReceiveCount + got };
                else trades.Add(new TraderTrade(m.Symbol, bestUnits * bestGive, target.Symbol, got, target.Kind));
                remaining = Math.Max(0, remaining - got);
                room = Math.Max(0, room - got);
            }
            if (remaining > 0) still.Add(new Shortfall(symbol, remaining, ShortReason.NotEnoughToTrade));
            if (overCap > 0) still.Add(new Shortfall(symbol, overCap, ShortReason.OverCap));
        }
        return new TraderPlan(missing, trades, still);
    }

    /// <summary>Everything one wish needs: each grade from <paramref name="from"/> to <paramref name="to"/>, <paramref name="rolls"/> times.</summary>
    public static List<(string Symbol, int Count)> Needs(Blueprint blueprint, int from, int to, int rolls, Experimental? experimental = null)
    {
        var list = new List<(string Symbol, int Count)>();
        void Add(string s, int n)
        {
            if (n <= 0) return;
            var i = list.FindIndex(x => x.Symbol == s);
            if (i >= 0) list[i] = (s, list[i].Count + n);
            else list.Add((s, n));
        }
        for (var g = Math.Max(1, from); g <= Math.Min(to, blueprint.MaxGrade); g++)
            foreach (var ing in blueprint.Recipe(g)) Add(ing.Symbol, ing.Count * rolls);
        if (experimental is not null)
            foreach (var ing in experimental.Cost) Add(ing.Symbol, ing.Count);
        return list;
    }

    private static bool Less((bool, bool, long, int) a, (bool, bool, long, int) b)
    {
        var c = a.Item1.CompareTo(b.Item1);
        if (c == 0) c = a.Item2.CompareTo(b.Item2);
        if (c == 0) c = a.Item3.CompareTo(b.Item3);
        if (c == 0) c = a.Item4.CompareTo(b.Item4);
        return c < 0;
    }

    private static int Pow(int b, int e)
    {
        var r = 1;
        for (var i = 0; i < e; i++) r *= b;
        return r;
    }

    private static int Gcd(int a, int b)
    {
        while (b != 0) (a, b) = (b, a % b);
        return Math.Max(1, a);
    }
}
