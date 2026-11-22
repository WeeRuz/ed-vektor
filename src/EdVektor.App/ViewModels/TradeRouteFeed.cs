using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Market;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Hands a trade run from Market to Navigation › Current route: one stop per system, each with what to buy and sell
/// there. The game plots each leg, so no plotter is asked.
/// </summary>
public static class TradeRouteFeed
{
    /// <summary>The stops, in order, with the trades at each station; stations in the same system share a stop.</summary>
    public static List<RouteStop> Stops(IEnumerable<(StoredMarket Market, IEnumerable<TradeAction> Trades)> visits, PriceBook book)
    {
        var stops = new List<RouteStop>();
        foreach (var (market, trades) in visits)
        {
            var list = trades.ToList();
            if (stops.Count > 0 && stops[^1].Name.Equals(market.System, StringComparison.OrdinalIgnoreCase))
            {
                stops[^1] = stops[^1] with { Trade = [.. stops[^1].Trade ?? [], .. list] };
                continue;
            }
            stops.Add(new RouteStop(market.System, null, null, book.PositionOf(market.System), null, list));
        }
        return stops;
    }

    public static TradeAction Action(TradeKind kind, string symbol, long tonnes, StoredMarket at, long price) =>
        new(kind, CommodityCatalog.NameOf(symbol), tonnes, at.Station, price);

    /// <summary>Feeds the route to Navigation and opens it. A route starts where you are (Navigation's first row is the origin); a loop starts at its first trade stop.</summary>
    public static void Send(RouteService? routes, Action? show, string source, List<RouteStop> stops, bool loop, TradeTracker? you = null)
    {
        if (routes is null || stops.Count == 0) return;
        // A loop that ends where it began: what is sold on arrival home is done at the first stop.
        if (loop && stops.Count > 2 && stops[^1].Name.Equals(stops[0].Name, StringComparison.OrdinalIgnoreCase))
        {
            stops[0] = stops[0] with { Trade = [.. stops[^1].Trade ?? [], .. stops[0].Trade ?? []] };
            stops.RemoveAt(stops.Count - 1);
        }
        if (!loop && you?.System is { Length: > 0 } here && !stops[0].Name.Equals(here, StringComparison.OrdinalIgnoreCase))
            stops.Insert(0, new RouteStop(here, null, null, you.Position));
        routes.Feed(new PlannedRoute(source, stops, DateTimeOffset.Now, false) { Loop = loop });
        show?.Invoke();
    }
}
