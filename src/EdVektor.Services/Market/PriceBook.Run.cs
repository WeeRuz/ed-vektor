namespace EdVektor.Services.Market;

/// <summary>An order the commander pinned: buy <paramref name="Symbol"/> at the market, or sell it there.</summary>
/// <param name="SellHere">True: the station buys it (you sell there). False: the station sells it (you buy there).</param>
public sealed record RunOrder(long MarketId, string Symbol, bool SellHere);

/// <summary>What the run planner works with (<see cref="PriceBook.PlanRun"/>).</summary>
/// <param name="Hold">What is aboard now (symbol, tonnes).</param>
/// <param name="SearchLy">How far from a pinned order to look for the seller or buyer it lacks.</param>
/// <param name="Cheapest">Found sellers by price; otherwise the nearest one that still leaves a profit.</param>
/// <param name="UseHold">Sell what is aboard first, before buying more of it.</param>
/// <param name="StartMarket">The station the run begins at (docked or home): a load bought further on that sells there
/// is sold when the run comes back to it, at the end, so the run still starts there.</param>
public sealed record RunQuery(
    IReadOnlyList<RunOrder> Orders, (double X, double Y, double Z)? Origin, long Cargo,
    IReadOnlyList<(string Symbol, long Tonnes)>? Hold = null, double SearchLy = 50, bool Cheapest = false, bool UseHold = true,
    bool IncludeCarriers = false, bool LargePadOnly = false, TimeSpan? MaxAge = null, long? StartMarket = null);

/// <summary>Buy or sell one commodity at a stop.</summary>
/// <param name="Pinned">One of your pinned orders; false when the planner found it.</param>
public sealed record RunAction(string Symbol, long Tonnes, long Price, bool Pinned)
{
    public long Total => Tonnes * Price;
}

