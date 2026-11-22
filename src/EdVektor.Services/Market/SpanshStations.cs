using System.Globalization;
using System.Text.Json.Nodes;
using EdVektor.Journal;
using EdVektor.Services.Spansh;

namespace EdVektor.Services.Market;

/// <summary>
/// Spansh's stations search, for Economy › Market › Find commodity: stations near a system that sell (or buy) a
/// commodity, with their whole market. The answers go into the <see cref="PriceBook"/>, so they are kept and merged
/// with the EDDN feed and your own markets.
/// </summary>
public sealed class SpanshStations(SpanshPlotter spansh, PriceBook book)
{
    public const int PageSize = 100;

    /// <summary>Asks Spansh and adds what it knows to the book. Returns how many stations it answered with.</summary>
    /// <exception cref="PlotException">Spansh said no, or could not be reached.</exception>
    public async Task<int> SearchAsync(OfferQuery q, string referenceSystem, bool nearestFirst, CancellationToken cancel = default)
    {
        var name = CommodityCatalog.BySymbol(q.Symbol)?.Name ?? throw new PlotException("Unknown commodity.");
        var page = await spansh.SearchAsync(ServiceEndpoints.Spansh.StationSearch, Query(name, q, referenceSystem, nearestFirst), cancel);
        var n = 0;
        foreach (var o in page.Results)
        {
            if (Parse(o, book) is not { } found) continue;
            if (found.Position is { } pos) book.PutSystem(found.Market.System, pos);
            book.Put(found.Market);
            n++;
        }
        return n;
    }

    /// <summary>The search: stations within the radius with stock (or demand) of the commodity, best price or nearest first.</summary>
    public static JsonObject Query(string commodityName, OfferQuery q, string referenceSystem, bool nearestFirst)
    {
        var range = new JsonObject
        {
            ["value"] = new JsonArray(Math.Max(1, q.MinQuantity).ToString(CultureInfo.InvariantCulture), "999999999"),
            ["comparison"] = "<=>",
        };
        var market = new JsonObject { ["name"] = commodityName, [q.Buying ? "supply" : "demand"] = range };
        var filters = new JsonObject { ["market"] = new JsonArray(market) };
        if (q.MaxDistanceLy > 0)
            filters["distance"] = new JsonObject { ["min"] = "0", ["max"] = q.MaxDistanceLy.ToString("0.##", CultureInfo.InvariantCulture) };
        if (q.LargePadOnly) filters["has_large_pad"] = new JsonObject { ["value"] = true };
        var sort = nearestFirst
            ? new JsonObject { ["distance"] = new JsonObject { ["direction"] = "asc" } }
            : new JsonObject
            {
                [q.Buying ? "market_buy_price" : "market_sell_price"] =
                    new JsonArray(new JsonObject { ["name"] = commodityName, ["direction"] = q.Buying ? "asc" : "desc" }),
            };
        return new JsonObject
        {
            ["filters"] = filters,
            ["sort"] = new JsonArray(sort),
            ["size"] = PageSize,
            ["page"] = 0,
            ["reference_system"] = referenceSystem,
        };
    }

    /// <summary>One station of Spansh's answer; null without a market id, a name or a market.</summary>
    public static (StoredMarket Market, (double X, double Y, double Z)? Position)? Parse(JsonObject o, PriceBook book)
    {
        if (Long(o["market_id"]) is not { } id || Str(o["name"]) is not { Length: > 0 } name || Str(o["system_name"]) is not { } system) return null;
        if (o["market"] is not JsonArray list || list.Count == 0) return null;
        var updated = Time(Str(o["market_updated_at"])) ?? Time(Str(o["updated_at"])) ?? DateTimeOffset.MinValue;
        var rows = book.Rows(list.OfType<JsonObject>()
            .Select(c => (Symbol: Str(c["commodity"]) is { } n ? CommodityCatalog.ByName(n)?.Symbol ?? Commodity.Symbol(n.Replace(" ", "")) : null, c))
            .Where(x => x.Symbol is { Length: > 0 })
            .Select(x => (x.Symbol!, Long(x.c["buy_price"]) ?? 0, Long(x.c["sell_price"]) ?? 0, 0L,
                Long(x.c["supply"]) ?? 0, Long(x.c["demand"]) ?? 0, 0, 0)));
        char? pad = Bool(o["has_large_pad"]) == true || Long(o["large_pads"]) > 0 ? 'L'
            : Long(o["medium_pads"]) > 0 ? 'M'
            : Long(o["small_pads"]) > 0 ? 'S'
            : Bool(o["has_large_pad"]) == false ? 'M' : null;
        (double, double, double)? pos = Num(o["system_x"]) is { } x && Num(o["system_y"]) is { } y && Num(o["system_z"]) is { } z ? (x, y, z) : null;
        var type = Str(o["type"]);
        if (type is not null && type.Contains("Carrier", StringComparison.OrdinalIgnoreCase) && !type.Contains("Stronghold", StringComparison.OrdinalIgnoreCase))
            type = "FleetCarrier";
        return (new StoredMarket(id, name, system, type, pad, Num(o["distance_to_arrival"]), PriceSource.Spansh, updated, rows), pos);
    }

    /// <summary>Spansh writes "2026-11-22 10:00:00+00" or ISO 8601.</summary>
    internal static DateTimeOffset? Time(string? s) =>
        s is { Length: > 0 } && DateTimeOffset.TryParse(s.EndsWith("+00", StringComparison.Ordinal) ? s + ":00" : s,
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : null;

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static double? Num(JsonNode? n) => n is JsonValue v
        ? v.TryGetValue<double>(out var d) ? d : v.TryGetValue<long>(out var l) ? l : v.TryGetValue<int>(out var i) ? i : null
        : null;
    private static bool? Bool(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
    private static long? Long(JsonNode? n) => n is JsonValue v
        ? v.TryGetValue<long>(out var l) ? l : v.TryGetValue<int>(out var i) ? i : v.TryGetValue<double>(out var d) ? (long)Math.Round(d) : null
        : null;
}
