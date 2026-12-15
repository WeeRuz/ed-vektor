using EdVektor.Journal;

namespace EdVektor.Services.Market;

/// <summary>What trades to look for.</summary>
/// <param name="Origin">Where you are; markets are looked for around it.</param>
/// <param name="AreaLy">Markets within this many light years of you (0: no limit).</param>
/// <param name="MaxHopLy">Longest jump between buying and selling (0: no limit). Both systems' positions must be known.</param>
/// <param name="Cargo">Tonnes the hold takes.</param>
/// <param name="Capital">Credits to spend on one load (0: no limit).</param>
/// <param name="StartMarket">Where the route starts, whatever the filters (null: the nearest market). No route when its prices are not known.</param>
/// <param name="Hops">Stops on the route from here.</param>
/// <param name="NearFirst">Rank by credits for the time it takes (getting there counts), so a close trade that pays
/// less comes before a far one that pays more; otherwise by profit per load.</param>
public sealed record TradeQuery(
    (double X, double Y, double Z)? Origin, double AreaLy, double MaxHopLy, long Cargo, long Capital = 0,
    bool LargePadOnly = false, bool IncludeCarriers = false, TimeSpan? MaxAge = null, long? StartMarket = null, int Hops = 4,
    bool NearFirst = false);

/// <summary>Buy a load at one market and sell it at another.</summary>
/// <param name="FromLy">From you to where you buy; null when not known.</param>
public sealed record TradeHop(StoredMarket From, StoredMarket To, string Symbol, long Buy, long Sell, long Tonnes, double HopLy, double? FromLy)
{
    public long ProfitPerTonne => Sell - Buy;
    public long Profit => ProfitPerTonne * Tonnes;
}

/// <summary>There and back again, with a load each way.</summary>
public sealed record TradeLoop(TradeHop Out, TradeHop Back)
{
    public long Profit => Out.Profit + Back.Profit;
}

/// <summary>The best single trades, the best round trips and a route of trades from where you start.</summary>
/// <param name="TooOld">Markets in the area left out because their prices are older than allowed.</param>
/// <param name="Filtered">Markets in the area left out for their pad or for being carriers.</param>
public sealed record TradePlan(IReadOnlyList<TradeHop> Best, IReadOnlyList<TradeLoop> Loops, IReadOnlyList<TradeHop> Route, int Markets,
    int TooOld = 0, int Filtered = 0);

public sealed partial class PriceBook
{
    public const int MaxTrades = 50;
    public const int MaxLoops = 30;

    /// <summary>Light years one jump is taken to cover when time is guessed (a laden trader).</summary>
    public const double LyPerJump = 15;

    /// <summary>
    /// A rough guess at the minutes a trade takes: docking, trading and undocking at both ends, a minute a jump, and
    /// getting to the seller first. Only used to rank, so close trades come first.
    /// </summary>
    public static double TradeMinutes(double hopLy, double? toSellerLy = 0) =>
        4 + Math.Ceiling(hopLy / LyPerJump) + Math.Ceiling((toSellerLy ?? 0) / LyPerJump);

    /// <summary>Credits a minute for the trade, getting to it included.</summary>
    public static double PerMinute(TradeHop t) => t.Profit / TradeMinutes(t.HopLy, t.FromLy);

