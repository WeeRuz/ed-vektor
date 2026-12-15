namespace EdVektor.Services.Market;

/// <summary>An order the commander pinned: buy <paramref name="Symbol"/> at the market, or sell it there.</summary>
/// <param name="SellHere">True: the station buys it (you sell there). False: the station sells it (you buy there).</param>
public sealed record RunOrder(long MarketId, string Symbol, bool SellHere);

/// <summary>What the run planner works with (<see cref="PriceBook.PlanRun"/>).</summary>
/// <param name="Orders">In the order they are flown: orders in a row at the same market are one stop, and a market
/// may come again later.</param>
/// <param name="Hold">What is aboard now (symbol, tonnes).</param>
/// <param name="SearchLy">How far from a pinned order to look for the seller or buyer it lacks.</param>
/// <param name="Cheapest">Found sellers by price; otherwise the nearest one that still leaves a profit.</param>
/// <param name="UseHold">Sell what is aboard first, before buying more of it.</param>
public sealed record RunQuery(
    IReadOnlyList<RunOrder> Orders, (double X, double Y, double Z)? Origin, long Cargo,
    IReadOnlyList<(string Symbol, long Tonnes)>? Hold = null, double SearchLy = 50, bool Cheapest = false, bool UseHold = true,
    bool IncludeCarriers = false, bool LargePadOnly = false, TimeSpan? MaxAge = null);

/// <summary>Buy or sell one commodity at a stop.</summary>
/// <param name="Pinned">One of your pinned orders; false when the planner found it.</param>
public sealed record RunAction(string Symbol, long Tonnes, long Price, bool Pinned)
{
    public long Total => Tonnes * Price;
}

/// <summary>A station on the run, in order.</summary>
/// <param name="LegLy">From the last stop (from you for the first); null when a position is not known.</param>
/// <param name="Next">Where in <see cref="RunQuery.Orders"/> an order flown right after this stop goes (-1: at the end).</param>
public sealed record RunStop(StoredMarket Market, IReadOnlyList<RunAction> Sells, IReadOnlyList<RunAction> Buys, double? LegLy, int Next = -1);

/// <summary>The run: the stops in order, and notes on what could not be planned.</summary>
public sealed record RunPlan(IReadOnlyList<RunStop> Stops, IReadOnlyList<string> Notes)
{
    public static readonly RunPlan Empty = new([], []);

    /// <summary>What the sales bring in, less what the purchases cost.</summary>
    public long Profit => Stops.Sum(s => s.Sells.Sum(a => a.Total) - s.Buys.Sum(a => a.Total));

    public double DistanceLy => Stops.Sum(s => s.LegLy ?? 0);
}

