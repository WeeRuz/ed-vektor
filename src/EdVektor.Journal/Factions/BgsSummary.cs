namespace EdVektor.Journal.Factions;

/// <summary>A total of one kind of work: the amount (credits, "+" or a count) and how many times.</summary>
public readonly record struct BgsTotal(long Amount, int Times);

/// <summary>Everything done for one faction in one system.</summary>
public sealed record FactionWork(string Faction, IReadOnlyDictionary<BgsKind, BgsTotal> Totals, DateTimeOffset Last)
{
    public long Influence => Totals.TryGetValue(BgsKind.MissionInfluence, out var t) ? t.Amount : 0;

    /// <summary>Credits handed in that help the faction (bounties, bonds, trade, data, search and rescue).</summary>
    public long HelpingCredits => Totals.Where(kv => kv.Key.Helps() && kv.Key.IsCredits()).Sum(kv => kv.Value.Amount);

    /// <summary>Things that hurt the faction (failed missions, crimes, black market sales).</summary>
    public int Harm => Totals.Where(kv => !kv.Key.Helps()).Sum(kv => kv.Value.Times);
}

/// <summary>Everything done in one system, per faction.</summary>
public sealed record SystemWork(string System, long SystemAddress, IReadOnlyList<FactionWork> Factions, DateTimeOffset Last);

public static class BgsSummary
{
    /// <summary>Work since <paramref name="since"/>, per system (latest work first) and faction (most work first).</summary>
    public static IReadOnlyList<SystemWork> Since(IEnumerable<BgsAction> actions, DateTimeOffset since)
    {
        var bySystem = actions
            .Where(a => a.Time >= since)
            .GroupBy(a => (a.SystemAddress, a.System));
        var list = new List<SystemWork>();
        foreach (var sys in bySystem)
        {
            var factions = sys
                .GroupBy(a => a.Faction, StringComparer.OrdinalIgnoreCase)
                .Select(f => new FactionWork(
                    f.First().Faction,
                    f.GroupBy(a => a.Kind).ToDictionary(k => k.Key, k => new BgsTotal(k.Sum(a => a.Amount), k.Count())),
                    f.Max(a => a.Time)))
                .OrderByDescending(f => f.Influence)
                .ThenByDescending(f => f.HelpingCredits)
                .ThenBy(f => f.Faction, StringComparer.OrdinalIgnoreCase)
                .ToList();
            list.Add(new SystemWork(sys.Key.System, sys.Key.SystemAddress, factions, factions.Max(f => f.Last)));
        }
        return [.. list.OrderByDescending(s => s.Last)];
    }

    /// <summary>Merits per UTC day since <paramref name="since"/>, oldest first, days without merits included as 0.</summary>
    public static IReadOnlyList<(DateOnly Day, long Merits)> MeritsPerDay(IEnumerable<MeritGain> merits, DateTimeOffset since, DateTimeOffset now)
    {
        var first = DateOnly.FromDateTime(since.UtcDateTime);
        var last = DateOnly.FromDateTime(now.UtcDateTime);
        var sums = merits.Where(m => m.Time >= since)
            .GroupBy(m => DateOnly.FromDateTime(m.Time.UtcDateTime))
            .ToDictionary(g => g.Key, g => g.Sum(m => m.Gained));
        var days = new List<(DateOnly, long)>();
        for (var d = first; d <= last; d = d.AddDays(1)) days.Add((d, sums.GetValueOrDefault(d)));
        return days;
    }
}
