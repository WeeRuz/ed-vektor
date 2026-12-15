using System.Globalization;
using System.Text.Json;

namespace EdVektor.Journal;

/// <summary>One commodity on a station's market, as Market.json lists it.</summary>
/// <param name="Symbol">The game's name for it, lower case without "$" and "_name;" (e.g. "gold"); the same in Cargo and MarketBuy.</param>
/// <param name="Name">Its name in the game's language (e.g. "Gold").</param>
/// <param name="Category">Its category (e.g. "Metals").</param>
/// <param name="BuyPrice">What the station sells it for, per tonne (0: not sold here).</param>
/// <param name="SellPrice">What the station pays for it, per tonne (0: not bought here).</param>
/// <param name="MeanPrice">The galactic average price (0 at fleet carriers and for some rare goods).</param>
/// <param name="Stock">Tonnes for sale.</param>
/// <param name="Demand">Tonnes the station wants.</param>
/// <param name="StockBracket">0 none, 1 low, 2 medium, 3 high.</param>
/// <param name="DemandBracket">0 none, 1 low, 2 medium, 3 high.</param>
public sealed record MarketItem(
    string Symbol,
    string Name,
    string Category,
    long BuyPrice,
    long SellPrice,
    long MeanPrice,
    long Stock,
    long Demand,
    int StockBracket,
    int DemandBracket,
    bool Producer,
    bool Consumer,
    bool Rare)
{
    /// <summary>The station sells it: it has a price and some in stock.</summary>
    public bool CanBuy => BuyPrice > 0 && Stock > 0;

    /// <summary>The station buys it. A price without demand still buys, but pays less as you sell.</summary>
    public bool CanSell => SellPrice > 0;
}

