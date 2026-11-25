using EdVektor.Journal;

namespace EdVektor.Services.Market;

/// <summary>What unusual prices to look for.</summary>
/// <param name="StationBuys">True: stations paying far above the galactic average (sell there). False: selling far below it (buy there).</param>
/// <param name="MinRatio">How far from the average, e.g. 1.5 for half as much again (or a third less, buying).</param>
/// <param name="Cargo">Tonnes a load takes, for what a full load gains over the average.</param>
public sealed record DealQuery(
    bool StationBuys, double MinRatio, (double X, double Y, double Z)? Origin, double MaxDistanceLy = 0, long Cargo = 100,
    bool LargePadOnly = false, bool IncludeCarriers = true, TimeSpan? MaxAge = null, long MinQuantity = 1);

/// <summary>A price far off the galactic average.</summary>
/// <param name="Ratio">Price over average when the station buys; average over price when it sells (always 1 or more).</param>
/// <param name="Gain">What a load makes over trading at the average.</param>
public sealed record Deal(StoredMarket Market, string Symbol, PriceRow Row, long Price, long Average, double Ratio, long Quantity, long Gain, double? DistanceLy);

public sealed partial class PriceBook
{
    public const int MaxDeals = 200;

    /// <summary>
    /// Prices far off their galactic average, the biggest gain on a load first. Markets without the game's average
    /// (fleet carriers, Spansh answers) are measured against the average the other markets give for the commodity.
    /// </summary>
    public List<Deal> FindDeals(DealQuery q, DateTimeOffset? now = null)
    {
        List<StoredMarket> markets;
        Dictionary<string, (double, double, double)> positions;
        List<string> symbols;
        lock (_lock)
        {
            markets = [.. _markets.Values];
            positions = new(_systems, StringComparer.OrdinalIgnoreCase);
            symbols = [.. _symbols];
        }
        var averages = Averages(markets);
        var oldest = q.MaxAge is { } age ? (now ?? DateTimeOffset.UtcNow) - age : DateTimeOffset.MinValue;
        var ratio = Math.Max(1.0, q.MinRatio);
        var cargo = Math.Max(1, q.Cargo);
        var deals = new List<Deal>();
        foreach (var m in markets)
        {
            if (m.Updated < oldest) continue;
            if (!q.IncludeCarriers && m.IsFleetCarrier) continue;
            if (q.LargePadOnly && m.Pad != 'L') continue;
            double? distance = q.Origin is { } o && positions.TryGetValue(m.System, out var p) ? Distance(o, p) : null;
            if (q.MaxDistanceLy > 0 && q.Origin is not null && (distance is null || distance > q.MaxDistanceLy)) continue;
            foreach (var r in m.Rows)
            {
                var average = r.Mean > 0 ? r.Mean : averages.GetValueOrDefault(r.Commodity);
                if (average <= 0) continue;
                long price, quantity;
                double off;
                if (q.StationBuys)
                {
                    if (r.Sell <= average || r.Demand < q.MinQuantity) continue;
                    (price, quantity, off) = (r.Sell, r.Demand, (double)r.Sell / average);
                }
                else
                {
                    if (!r.CanBuy || r.Buy >= average || r.Stock < q.MinQuantity) continue;
                    (price, quantity, off) = (r.Buy, r.Stock, (double)average / r.Buy);
                }
                if (off < ratio) continue;
                var symbol = r.Commodity < symbols.Count ? symbols[r.Commodity] : "";
                if (symbol.Length == 0) continue;
                var gain = Math.Abs(price - average) * Math.Min(cargo, quantity);
                deals.Add(new Deal(m, symbol, r, price, average, off, quantity, gain, distance));
            }
        }
        return [.. deals.OrderByDescending(d => d.Gain).ThenByDescending(d => d.Ratio).Take(MaxDeals)];
    }

    /// <summary>The galactic average of each commodity, as the markets that give one say (the most common answer).</summary>
    private static Dictionary<short, long> Averages(List<StoredMarket> markets)
    {
        var seen = new Dictionary<short, Dictionary<int, int>>();
        foreach (var m in markets)
            foreach (var r in m.Rows)
            {
                if (r.Mean <= 0) continue;
                if (!seen.TryGetValue(r.Commodity, out var counts)) seen[r.Commodity] = counts = [];
                counts[r.Mean] = counts.GetValueOrDefault(r.Mean) + 1;
            }
        return seen.ToDictionary(kv => kv.Key, kv => (long)kv.Value.MaxBy(c => c.Value).Key);
    }
}