public sealed partial class PriceBook
{
    /// <summary>
    /// Plans a run from pinned orders, flown in their order. A pinned purchase without a pinned sale of the same
    /// commodity gets the best buyer near it, as a stop right after it (or the next stop when that market is it); a
    /// pinned sale without a purchase gets a seller near it right before it (or what is aboard). At each stop sales
    /// come first, then purchases within the hold and what the buyers ahead take.
    /// </summary>
    public RunPlan PlanRun(RunQuery q, DateTimeOffset? now = null)
    {
        if (q.Orders.Count == 0) return RunPlan.Empty;
        var notes = new List<string>();
        var cargo = Math.Max(1, q.Cargo);
        var hold = (q.Hold ?? []).Where(h => h.Tonnes > 0).GroupBy(h => Journal.Commodity.Symbol(h.Symbol))
            .ToDictionary(g => g.Key, g => g.Sum(h => h.Tonnes));

        // The stops: orders in a row at the same market are one; Key orders them (found stops go in between).
        var stops = new List<(double Key, StoredMarket Market, int Next)>();
        var wants = new List<(int Stop, string Symbol, bool Sell, bool Pinned)>();
        for (var i = 0; i < q.Orders.Count; i++)
        {
            var o = q.Orders[i];
            var symbol = Journal.Commodity.Symbol(o.Symbol);
            var name = Journal.CommodityCatalog.NameOf(symbol);
            if (Get(o.MarketId) is not { } m)
            {
                notes.Add($"The market for {name} is no longer known; that pin was left out.");
                continue;
            }
            var row = Known(symbol) is { } k ? m.Row(k) : null;
            if (o.SellHere ? row is not { CanSell: true, Demand: > 0 } : row is not { CanBuy: true })
            {
                notes.Add(o.SellHere
                    ? $"{m.Station} no longer buys {name} (prices {Age(m.Updated, now)}); that pin was left out."
                    : $"{m.Station} has no {name} for sale any more (prices {Age(m.Updated, now)}); that pin was left out.");
                continue;
            }
            if (stops.Count == 0 || stops[^1].Market.MarketId != m.MarketId) stops.Add((stops.Count, m, i + 1));
            else stops[^1] = stops[^1] with { Next = i + 1 };
            var at = stops.Count - 1;
            if (!wants.Contains((at, symbol, o.SellHere, true))) wants.Add((at, symbol, o.SellHere, true));
        }

        // Fill in what each commodity lacks: a buyer after a purchase, a seller (or the hold) before a sale.
        var pinned = stops.Count;
        foreach (var g in wants.GroupBy(w => w.Symbol).ToList())
        {
            var symbol = g.Key;
            var name = Journal.CommodityCatalog.NameOf(symbol);
            var buys = g.Where(w => !w.Sell).ToList();
            var sells = g.Where(w => w.Sell).ToList();
            if (buys.Count > 0 && sells.Count == 0)
            {
                var last = buys.Max(b => b.Stop);
                var at = stops[last].Market;
                var price = buys.Min(b => stops[b.Stop].Market.Row(Known(symbol)!.Value)!.Value.Buy);
                var best = Find(new OfferQuery(symbol, false, PositionOf(at.System), q.SearchLy, 1, q.LargePadOnly, q.IncludeCarriers, q.MaxAge), now)
                    .FirstOrDefault(o => o.Row.Sell > price && o.Market.MarketId != at.MarketId);
                if (best is null) notes.Add($"No market within {q.SearchLy:0.#} ly of {at.Station} pays more than {price:#,0} CR for {name}.");
                else wants.Add((Stop(best.Market, last, true), symbol, true, false));
            }
            else if (sells.Count > 0 && buys.Count == 0)
            {
                if (q.UseHold && hold.GetValueOrDefault(symbol) > 0) continue;
                var first = sells.Min(w => w.Stop);
                var at = stops[first].Market;
                var price = sells.Max(w => stops[w.Stop].Market.Row(Known(symbol)!.Value)!.Value.Sell);
                var offers = Find(new OfferQuery(symbol, true, PositionOf(at.System), q.SearchLy, 1, q.LargePadOnly, q.IncludeCarriers, q.MaxAge), now)
                    .Where(o => o.Row.Buy < price && o.Market.MarketId != at.MarketId).ToList();
                var best = q.Cheapest ? offers.FirstOrDefault() : offers.OrderBy(o => o.DistanceLy ?? double.MaxValue).FirstOrDefault();
                if (best is null) notes.Add($"No market within {q.SearchLy:0.#} ly of {at.Station} sells {name} for less than {price:#,0} CR.");
                else wants.Add((Stop(best.Market, first, false), symbol, false, false));
            }
        }

        // A found market goes right after (or before) the pinned stop it serves, or is that next (or last) stop.
        int Stop(StoredMarket m, int pinnedStop, bool after)
        {
            var near = after ? pinnedStop + 1 : pinnedStop - 1;
            if (near >= 0 && near < pinned && stops[near].Market.MarketId == m.MarketId) return near;
            var key = pinnedStop + (after ? 0.5 : -0.5);
            for (var i = pinned; i < stops.Count; i++)
                if (stops[i].Key == key && stops[i].Market.MarketId == m.MarketId) return i;
            stops.Add((key, m, after ? stops[pinnedStop].Next : (pinnedStop > 0 ? stops[pinnedStop - 1].Next : 0)));
            return stops.Count - 1;
        }

        var order = Enumerable.Range(0, stops.Count).OrderBy(i => stops[i].Key).ToList();
        var run = Simulate(order);
        // Sales with nothing bought before them (and nothing aboard) are left out with a note.
        foreach (var w in wants.Where(w => w.Sell && w.Pinned).DistinctBy(w => w.Symbol))
            if (!(q.UseHold && hold.GetValueOrDefault(w.Symbol) > 0)
                && !wants.Any(b => !b.Sell && b.Symbol == w.Symbol && order.IndexOf(b.Stop) < order.IndexOf(w.Stop)))
                notes.Add($"{Journal.CommodityCatalog.NameOf(w.Symbol)} is sold at {stops[w.Stop].Market.Station} before it is bought; move the purchase up.");
        return new RunPlan(run, notes);

        // Flies the run: at each stop sell first, then buy as much as the hold, the stock and the buyers ahead take.
        List<RunStop> Simulate(IReadOnlyList<int> order)
        {
            var aboard = new Dictionary<string, long>(hold);
            var done = new List<RunStop>();
            var at = q.Origin;
            for (var i = 0; i < order.Count; i++)
            {
                var (_, m, next) = stops[order[i]];
                var sells = new List<RunAction>();
                foreach (var w in wants.Where(w => w.Stop == order[i] && w.Sell))
                {
                    var row = m.Row(Known(w.Symbol)!.Value)!.Value;
                    var t = Math.Min(aboard.GetValueOrDefault(w.Symbol), row.Demand);
                    if (t <= 0) continue;
                    aboard[w.Symbol] -= t;
                    sells.Add(new RunAction(w.Symbol, t, row.Sell, w.Pinned));
                }
                var buys = new List<RunAction>();
                foreach (var w in wants.Where(w => w.Stop == order[i] && !w.Sell))
                {
                    var row = m.Row(Known(w.Symbol)!.Value)!.Value;
                    // Only what the buyers still ahead take.
                    var demand = order.Skip(i + 1).Sum(id => wants.Any(x => x.Stop == id && x.Sell && x.Symbol == w.Symbol)
                        ? stops[id].Market.Row(Known(w.Symbol)!.Value)!.Value.Demand : 0L) - aboard.GetValueOrDefault(w.Symbol);
                    var free = cargo - aboard.Values.Sum();
                    var t = Math.Min(Math.Min(free, row.Stock), demand);
                    if (t <= 0) continue;
                    aboard[w.Symbol] = aboard.GetValueOrDefault(w.Symbol) + t;
                    buys.Add(new RunAction(w.Symbol, t, row.Buy, w.Pinned));
                }
                if (sells.Count == 0 && buys.Count == 0) continue;
                double? leg = at is { } a && PositionOf(m.System) is { } b ? Distance(a, b) : null;
                done.Add(new RunStop(m, sells, buys, leg, next));
                at = PositionOf(m.System) ?? at;
            }
            return done;
        }
    }

