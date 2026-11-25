namespace EdVektor.Services.Market;

/// <summary>What the price book holds (System › Market data).</summary>
/// <param name="Ages">Markets by the age of their prices: under an hour, a day, a week, a month, and older.</param>
public sealed record PriceBookStats(
    int Markets, int Carriers, long Prices, int Stations, int Systems, int Commodities,
    int Own, int Eddn, int Spansh, IReadOnlyList<int> Ages, DateTimeOffset? Newest, DateTimeOffset? Oldest)
{
    public static readonly TimeSpan[] AgeLimits = [TimeSpan.FromHours(1), TimeSpan.FromDays(1), TimeSpan.FromDays(7), TimeSpan.FromDays(31)];
}

/// <summary>Which markets to drop from the book.</summary>
/// <param name="OlderThan">Prices older than this go (null: any age).</param>
/// <param name="CarriersOnly">Only fleet carriers' markets.</param>
public sealed record PriceBookPrune(TimeSpan? OlderThan, bool CarriersOnly = false);

public sealed partial class PriceBook
{
    /// <summary>Counts what the book holds. Walks every market, so call it off the UI thread.</summary>
    public PriceBookStats Stats(DateTimeOffset? now = null)
    {
        var t = now ?? DateTimeOffset.UtcNow;
        List<StoredMarket> markets;
        int stations, systems, commodities;
        lock (_lock)
        {
            markets = [.. _markets.Values];
            stations = _info.Count;
            systems = _systems.Count;
            commodities = _symbols.Count;
        }
        var ages = new int[PriceBookStats.AgeLimits.Length + 1];
        int carriers = 0, own = 0, eddn = 0, spansh = 0;
        long prices = 0;
        DateTimeOffset? newest = null, oldest = null;
        foreach (var m in markets)
        {
            prices += m.Rows.Length;
            if (m.IsFleetCarrier) carriers++;
            switch (m.Source)
            {
                case PriceSource.Own: own++; break;
                case PriceSource.Eddn: eddn++; break;
                default: spansh++; break;
            }
            if (m.Updated == DateTimeOffset.MinValue) ages[^1]++;
            else
            {
                var age = t - m.Updated;
                var i = Array.FindIndex(PriceBookStats.AgeLimits, l => age < l);
                ages[i < 0 ? ^1 : i]++;
                if (newest is null || m.Updated > newest) newest = m.Updated;
                if (oldest is null || m.Updated < oldest) oldest = m.Updated;
            }
        }
        return new PriceBookStats(markets.Count, carriers, prices, stations, systems, commodities, own, eddn, spansh, ages, newest, oldest);
    }

    /// <summary>How many markets <see cref="Prune"/> would drop.</summary>
    public int CountPrune(PriceBookPrune p, DateTimeOffset? now = null)
    {
        lock (_lock) return _markets.Values.Count(m => Drops(m, p, now ?? DateTimeOffset.UtcNow));
    }

    /// <summary>Drops markets from the book; their stations' services and positions stay. Returns how many went.</summary>
    public int Prune(PriceBookPrune p, DateTimeOffset? now = null)
    {
        var t = now ?? DateTimeOffset.UtcNow;
        lock (_lock)
        {
            var drop = _markets.Values.Where(m => Drops(m, p, t)).Select(m => m.MarketId).ToList();
            foreach (var id in drop) _markets.Remove(id);
            if (drop.Count > 0) _dirty = true;
            return drop.Count;
        }
    }

    private static bool Drops(StoredMarket m, PriceBookPrune p, DateTimeOffset now) =>
        (!p.CarriersOnly || m.IsFleetCarrier) && (p.OlderThan is not { } age || now - m.Updated > age);
}
