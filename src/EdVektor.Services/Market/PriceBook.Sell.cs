using EdVektor.Journal;

namespace EdVektor.Services.Market;

/// <summary>What to sell: the hold, what can be sold of it (mission cargo, stolen goods and limpets left out).</summary>
/// <param name="Hold">Commodity symbol and tonnes.</param>
public sealed record SaleQuery(
    IReadOnlyList<(string Symbol, long Tonnes)> Hold, (double X, double Y, double Z)? Origin, double MaxDistanceLy = 0,
    bool LargePadOnly = false, bool IncludeCarriers = true, TimeSpan? MaxAge = null);

/// <summary>Part of the hold sold at a stop: as much as the station's demand takes.</summary>
public sealed record SaleLine(string Symbol, long Tonnes, long Price)
{
    public long Total => Tonnes * Price;
}

/// <summary>One station that buys some of the hold, and what it pays for it all.</summary>
public sealed record SaleStop(StoredMarket Market, double? DistanceLy, IReadOnlyList<SaleLine> Lines)
{
    public long Total => Lines.Sum(l => l.Total);
    public long Tonnes => Lines.Sum(l => l.Tonnes);
}

/// <summary>The best buyers of one commodity in the hold, best price first.</summary>
public sealed record SaleItem(string Symbol, long Tonnes, IReadOnlyList<Offer> Buyers);

/// <summary>Where to sell the hold: the best single stops, and the best buyers of each commodity.</summary>
public sealed record SalePlan(IReadOnlyList<SaleStop> Stops, IReadOnlyList<SaleItem> Items);

public sealed partial class PriceBook
{
    /// <summary>Stops shown at most.</summary>
    public const int MaxStops = 50;

    /// <summary>Buyers kept per commodity.</summary>
    public const int BuyersPerItem = 5;

    /// <summary>
    /// Where to sell the hold. A stop pays for everything of the hold it buys, each commodity up to the station's
    /// demand; stops are ordered by what they pay in all, then by distance. A distance limit applies only where
    /// positions are known, as in <see cref="Find"/>.
    /// </summary>
    public SalePlan PlanSale(SaleQuery q, DateTimeOffset? now = null)
    {
        var hold = q.Hold.Where(h => h.Tonnes > 0)
            .GroupBy(h => Commodity.Symbol(h.Symbol))
            .Select(g => (Symbol: g.Key, Tonnes: g.Sum(h => h.Tonnes)))
            .ToList();
        if (hold.Count == 0) return new SalePlan([], []);
        List<StoredMarket> markets;
        Dictionary<string, (double, double, double)> positions;
        var items = new List<(string Symbol, long Tonnes, short Index)>();
        lock (_lock)
        {
            foreach (var h in hold)
                if (_index.TryGetValue(h.Symbol, out var i)) items.Add((h.Symbol, h.Tonnes, i));
            markets = [.. _markets.Values];
            positions = new(_systems, StringComparer.OrdinalIgnoreCase);
        }
        var oldest = q.MaxAge is { } age ? (now ?? DateTimeOffset.UtcNow) - age : DateTimeOffset.MinValue;
        var stops = new List<SaleStop>();
        var buyers = items.ToDictionary(i => i.Symbol, _ => new List<Offer>());
        foreach (var m in markets)
        {
            if (m.Updated < oldest) continue;
            if (!q.IncludeCarriers && m.IsFleetCarrier) continue;
            if (q.LargePadOnly && m.Pad != 'L') continue;
            double? distance = q.Origin is { } o && positions.TryGetValue(m.System, out var p) ? Distance(o, p) : null;
            if (q.MaxDistanceLy > 0 && q.Origin is not null && (distance is null || distance > q.MaxDistanceLy)) continue;
            List<SaleLine>? lines = null;
            foreach (var (symbol, tonnes, index) in items)
            {
                if (m.Row(index) is not { CanSell: true, Demand: > 0 } row) continue;
                (lines ??= []).Add(new SaleLine(symbol, Math.Min(tonnes, row.Demand), row.Sell));
                buyers[symbol].Add(new Offer(m, row, distance));
            }
            if (lines is not null) stops.Add(new SaleStop(m, distance, lines));
        }
        var best = stops
            .OrderByDescending(s => s.Total)
            .ThenBy(s => s.DistanceLy ?? double.MaxValue)
            .Take(MaxStops)
            .ToList();
        var perItem = hold
            .Select(h => new SaleItem(h.Symbol, h.Tonnes, buyers.TryGetValue(h.Symbol, out var b)
                ? [.. b.OrderByDescending(o => o.Row.Sell).ThenBy(o => o.DistanceLy ?? double.MaxValue).Take(BuyersPerItem)]
                : []))
            .ToList();
        return new SalePlan(best, perItem);
    }
}