    private static string Age(DateTimeOffset updated, DateTimeOffset? now)
    {
        var d = (now ?? DateTimeOffset.UtcNow) - updated;
        return d < TimeSpan.FromHours(1) ? $"{(int)d.TotalMinutes} min old" : d < TimeSpan.FromDays(1) ? $"{(int)d.TotalHours} h old" : $"{(int)d.TotalDays} days old";
    }
}

/// <summary>What to look for after a stop of a run (<see cref="PriceBook.FollowUps"/>).</summary>
/// <param name="From">The stop: loads bought here.</param>
/// <param name="Home">Where the run began: loads that sell there (or near it) bring you back with a profit; null for none.</param>
/// <param name="MaxHopLy">How far from the stop a buyer, or a market to buy the load home at, may be (0: no limit).</param>
/// <param name="NearHomeLy">How far from where the run began a buyer still counts as "near home".</param>
public sealed record FollowUpQuery(
    long From, long? Home, long Cargo, double MaxHopLy = 30, bool LargePadOnly = false, bool IncludeCarriers = false,
    TimeSpan? MaxAge = null, int Limit = 4, double NearHomeLy = 20);

/// <summary>How a load gets you home.</summary>
public enum HomeWay
{
    /// <summary>Bought at the stop, sold where the run began.</summary>
    Home,
    /// <summary>Bought at the stop, sold at a market near where the run began.</summary>
    NearHome,
    /// <summary>Bought at a market near the stop (one more stop), sold where the run began.</summary>
    Via,
}

/// <summary>A load that ends the run at (or near) where it began.</summary>
/// <param name="HomeLy">From the buyer to where the run began (0 when it is that market); null when not known.</param>
public sealed record HomeDeal(TradeHop Hop, HomeWay Way, double? HomeLy);

/// <summary>Loads to buy at a stop: the best onward, and the best back to (or near) where the run began.</summary>
public sealed record FollowUps(IReadOnlyList<TradeHop> Onward, IReadOnlyList<HomeDeal> Home)
{
    public static readonly FollowUps None = new([], []);
}

