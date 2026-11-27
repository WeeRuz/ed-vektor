using EdVektor.Journal;

namespace EdVektor.Services.Market;

/// <summary>What to look for for a construction depot (<see cref="PriceBook.FindSuppliers"/>).</summary>
/// <param name="Origin">The construction site's position; distances are from there.</param>
/// <param name="Hold">A seller needs stock for a full hold, or all that is left when that is less.</param>
public sealed record SupplyQuery(
    IReadOnlyList<DepotResource> Needs, (double X, double Y, double Z)? Origin, double MaxDistanceLy, long Hold,
    bool LargePadOnly, bool IncludeCarriers, TimeSpan? MaxAge)
{
    /// <summary>The offer query for one commodity on the list.</summary>
    public OfferQuery For(DepotResource need) =>
        new(need.Symbol, true, Origin, MaxDistanceLy, Math.Max(1, Math.Min(need.Remaining, Math.Max(1, Hold))), LargePadOnly, IncludeCarriers, MaxAge);
}

/// <summary>The nearest sellers of one commodity the depot needs, nearest first.</summary>
public sealed record Supply(DepotResource Need, IReadOnlyList<Offer> Sellers)
{
    public Offer? Nearest => Sellers.Count > 0 ? Sellers[0] : null;
}

/// <summary>A station that sells several of the commodities on the list.</summary>
/// <param name="Tons">Tonnes of the list it has in stock (no more than is needed of each).</param>
public sealed record SupplyStop(StoredMarket Market, double? DistanceLy, IReadOnlyList<(DepotResource Need, PriceRow Row)> Items, long Tons);

public sealed record SupplyPlan(IReadOnlyList<Supply> Supplies, IReadOnlyList<SupplyStop> Stops);

public sealed partial class PriceBook
{
    /// <summary>Sellers kept per commodity.</summary>
    public const int SellersPerNeed = 5;

    /// <summary>One-stop stations kept.</summary>
    public const int MaxSupplyStops = 8;

    /// <summary>
    /// For each commodity a depot still needs, the nearest stations that sell it with enough stock; and the stations that
    /// sell the most of the list at once (two or more), so one stop fills more of the hold.
    /// </summary>
    public SupplyPlan FindSuppliers(SupplyQuery q, DateTimeOffset? now = null)
    {
        var supplies = new List<Supply>();
        var byMarket = new Dictionary<long, (Offer First, List<(DepotResource Need, PriceRow Row)> Items)>();
        foreach (var need in q.Needs.Where(n => n.Remaining > 0))
        {
            var offers = Find(q.For(need), now).OrderBy(o => o.DistanceLy ?? double.MaxValue).ThenBy(o => o.Row.Buy).ToList();
            foreach (var o in offers)
            {
                if (!byMarket.TryGetValue(o.Market.MarketId, out var m)) byMarket[o.Market.MarketId] = m = (o, []);
                m.Items.Add((need, o.Row));
            }
            supplies.Add(new Supply(need, [.. offers.Take(SellersPerNeed)]));
        }
        var stops = byMarket.Values
            .Where(m => m.Items.Count >= 2)
            .Select(m => new SupplyStop(m.First.Market, m.First.DistanceLy, m.Items, m.Items.Sum(x => Math.Min(x.Need.Remaining, x.Row.Stock))))
            .OrderByDescending(s => s.Items.Count)
            .ThenByDescending(s => s.Tons)
            .ThenBy(s => s.DistanceLy ?? double.MaxValue)
            .Take(MaxSupplyStops)
            .ToList();
        return new SupplyPlan(supplies, stops);
    }
}