/// <summary>A station's market at one moment (Market.json, written when you open the commodity market).</summary>
public sealed record MarketSnapshot(
    long MarketId,
    string StationName,
    string StationType,
    string StarSystem,
    DateTimeOffset Timestamp,
    IReadOnlyList<MarketItem> Items)
{
    public bool IsFleetCarrier => StationType.Equals("FleetCarrier", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Reads Market.json.</summary>
public static class MarketFile
{
    public const string FileName = "Market.json";

    /// <summary>The market in the journal folder; null when there is none, or it is unreadable or has no items.</summary>
    public static MarketSnapshot? Read(string folder)
    {
        var path = Path.Combine(folder, FileName);
        try
        {
            if (!File.Exists(path)) return null;
            using var fs = JournalFiles.OpenShared(path);
            using var doc = JsonDocument.Parse(fs);
            return Parse(doc.RootElement);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static MarketSnapshot? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return Parse(doc.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static MarketSnapshot? Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (!root.TryGetProperty("Items", out var items) || items.ValueKind != JsonValueKind.Array) return null;
        if (J.Long(root, "MarketID") is not { } id) return null;
        var list = new List<MarketItem>(items.GetArrayLength());
        foreach (var i in items.EnumerateArray())
        {
            if (i.ValueKind != JsonValueKind.Object || J.Str(i, "Name") is not { Length: > 0 } raw) continue;
            var symbol = Commodity.Symbol(raw);
            list.Add(new MarketItem(
                symbol,
                J.Str(i, "Name_Localised") is { Length: > 0 } n ? n : CommodityCatalog.NameOf(symbol),
                J.Str(i, "Category_Localised") is { Length: > 0 } c ? c
                    : CommodityCatalog.CategoryOf(symbol) is { Length: > 0 } cc ? cc
                    : Commodity.Pretty(Commodity.Symbol(J.Str(i, "Category") ?? "").Replace("market_category_", "")),
                J.Long(i, "BuyPrice") ?? 0,
                J.Long(i, "SellPrice") ?? 0,
                J.Long(i, "MeanPrice") ?? 0,
                J.Long(i, "Stock") ?? 0,
                J.Long(i, "Demand") ?? 0,
                (int)(J.Long(i, "StockBracket") ?? 0),
                (int)(J.Long(i, "DemandBracket") ?? 0),
                J.Bool(i, "Producer"),
                J.Bool(i, "Consumer"),
                J.Bool(i, "Rare")));
        }
        return new MarketSnapshot(id, J.Str(root, "StationName") ?? "", J.Str(root, "StationType") ?? "",
            J.Str(root, "StarSystem") ?? "", J.Time(root) ?? DateTimeOffset.MinValue, list);
    }
}

/// <summary>Commodity names as the journal writes them.</summary>
public static class Commodity
{
    /// <summary>"$Gold_Name;" → "gold"; "Gold" → "gold". Market.json, Cargo and MarketBuy all agree on this form.</summary>
    public static string Symbol(string raw)
    {
        var s = raw.Trim();
        if (s.StartsWith('$')) s = s[1..];
        if (s.EndsWith(';')) s = s[..^1];
        if (s.EndsWith("_name", StringComparison.OrdinalIgnoreCase)) s = s[..^5];
        return s.ToLowerInvariant();
    }

    /// <summary>A readable name when the game gave none: "lowgrademinerals" stays as is, "market_x" → "Market x".</summary>
    public static string Pretty(string symbol) =>
        symbol.Length == 0 ? "" : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(symbol.Replace('_', ' '));
}

/// <summary>One commodity in the ship's hold.</summary>
/// <param name="MissionCount">Of <paramref name="Count"/>, tonnes that belong to a mission.</param>
public sealed record CargoItem(string Symbol, string Name, long Count, long Stolen, long MissionCount);

/// <summary>The ship's hold: the Cargo event with an inventory, or Cargo.json.</summary>
public static class CargoFile
{
    public const string FileName = "Cargo.json";

    /// <summary>The ship's hold from Cargo.json; null when it is missing, unreadable, or about the SRV.</summary>
    public static (IReadOnlyList<CargoItem> Items, DateTimeOffset? Timestamp)? Read(string folder)
    {
        var path = Path.Combine(folder, FileName);
        try
        {
            if (!File.Exists(path)) return null;
            using var fs = JournalFiles.OpenShared(path);
            using var doc = JsonDocument.Parse(fs);
            return Parse(doc.RootElement);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>A Cargo event or Cargo.json; null unless it is the ship's and lists the inventory.</summary>
    public static (IReadOnlyList<CargoItem> Items, DateTimeOffset? Timestamp)? Parse(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        if (J.Str(e, "Vessel") is { } vessel && !vessel.Equals("Ship", StringComparison.OrdinalIgnoreCase)) return null;
        if (!e.TryGetProperty("Inventory", out var inv) || inv.ValueKind != JsonValueKind.Array) return null;
        var items = new List<CargoItem>();
        foreach (var i in inv.EnumerateArray())
        {
            if (i.ValueKind != JsonValueKind.Object || J.Str(i, "Name") is not { Length: > 0 } raw) continue;
            var symbol = Commodity.Symbol(raw);
            items.Add(new CargoItem(symbol, J.Str(i, "Name_Localised") is { Length: > 0 } n ? n : CommodityCatalog.NameOf(symbol),
                J.Long(i, "Count") ?? 0, J.Long(i, "Stolen") ?? 0, J.Long(i, "MissionID") is null ? 0 : J.Long(i, "Count") ?? 0));
        }
        // The game lists a commodity once per mission and once for the rest; add them up.
        var merged = items.GroupBy(i => i.Symbol)
            .Select(g => g.First() with { Count = g.Sum(i => i.Count), Stolen = g.Sum(i => i.Stolen), MissionCount = g.Sum(i => i.MissionCount) })
            .ToList();
        return (merged, J.Time(e));
    }
}

/// <summary>What a trade was.</summary>
public enum TradeKind { Buy, Sell }

/// <summary>One purchase or sale at a commodity market.</summary>
/// <param name="Price">Per tonne.</param>
/// <param name="AvgPaid">Sale only: what you paid per tonne on average (the game's own figure; 0 for mined or found goods).</param>
public sealed record Trade(
    DateTimeOffset Timestamp,
    TradeKind Kind,
    string Symbol,
    string Name,
    long Count,
    long Price,
    long Total,
    long AvgPaid,
    string? Station,
    string? System,
    bool Stolen,
    bool BlackMarket)
{
    /// <summary>Sale only: what it made over what you paid (the whole sale for goods you did not pay for).</summary>
    public long Profit => Kind == TradeKind.Sell ? Total - AvgPaid * Count : 0;
}

/// <summary>
/// Follows trading from the journal: where you are docked, the hold, what you paid for it, and every purchase and
/// sale. Fed the whole history, oldest first, then live.
/// </summary>
/// <remarks>Not thread-safe.</remarks>
public sealed class TradeTracker
{
    public static readonly IReadOnlySet<string> Events = new HashSet<string>(StringComparer.Ordinal)
    {
        "LoadGame", "Location", "Docked", "Undocked", "FSDJump", "CarrierJump", "Died",
        "Cargo", "MarketBuy", "MarketSell", "EjectCargo", "Market", "Loadout",
    };

    private readonly Dictionary<string, (long Units, long Cost)> _paid = new(StringComparer.Ordinal);
    private string? _system;

    /// <summary>The system you are in (null until the journal has said).</summary>
    public string? System => _system;

    /// <summary>Where you are (StarPos), null until the journal has said.</summary>
    public (double X, double Y, double Z)? Position { get; private set; }

    /// <summary>Every system the journal gave a position for: for distances to markets.</summary>
    public Dictionary<string, (double X, double Y, double Z)> Positions { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The market you are docked at (null in space).</summary>
    public long? DockedMarketId { get; private set; }
    public string? DockedStation { get; private set; }
    public string? DockedSystem { get; private set; }

    /// <summary>The ship's hold; null until the journal has listed it.</summary>
    public IReadOnlyList<CargoItem>? Hold { get; private set; }
    public DateTimeOffset? HoldTime { get; private set; }

    /// <summary>How many tonnes the ship's hold takes (from Loadout); null until the journal has said.</summary>
    public long? CargoCapacity { get; private set; }

    /// <summary>The ship you fly (its symbol, lower case, from Loadout); null until the journal has said.</summary>
    public string? Ship { get; private set; }

    /// <summary>When the last Market event was written (Market.json was replaced then).</summary>
    public DateTimeOffset? LastMarketEvent { get; private set; }

    /// <summary>Every purchase and sale, oldest first.</summary>
    public List<Trade> Trades { get; } = [];

    /// <summary>Every station you have docked at, as last seen (services, economy, pads): for Market › Services.</summary>
    public Dictionary<long, StationSighting> Stations { get; } = [];

    /// <summary>What you paid per tonne on average for the bought part of <paramref name="symbol"/> in the hold (null: nothing bought).</summary>
    public long? AvgPaid(string symbol) =>
        _paid.TryGetValue(symbol, out var p) && p.Units > 0 ? (long)Math.Round((double)p.Cost / p.Units) : null;

    public bool Observe(string eventName, DateTimeOffset timestamp, JsonElement e)
    {
        if (eventName is "Location" or "FSDJump" or "CarrierJump" && J.Str(e, "StarSystem") is { Length: > 0 } sys
            && e.TryGetProperty("StarPos", out var sp) && sp.ValueKind == JsonValueKind.Array && sp.GetArrayLength() == 3)
        {
            var pos = (sp[0].GetDouble(), sp[1].GetDouble(), sp[2].GetDouble());
            Positions[sys] = pos;
            Position = pos;
        }
        if (eventName is "Location" or "Docked" or "CarrierJump" && StationFacts.FromEvent(e, timestamp) is { } station)
            Stations[station.MarketId] = station;
        switch (eventName)
        {
            case "LoadGame":
                DockedMarketId = null; DockedStation = null; DockedSystem = null;
                return true;
            case "Location":
                _system = J.Str(e, "StarSystem") ?? _system;
                if (J.Bool(e, "Docked")) Dock(e);
                else Undock();
                return true;
            case "Docked":
                _system = J.Str(e, "StarSystem") ?? _system;
                Dock(e);
                return true;
            case "Undocked":
            case "FSDJump":
                if (eventName == "FSDJump") _system = J.Str(e, "StarSystem") ?? _system;
                Undock();
                return true;
            case "CarrierJump":
                _system = J.Str(e, "StarSystem") ?? _system;
                if (J.Bool(e, "Docked")) Dock(e);
                return true;
            case "Died":
                Undock();
                _paid.Clear();
                Hold = [];
                HoldTime = timestamp;
                return true;
            case "Market":
                LastMarketEvent = timestamp;
                return true;
            case "Loadout":
            {
                var ship = J.Str(e, "Ship")?.ToLowerInvariant() ?? Ship;
                var capacity = J.Long(e, "CargoCapacity") ?? CargoCapacity;
                if (capacity == CargoCapacity && ship == Ship) return false;
                CargoCapacity = capacity;
                Ship = ship;
                return true;
            }
            case "Cargo":
                return ApplyHold(e, timestamp);
            case "MarketBuy":
            {
                var symbol = Commodity.Symbol(J.Str(e, "Type") ?? "");
                if (symbol.Length == 0) return false;
                var count = J.Long(e, "Count") ?? 0;
                var total = J.Long(e, "TotalCost") ?? 0;
                var p = _paid.GetValueOrDefault(symbol);
                _paid[symbol] = (p.Units + count, p.Cost + total);
                Trades.Add(new Trade(timestamp, TradeKind.Buy, symbol, Name(e, symbol), count, J.Long(e, "BuyPrice") ?? 0, total, 0,
                    DockedStation, DockedSystem ?? _system, false, false));
                return true;
            }
            case "MarketSell":
            {
                var symbol = Commodity.Symbol(J.Str(e, "Type") ?? "");
                if (symbol.Length == 0) return false;
                var count = J.Long(e, "Count") ?? 0;
                var avg = J.Long(e, "AvgPricePaid") ?? 0;
                Take(symbol, count);
                Trades.Add(new Trade(timestamp, TradeKind.Sell, symbol, Name(e, symbol), count, J.Long(e, "SellPrice") ?? 0,
                    J.Long(e, "TotalSale") ?? 0, avg, DockedStation, DockedSystem ?? _system, J.Bool(e, "StolenGoods"), J.Bool(e, "BlackMarket")));
                return true;
            }
            case "EjectCargo":
                Take(Commodity.Symbol(J.Str(e, "Type") ?? ""), J.Long(e, "Count") ?? 0);
                return true;
        }
        return false;
    }

    /// <summary>Cargo.json, read after a Cargo event that did not list the inventory. Ignored when older than what we have.</summary>
    public bool ApplyCargoFile(IReadOnlyList<CargoItem> items, DateTimeOffset? timestamp)
    {
        if (timestamp is { } t && HoldTime is { } h && t < h) return false;
        SetHold(items, timestamp ?? HoldTime);
        return true;
    }

    private bool ApplyHold(JsonElement e, DateTimeOffset timestamp)
    {
        if (CargoFile.Parse(e) is not { } hold) return false;
        SetHold(hold.Items, timestamp);
        return true;
    }

    private void SetHold(IReadOnlyList<CargoItem> items, DateTimeOffset? time)
    {
        Hold = items;
        HoldTime = time;
        // What left the hold some other way (missions, theft, scooping limpets) takes its share of the cost with it.
        foreach (var symbol in _paid.Keys.ToList())
        {
            var have = items.FirstOrDefault(i => i.Symbol == symbol)?.Count ?? 0;
            var p = _paid[symbol];
            if (have <= 0) _paid.Remove(symbol);
            else if (have < p.Units) _paid[symbol] = (have, (long)Math.Round((double)p.Cost * have / p.Units));
        }
    }

    private void Take(string symbol, long count)
    {
        if (!_paid.TryGetValue(symbol, out var p) || p.Units <= 0) return;
        var left = Math.Max(0, p.Units - count);
        if (left == 0) _paid.Remove(symbol);
        else _paid[symbol] = (left, (long)Math.Round((double)p.Cost * left / p.Units));
    }

    private void Dock(JsonElement e)
    {
        DockedMarketId = J.Long(e, "MarketID");
        DockedStation = J.Str(e, "StationName");
        DockedSystem = J.Str(e, "StarSystem") ?? _system;
    }

    private void Undock()
    {
        DockedMarketId = null;
        DockedStation = null;
        DockedSystem = null;
    }

    private static string Name(JsonElement e, string symbol) =>
        J.Str(e, "Type_Localised") is { Length: > 0 } n ? n : CommodityCatalog.NameOf(symbol);
}

/// <summary>Small JSON readers.</summary>
internal static class J
{
    public static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static long? Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.TryGetInt64(out var l) ? l : (long)Math.Round(v.GetDouble())
            : null;

    public static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    public static DateTimeOffset? Time(JsonElement e) =>
        e.TryGetProperty("timestamp", out var t) && t.ValueKind == JsonValueKind.String && t.TryGetDateTimeOffset(out var ts) ? ts : null;
}