public sealed partial class PriceBook
{
    /// <summary>
    /// Follow-up deals for a stop: what it sells that another market near it pays more for (one per commodity, best
    /// load first), and the best ways back where the run began: a load from here that sells there, a load from here that
    /// sells near there, or a load bought at a market near here that sells there.
    /// </summary>
    public FollowUps FollowUps(FollowUpQuery q, DateTimeOffset? now = null)
    {
        if (Get(q.From) is not { } from || q.Cargo <= 0) return Market.FollowUps.None;
        var at = PositionOf(from.System);
        var home = q.Home is { } h && h != q.From ? Get(h) : null;
        var homeAt = home is null ? null : PositionOf(home.System);
        var oldest = q.MaxAge is { } age ? (now ?? DateTimeOffset.UtcNow) - age : DateTimeOffset.MinValue;
        var onward = new List<TradeHop>();
        var back = new List<HomeDeal>();
        foreach (var row in from.Rows.Where(r => r.CanBuy))
        {
            var symbol = SymbolOf(row.Commodity);
            if (symbol.Length == 0) continue;
            var best = Find(new OfferQuery(symbol, false, at, q.MaxHopLy, 1, q.LargePadOnly, q.IncludeCarriers, q.MaxAge), now)
                .FirstOrDefault(o => o.Market.MarketId != from.MarketId && o.Market.MarketId != home?.MarketId && o.Row.Sell > row.Buy);
            if (best is not null) onward.Add(Hop(from, best.Market, symbol, row, best.Row));
            if (home is null) continue;
            if (home.Updated >= oldest && home.Row(row.Commodity) is { CanSell: true, Demand: > 0 } hr && hr.Sell > row.Buy)
                back.Add(new HomeDeal(Hop(from, home, symbol, row, hr), HomeWay.Home, 0));
            // Sold near home.
            else if (homeAt is not null)
            {
                var near = Find(new OfferQuery(symbol, false, homeAt, q.NearHomeLy, 1, q.LargePadOnly, q.IncludeCarriers, q.MaxAge), now)
                    .FirstOrDefault(o => o.Market.MarketId != from.MarketId && o.Market.MarketId != home.MarketId && o.Row.Sell > row.Buy);
                if (near is not null) back.Add(new HomeDeal(Hop(from, near.Market, symbol, row, near.Row), HomeWay.NearHome, near.DistanceLy));
            }
        }
        // Bought at a market near the stop, sold at home.
        if (home is not null && home.Updated >= oldest)
            foreach (var hr in home.Rows.Where(r => r.CanSell && r.Demand > 0))
            {
                var symbol = SymbolOf(hr.Commodity);
                if (symbol.Length == 0 || from.Row(hr.Commodity) is { CanBuy: true }) continue;
                var seller = Find(new OfferQuery(symbol, true, at, q.MaxHopLy, 1, q.LargePadOnly, q.IncludeCarriers, q.MaxAge), now)
                    .FirstOrDefault(o => o.Market.MarketId != home.MarketId && o.Row.Buy < hr.Sell);
                if (seller is not null) back.Add(new HomeDeal(Hop(seller.Market, home, symbol, seller.Row, hr, seller.DistanceLy), HomeWay.Via, 0));
            }
        return new FollowUps(
            [.. onward.OrderByDescending(t => t.Profit).ThenBy(t => t.HopLy).Take(q.Limit)],
            // Straight home first when it pays about as well; then the best loads.
            [.. back.OrderByDescending(d => d.Hop.Profit * (d.Way == HomeWay.Home ? 1.15 : 1.0)).Take(q.Limit)]);

        // fromLy: for a load bought one stop on (Via), from the stop to where it is bought.
        TradeHop Hop(StoredMarket a, StoredMarket b, string symbol, PriceRow buy, PriceRow sell, double? fromLy = null)
        {
            var tonnes = Math.Min(q.Cargo, Math.Min(buy.Stock, sell.Demand));
            double hop = PositionOf(a.System) is { } x && PositionOf(b.System) is { } y ? Distance(x, y) : 0;
            return new TradeHop(a, b, symbol, buy.Buy, sell.Sell, tonnes, hop, fromLy);
        }
    }

    /// <summary>
    /// The run with a way home added at the end: the load bought at the last stop and sold where the run began (or
    /// near it), or one more stop to buy a load that sells there. The added lines are "found", not pinned.
    /// </summary>
    public RunPlan CloseLoop(RunPlan plan, HomeDeal deal)
    {
        if (plan.Stops.Count == 0) return plan;
        var stops = plan.Stops.ToList();
        var last = stops[^1];
        var h = deal.Hop;
        var buy = new RunAction(h.Symbol, h.Tonnes, h.Buy, false);
        var sell = new RunAction(h.Symbol, h.Tonnes, h.Sell, false);
        if (deal.Way == HomeWay.Via)
        {
            stops.Add(new RunStop(h.From, [], [buy], LegBetween(last.Market, h.From)));
            stops.Add(new RunStop(h.To, [sell], [], h.HopLy));
        }
        else
        {
            if (h.From.MarketId != last.Market.MarketId) return plan;
            stops[^1] = last with { Buys = [.. last.Buys, buy] };
            stops.Add(new RunStop(h.To, [sell], [], h.HopLy));
        }
        return plan with { Stops = stops };
    }

    private double? LegBetween(StoredMarket a, StoredMarket b) =>
        PositionOf(a.System) is { } x && PositionOf(b.System) is { } y ? Distance(x, y) : null;
}