/// <summary>A station on the run, in order.</summary>
/// <param name="LegLy">From the last stop (from you for the first); null when a position is not known.</param>
public sealed record RunStop(StoredMarket Market, IReadOnlyList<RunAction> Sells, IReadOnlyList<RunAction> Buys, double? LegLy);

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
    /// <summary>Up to this many stops every order is tried; more are put in order nearest first.</summary>
    public const int MaxExactStops = 8;

    /// <summary>Stands for the second visit to the run's start station, always the last stop.</summary>
    private const long BackAtStart = -2;

    /// <summary>
    /// Plans a run from pinned orders. A pinned purchase without a pinned sale of the same commodity gets the best
    /// buyer near it; a pinned sale without a purchase gets a seller near it (or what is aboard). The stops are put in
    /// the shortest order that buys each commodity before selling it and keeps the load within the hold.
    /// </summary>
    public RunPlan PlanRun(RunQuery q, DateTimeOffset? now = null)
    {
        if (q.Orders.Count == 0) return RunPlan.Empty;
        var notes = new List<string>();
        var cargo = Math.Max(1, q.Cargo);
        var hold = (q.Hold ?? []).Where(h => h.Tonnes > 0).GroupBy(h => Journal.Commodity.Symbol(h.Symbol))
            .ToDictionary(g => g.Key, g => g.Sum(h => h.Tonnes));

        // The pinned orders, as the book knows them now.
        var stations = new Dictionary<long, StoredMarket>();
        var wants = new List<(long Market, string Symbol, bool Sell, bool Pinned)>();
        foreach (var o in q.Orders.DistinctBy(o => (o.MarketId, Journal.Commodity.Symbol(o.Symbol), o.SellHere)))
        {
            var symbol = Journal.Commodity.Symbol(o.Symbol);
            var name = Journal.CommodityCatalog.NameOf(symbol);
            if (Get(o.MarketId) is not { } m)
            {
                notes.Add($"The market for {name} is no longer known; that pin was left out.");
                continue;
            }
            var row = Known(symbol) is { } i ? m.Row(i) : null;
            if (o.SellHere ? row is not { CanSell: true, Demand: > 0 } : row is not { CanBuy: true })
            {
                notes.Add(o.SellHere
                    ? $"{m.Station} no longer buys {name} (prices {Age(m.Updated, now)}); that pin was left out."
                    : $"{m.Station} has no {name} for sale any more (prices {Age(m.Updated, now)}); that pin was left out.");
                continue;
            }
            stations[m.MarketId] = m;
            wants.Add((m.MarketId, symbol, o.SellHere, true));
        }

        // Fill in what each commodity lacks: a buyer for a purchase, a seller (or the hold) for a sale.
        foreach (var g in wants.GroupBy(w => w.Symbol).ToList())
        {
            var symbol = g.Key;
            var name = Journal.CommodityCatalog.NameOf(symbol);
            var buys = g.Where(w => !w.Sell).ToList();
            var sells = g.Where(w => w.Sell).ToList();
            if (buys.Count > 0 && sells.Count == 0)
            {
                var at = stations[buys[0].Market];
                var price = buys.Min(b => stations[b.Market].Row(Known(symbol)!.Value)!.Value.Buy);
                var best = Find(new OfferQuery(symbol, false, PositionOf(at.System), q.SearchLy, 1, q.LargePadOnly, q.IncludeCarriers, q.MaxAge), now)
                    .FirstOrDefault(o => o.Row.Sell > price && buys.All(b => b.Market != o.Market.MarketId));
                if (best is null) notes.Add($"No market within {q.SearchLy:0.#} ly of {at.Station} pays more than {price:#,0} CR for {name}.");
                else
                {
                    stations[best.Market.MarketId] = best.Market;
                    wants.Add((best.Market.MarketId, symbol, true, false));
                }
            }
            else if (sells.Count > 0 && buys.Count == 0)
            {
                if (q.UseHold && hold.GetValueOrDefault(symbol) > 0) continue;
                var at = stations[sells[0].Market];
                var price = sells.Max(s => stations[s.Market].Row(Known(symbol)!.Value)!.Value.Sell);
                var near = PositionOf(at.System);
                var offers = Find(new OfferQuery(symbol, true, near, q.SearchLy, 1, q.LargePadOnly, q.IncludeCarriers, q.MaxAge), now)
                    .Where(o => o.Row.Buy < price && sells.All(s => s.Market != o.Market.MarketId)).ToList();
                var best = q.Cheapest ? offers.FirstOrDefault() : offers.OrderBy(o => o.DistanceLy ?? double.MaxValue).FirstOrDefault();
                if (best is null) notes.Add($"No market within {q.SearchLy:0.#} ly of {at.Station} sells {name} for less than {price:#,0} CR.");
                else
                {
                    stations[best.Market.MarketId] = best.Market;
                    wants.Add((best.Market.MarketId, symbol, false, false));
                }
            }
        }
        // A sale with nothing to buy and nothing aboard can't be made.
        foreach (var s in wants.Where(w => w.Sell).ToList())
            if (!wants.Any(w => !w.Sell && w.Symbol == s.Symbol) && !(q.UseHold && hold.GetValueOrDefault(s.Symbol) > 0))
                wants.Remove(s);
        // So is a purchase without a buyer.
        foreach (var b in wants.Where(w => !w.Sell).ToList())
            if (!wants.Any(w => w.Sell && w.Symbol == b.Symbol))
                wants.Remove(b);
        // Back at the start: a load bought further on that sells at the start station is sold on a last visit there,
        // so the run never has to fly elsewhere first.
        if (q.StartMarket is { } sm && stations.ContainsKey(sm))
        {
            var moved = false;
            for (var i = 0; i < wants.Count; i++)
            {
                var w = wants[i];
                if (w.Market != sm || !w.Sell || (q.UseHold && hold.GetValueOrDefault(w.Symbol) > 0)
                    || wants.Any(b => !b.Sell && b.Symbol == w.Symbol && b.Market == sm)) continue;
                wants[i] = w with { Market = BackAtStart };
                moved = true;
            }
            if (moved) stations[BackAtStart] = stations[sm];
        }
        var ids = wants.Select(w => w.Market).Distinct().ToList();
        if (ids.Count == 0) return new RunPlan([], notes);

        // The shortest order that buys before it sells.
        var pos = ids.ToDictionary(id => id, id => PositionOf(stations[id].System));
        double Leg((double, double, double)? a, (double, double, double)? b) => a is { } x && b is { } y ? Distance(x, y) : 0;
        // loose: a stop that buys something also fits when some of its sales can't be made (those are skipped).
        bool Fits(IReadOnlyList<long> order, bool loose = false)
        {
            if (order.Take(order.Count - 1).Contains(BackAtStart)) return false;
            // The run begins at its start station when it stops there.
            if (q.StartMarket is { } first && order.Skip(1).Contains(first)) return false;
            for (var i = 0; i < order.Count; i++)
            {
                if (loose && wants.Any(w => w.Market == order[i] && !w.Sell)) continue;
                foreach (var w in wants.Where(w => w.Market == order[i] && w.Sell))
                    if (!(q.UseHold && hold.GetValueOrDefault(w.Symbol) > 0)
                        && !wants.Any(b => !b.Sell && b.Symbol == w.Symbol && order.Take(i).Contains(b.Market)))
                        return false;
            }
            return true;
        }
        double Length(IReadOnlyList<long> order)
        {
            var d = 0.0;
            var at = q.Origin;
            foreach (var id in order) { d += Leg(at, pos[id]); at = pos[id] ?? at; }
            return d;
        }
        List<long>? route = null;
        if (ids.Count <= MaxExactStops)
        {
            // The run that earns the most among those at most a quarter longer than the shortest (selling first can
            // free the hold for more), then the shorter.
            var allowed = Permutations(ids).Where(o => Fits(o)).Select(o => (Order: o, Length: Length(o))).ToList();
            if (allowed.Count > 0)
            {
                var shortest = allowed.Min(o => o.Length);
                var pick = allowed.Where(o => o.Length <= shortest * 1.25 + 1e-6)
                    .Select(o => (o.Order, o.Length, Earns: Earns(o.Order)))
                    .OrderByDescending(o => o.Earns).ThenBy(o => o.Length).First();
                route = [.. pick.Order];
            }
        }
        if (route is null)
        {
            // Nearest next stop that is allowed; what can't be fitted in is left out with a note.
            var loose = ids.Count <= MaxExactStops;
            route = [];
            var left = new List<long>(ids);
            var at = q.Origin;
            while (left.Count > 0)
            {
                var next = left.Where(id => (id != BackAtStart || left.Count == 1) && Fits([.. route, id], loose)).OrderBy(id => id == q.StartMarket ? 0 : 1).ThenBy(id => Leg(at, pos[id])).FirstOrDefault(long.MinValue);
                if (next == long.MinValue) break;
                route.Add(next);
                left.Remove(next);
                at = pos[next] ?? at;
            }
            if (left.Count > 0 || loose)
                notes.Add($"Not all orders fit in one run{(left.Count > 0 ? $" ({string.Join(", ", left.Select(id => stations[id].Station).Distinct())} left out)" : "")}: a station would have to be visited twice. Remove an order in the planner.");
        }
        if (route is null || route.Count == 0) return new RunPlan([], notes);
        return new RunPlan(Simulate(route), notes);

        long Earns(IReadOnlyList<long> order) => Simulate(order).Sum(s => s.Sells.Sum(a => a.Total) - s.Buys.Sum(a => a.Total));

        // Flies the run: at each stop sell first, then buy as much as the hold, the stock and the buyers ahead take.
        List<RunStop> Simulate(IReadOnlyList<long> order)
        {
            var aboard = new Dictionary<string, long>(hold);
            var stops = new List<RunStop>();
            var at = q.Origin;
            for (var i = 0; i < order.Count; i++)
            {
                var m = stations[order[i]];
                var sells = new List<RunAction>();
                foreach (var w in wants.Where(w => w.Market == order[i] && w.Sell))
                {
                    var row = m.Row(Known(w.Symbol)!.Value)!.Value;
                    var t = Math.Min(aboard.GetValueOrDefault(w.Symbol), row.Demand);
                    if (t <= 0) continue;
                    aboard[w.Symbol] -= t;
                    sells.Add(new RunAction(w.Symbol, t, row.Sell, w.Pinned));
                }
                var buys = new List<RunAction>();
                foreach (var w in wants.Where(w => w.Market == order[i] && !w.Sell))
                {
                    var row = m.Row(Known(w.Symbol)!.Value)!.Value;
                    // Only what the buyers still ahead take.
                    var demand = order.Skip(i + 1).Sum(id => wants.Any(x => x.Market == id && x.Sell && x.Symbol == w.Symbol)
                        ? stations[id].Row(Known(w.Symbol)!.Value)!.Value.Demand : 0L) - aboard.GetValueOrDefault(w.Symbol);
                    var free = cargo - aboard.Values.Sum();
                    var t = Math.Min(Math.Min(free, row.Stock), demand);
                    if (t <= 0) continue;
                    aboard[w.Symbol] = aboard.GetValueOrDefault(w.Symbol) + t;
                    buys.Add(new RunAction(w.Symbol, t, row.Buy, w.Pinned));
                }
                double? leg = at is { } a && PositionOf(m.System) is { } b ? Distance(a, b) : null;
                stops.Add(new RunStop(m, sells, buys, leg));
                at = PositionOf(m.System) ?? at;
            }
            return stops;
        }
    }

    private static string Age(DateTimeOffset updated, DateTimeOffset? now)
    {
        var d = (now ?? DateTimeOffset.UtcNow) - updated;
        return d < TimeSpan.FromHours(1) ? $"{(int)d.TotalMinutes} min old" : d < TimeSpan.FromDays(1) ? $"{(int)d.TotalHours} h old" : $"{(int)d.TotalDays} days old";
    }

    private static IEnumerable<long[]> Permutations(IReadOnlyList<long> items)
    {
        var a = items.ToArray();
        var c = new int[a.Length];
        yield return [.. a];
        var i = 0;
        while (i < a.Length)
        {
            if (c[i] < i)
            {
                if (i % 2 == 0) (a[0], a[i]) = (a[i], a[0]);
                else (a[c[i]], a[i]) = (a[i], a[c[i]]);
                yield return [.. a];
                c[i]++;
                i = 0;
            }
            else
            {
                c[i] = 0;
                i++;
            }
        }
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