    /// <summary>
    /// Trades between the markets around you, from every price the book has (yours, the EDDN feed's, Spansh's). For each
    /// pair of markets the commodity that makes the most on one load counts; a load is limited by the hold, the
    /// seller's stock, the buyer's demand and the credits to spend. The route goes greedily from the start market:
    /// each stop sells the load and buys the best next one.
    /// </summary>
    public TradePlan PlanTrades(TradeQuery q, DateTimeOffset? now = null)
    {
        if (q.Cargo <= 0) return new TradePlan([], [], [], 0);
        List<StoredMarket> all;
        Dictionary<string, (double, double, double)> positions;
        List<string> symbols;
        lock (_lock)
        {
            all = [.. _markets.Values];
            positions = new(_systems, StringComparer.OrdinalIgnoreCase);
            symbols = [.. _symbols];
        }
        var oldest = q.MaxAge is { } age ? (now ?? DateTimeOffset.UtcNow) - age : DateTimeOffset.MinValue;
        var markets = new List<(StoredMarket M, (double, double, double) Pos, double? FromLy)>();
        int tooOld = 0, filtered = 0;
        foreach (var m in all)
        {
            // The start market (where you are docked, or home) is always in, whatever the filters: the route begins there.
            var isStart = m.MarketId == q.StartMarket;
            if (!positions.TryGetValue(m.System, out var p))
            {
                if (isStart && q.Origin is { } here) p = here;
                else continue;
            }
            double? from = q.Origin is { } o ? Distance(o, p) : null;
            if (!isStart && q.AreaLy > 0 && from > q.AreaLy) continue;
            // In the area: say why one is left out when nothing comes of the rest.
            if (!isStart && m.Updated < oldest) { tooOld++; continue; }
            if (!isStart && (!q.IncludeCarriers && m.IsFleetCarrier || q.LargePadOnly && m.Pad != 'L')) { filtered++; continue; }
            markets.Add((m, p, from));
        }

        // Who sells and who buys each commodity.
        var sellers = new Dictionary<short, List<(int Market, PriceRow Row)>>();
        var buyers = new Dictionary<short, List<(int Market, PriceRow Row)>>();
        for (var i = 0; i < markets.Count; i++)
            foreach (var r in markets[i].M.Rows)
            {
                if (r.CanBuy) (sellers.TryGetValue(r.Commodity, out var s) ? s : sellers[r.Commodity] = []).Add((i, r));
                if (r.Sell > 0 && r.Demand > 0) (buyers.TryGetValue(r.Commodity, out var b) ? b : buyers[r.Commodity] = []).Add((i, r));
            }

        // The best load for each pair of markets.
        var best = new Dictionary<(int From, int To), TradeHop>();
        foreach (var (commodity, sell) in sellers)
        {
            if (!buyers.TryGetValue(commodity, out var buy)) continue;
            var symbol = commodity < symbols.Count ? symbols[commodity] : "";
            if (symbol.Length == 0) continue;
            buy.Sort((a, b) => b.Row.Sell.CompareTo(a.Row.Sell));
            foreach (var s in sell)
                foreach (var b in buy)
                {
                    if (b.Row.Sell <= s.Row.Buy) break;
                    if (b.Market == s.Market) continue;
                    var hop = Distance(markets[s.Market].Pos, markets[b.Market].Pos);
                    if (q.MaxHopLy > 0 && hop > q.MaxHopLy) continue;
                    var tonnes = Math.Min(q.Cargo, Math.Min(s.Row.Stock, b.Row.Demand));
                    if (q.Capital > 0) tonnes = Math.Min(tonnes, q.Capital / s.Row.Buy);
                    if (tonnes <= 0) continue;
                    var profit = (long)(b.Row.Sell - s.Row.Buy) * tonnes;
                    if (best.TryGetValue((s.Market, b.Market), out var had) && had.Profit >= profit) continue;
                    best[(s.Market, b.Market)] = new TradeHop(markets[s.Market].M, markets[b.Market].M, symbol, s.Row.Buy, b.Row.Sell,
                        tonnes, hop, markets[s.Market].FromLy);
                }
        }

        var trades = (q.NearFirst ? best.Values.OrderByDescending(PerMinute) : best.Values.OrderByDescending(t => t.Profit))
            .ThenBy(t => t.HopLy)
            .Take(MaxTrades)
            .ToList();

        var loops = new List<TradeLoop>();
        foreach (var ((from, to), hop) in best)
            if (from < to && best.TryGetValue((to, from), out var back))
            {
                // Start the round trip at the end closer to you, so it begins where you are.
                var outFirst = (markets[from].FromLy ?? 0) <= (markets[to].FromLy ?? 0);
                loops.Add(outFirst ? new TradeLoop(hop, back) : new TradeLoop(back, hop));
            }
        loops = [.. (q.NearFirst
                ? loops.OrderByDescending(l => l.Profit / (TradeMinutes(l.Out.HopLy, l.Out.FromLy) + TradeMinutes(l.Back.HopLy)))
                : loops.OrderByDescending(l => l.Profit))
            .ThenBy(l => l.Out.HopLy).Take(MaxLoops)];

        // The route: from the start market, always the best load onwards.
        var byFrom = best.GroupBy(kv => kv.Key.From).ToDictionary(g => g.Key, g => g.Select(kv => (To: kv.Key.To, Hop: kv.Value))
            .OrderByDescending(x => q.NearFirst ? x.Hop.Profit / TradeMinutes(x.Hop.HopLy) : x.Hop.Profit).ToList());
        var route = new List<TradeHop>();
        // With a start market the route begins there or not at all; without one, at the market nearest you.
        var start = q.StartMarket is { } id ? markets.FindIndex(m => m.M.MarketId == id) : -1;
        if (q.StartMarket is null && markets.Count > 0 && q.Origin is not null)
            start = markets.Select((m, i) => (m.FromLy, i)).MinBy(x => x.FromLy ?? double.MaxValue).i;
        var at = start;
        for (var n = 0; n < Math.Max(0, q.Hops) && at >= 0 && byFrom.TryGetValue(at, out var next) && next.Count > 0; n++)
        {
            var step = next[0];
            route.Add(step.Hop);
            at = step.To;
        }
        return new TradePlan(trades, loops, route, markets.Count, tooOld, filtered);
    }
}
