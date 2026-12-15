using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EdVektor.Journal;

namespace EdVektor.Services.Market;

/// <summary>Where a market's prices came from.</summary>
public enum PriceSource : byte { Own, Eddn, Spansh }

/// <summary>One commodity's prices at a market, kept small (thousands of markets are kept).</summary>
/// <param name="Commodity">Index into the book's symbol table (<see cref="PriceBook.SymbolOf"/>).</param>
public readonly record struct PriceRow(short Commodity, int Buy, int Sell, int Mean, int Stock, int Demand, byte StockBracket, byte DemandBracket)
{
    public bool CanBuy => Buy > 0 && Stock > 0;
    public bool CanSell => Sell > 0;
}

/// <summary>A station's market as last seen, from any source.</summary>
/// <param name="Rows">Sorted by <see cref="PriceRow.Commodity"/>.</param>
/// <param name="Pad">Largest landing pad: 'L', 'M', 'S', or null when not known.</param>
public sealed record StoredMarket(
    long MarketId, string Station, string System, string? StationType, char? Pad, double? DistanceLs,
    PriceSource Source, DateTimeOffset Updated, PriceRow[] Rows)
{
    public bool IsFleetCarrier => StationType is { } t && (t.Equals("FleetCarrier", StringComparison.OrdinalIgnoreCase) || t.Contains("Carrier", StringComparison.OrdinalIgnoreCase) && !t.Contains("Stronghold", StringComparison.OrdinalIgnoreCase));

    public PriceRow? Row(short commodity)
    {
        int lo = 0, hi = Rows.Length - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >> 1;
            var c = Rows[mid].Commodity;
            if (c == commodity) return Rows[mid];
            if (c < commodity) lo = mid + 1; else hi = mid - 1;
        }
        return null;
    }
}

/// <summary>A market that buys or sells the commodity searched for.</summary>
/// <param name="DistanceLy">From where you are; null when the system's position is not known.</param>
public sealed record Offer(StoredMarket Market, PriceRow Row, double? DistanceLy);

/// <summary>What to look for (<see cref="PriceBook.Find"/>).</summary>
/// <param name="Buying">True: where to buy it (the station sells). False: where to sell it (the station buys).</param>
/// <param name="MinQuantity">Stock (buying) or demand (selling) at least this many tonnes.</param>
/// <param name="LargePadOnly">Only stations with a large pad (unknown pads are kept out).</param>
/// <param name="MaxAge">Leave out prices older than this; null keeps all.</param>
public sealed record OfferQuery(
    string Symbol, bool Buying, (double X, double Y, double Z)? Origin, double MaxDistanceLy = 0, long MinQuantity = 1,
    bool LargePadOnly = false, bool IncludeCarriers = true, TimeSpan? MaxAge = null);

/// <summary>
/// Every market the app has seen prices for: your own (Market.json), the EDDN live feed (every commander's markets,
/// while "Receive the live feed" is on) and Spansh's answers. The newest look at each station wins. System positions
/// come from the journal and the feed, so offers can be sorted by distance. Kept on disk between runs, so the prices
/// stay when the feed is off; each market carries its age. Thread-safe.
/// </summary>
public sealed partial class PriceBook
{
    public const int MaxMarkets = 40_000;
    public const int MaxSystems = 400_000;
    private const string Magic = "EDVPRICE2";
    private const string MagicV1 = "EDVPRICE1";

    private readonly object _lock = new();
    private readonly Dictionary<long, StoredMarket> _markets = [];
    private readonly List<string> _symbols = [];
    private readonly Dictionary<string, short> _index = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (double X, double Y, double Z)> _systems = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<long, (string? Type, char? Pad, double? Ls)> _stations = [];
    private bool _dirty;
    private DateTimeOffset? _lastFeed;
    private long _feedMarkets;

    /// <summary>A market was added or replaced with newer prices (on the thread that added it: the feed's, or a search's).</summary>
    public event Action<StoredMarket>? MarketChanged;

    public int MarketCount { get { lock (_lock) return _markets.Count; } }
    public int SystemCount { get { lock (_lock) return _systems.Count; } }

    /// <summary>When the feed last brought a market (this run).</summary>
    public DateTimeOffset? LastFeedMarket { get { lock (_lock) return _lastFeed; } }

    /// <summary>Markets the feed brought this run.</summary>
    public long FeedMarkets { get { lock (_lock) return _feedMarkets; } }

    /// <summary>The newest prices in the book.</summary>
    public DateTimeOffset? Newest { get { lock (_lock) return _markets.Count == 0 ? null : _markets.Values.Max(m => m.Updated); } }

    public bool IsDirty { get { lock (_lock) return _dirty; } }

    public string SymbolOf(short commodity) { lock (_lock) return commodity >= 0 && commodity < _symbols.Count ? _symbols[commodity] : ""; }

    /// <summary>The symbol's index, added to the table when new.</summary>
    public short IndexOf(string symbol)
    {
        symbol = Commodity.Symbol(symbol);
        lock (_lock) return IndexLocked(symbol);
    }

    /// <summary>The index of a symbol already in the table; null when no market has listed it.</summary>
    public short? Known(string symbol)
    {
        lock (_lock) return _index.TryGetValue(Commodity.Symbol(symbol), out var i) ? i : null;
    }

    private short IndexLocked(string symbol)
    {
        if (_index.TryGetValue(symbol, out var i)) return i;
        if (_symbols.Count >= short.MaxValue) return -1;
        i = (short)_symbols.Count;
        _symbols.Add(symbol);
        _index[symbol] = i;
        return i;
    }

    public StoredMarket? Get(long marketId) { lock (_lock) return _markets.GetValueOrDefault(marketId); }

    public (double X, double Y, double Z)? PositionOf(string system)
    {
        lock (_lock) return _systems.TryGetValue(system, out var p) ? p : null;
    }

    public void PutSystem(string name, (double X, double Y, double Z) position)
    {
        if (name.Length == 0) return;
        lock (_lock)
        {
            if (_systems.TryGetValue(name, out var old) && old == position) return;
            if (_systems.Count >= MaxSystems && !_systems.ContainsKey(name)) return;
            _systems[name] = position;
            _dirty = true;
        }
    }

    public void PutSystems(IEnumerable<KeyValuePair<string, (double X, double Y, double Z)>> systems)
    {
        foreach (var (name, pos) in systems) PutSystem(name, pos);
    }

    /// <summary>What a Docked event says about a station: its type, largest pad and distance from the star.</summary>
    public void PutStation(long marketId, string? type, char? pad, double? distanceLs)
    {
        lock (_lock)
        {
            var old = _stations.GetValueOrDefault(marketId);
            _stations[marketId] = (type ?? old.Type, pad ?? old.Pad, distanceLs ?? old.Ls);
            if (_markets.TryGetValue(marketId, out var m))
                _markets[marketId] = m with { StationType = m.StationType ?? type, Pad = m.Pad ?? pad, DistanceLs = m.DistanceLs ?? distanceLs };
            _dirty = true;
        }
    }

    /// <summary>Keeps <paramref name="market"/> unless the book already has a newer look at the station. True when kept.</summary>
    public bool Put(StoredMarket market)
    {
        StoredMarket stored;
        lock (_lock)
        {
            if (_markets.TryGetValue(market.MarketId, out var old) && old.Updated >= market.Updated)
            {
                // Older prices, but what it says about the station itself (type, pad, distance) still helps.
                if (old.StationType is null && market.StationType is not null || old.Pad is null && market.Pad is not null || old.DistanceLs is null && market.DistanceLs is not null)
                {
                    _markets[market.MarketId] = old with { StationType = old.StationType ?? market.StationType, Pad = old.Pad ?? market.Pad, DistanceLs = old.DistanceLs ?? market.DistanceLs };
                    _dirty = true;
                }
                return false;
            }
            var info = _stations.GetValueOrDefault(market.MarketId);
            stored = market with
            {
                StationType = market.StationType ?? info.Type ?? old?.StationType,
                Pad = market.Pad ?? info.Pad ?? old?.Pad,
                DistanceLs = market.DistanceLs ?? info.Ls ?? old?.DistanceLs,
            };
            _markets[market.MarketId] = stored;
            if (market.Source == PriceSource.Eddn)
            {
                _lastFeed = DateTimeOffset.UtcNow;
                _feedMarkets++;
            }
            if (_markets.Count > MaxMarkets) Trim();
            _dirty = true;
        }
        MarketChanged?.Invoke(stored);
        return true;
    }

    /// <summary>Your own look at a market (Market.json).</summary>
    public bool Put(MarketSnapshot snapshot) =>
        Put(new StoredMarket(snapshot.MarketId, snapshot.StationName, snapshot.StarSystem, snapshot.StationType.Length > 0 ? snapshot.StationType : null,
            null, null, PriceSource.Own, snapshot.Timestamp,
            Rows(snapshot.Items.Select(i => (i.Symbol, i.BuyPrice, i.SellPrice, i.MeanPrice, i.Stock, i.Demand, i.StockBracket, i.DemandBracket)))));

    /// <summary>Builds sorted rows from commodity symbols and numbers.</summary>
    public PriceRow[] Rows(IEnumerable<(string Symbol, long Buy, long Sell, long Mean, long Stock, long Demand, int StockBracket, int DemandBracket)> items)
    {
        var rows = new List<PriceRow>();
        lock (_lock)
        {
            foreach (var i in items)
            {
                var index = IndexLocked(Commodity.Symbol(i.Symbol));
                if (index < 0) continue;
                rows.Add(new PriceRow(index, Clamp(i.Buy), Clamp(i.Sell), Clamp(i.Mean), Clamp(i.Stock), Clamp(i.Demand),
                    (byte)Math.Clamp(i.StockBracket, 0, 3), (byte)Math.Clamp(i.DemandBracket, 0, 3)));
            }
        }
        rows.Sort((a, b) => a.Commodity.CompareTo(b.Commodity));
        // The same commodity twice (it happens on EDDN): keep the first.
        return [.. rows.Where((r, n) => n == 0 || rows[n - 1].Commodity != r.Commodity)];
    }

    private static int Clamp(long v) => (int)Math.Clamp(v, 0, int.MaxValue);

    /// <summary>Drops the oldest markets (your own are kept longest).</summary>
    private void Trim()
    {
        var drop = _markets.Values.OrderBy(m => m.Source == PriceSource.Own ? 1 : 0).ThenBy(m => m.Updated)
            .Take(_markets.Count - MaxMarkets + MaxMarkets / 20).Select(m => m.MarketId).ToList();
        foreach (var id in drop) _markets.Remove(id);
    }

    /// <summary>Markets that sell (or buy) the commodity, best price first; a distance limit applies only where positions are known.</summary>
    public List<Offer> Find(OfferQuery q, DateTimeOffset? now = null)
    {
        List<StoredMarket> markets;
        Dictionary<string, (double, double, double)> positions;
        short index;
        lock (_lock)
        {
            if (!_index.TryGetValue(Commodity.Symbol(q.Symbol), out index)) return [];
            markets = [.. _markets.Values];
            positions = new(_systems, StringComparer.OrdinalIgnoreCase);
        }
        var oldest = q.MaxAge is { } age ? (now ?? DateTimeOffset.UtcNow) - age : DateTimeOffset.MinValue;
        var offers = new List<Offer>();
        foreach (var m in markets)
        {
            if (m.Updated < oldest) continue;
            if (!q.IncludeCarriers && m.IsFleetCarrier) continue;
            if (q.LargePadOnly && m.Pad != 'L') continue;
            if (m.Row(index) is not { } row) continue;
            if (q.Buying ? !row.CanBuy || row.Stock < q.MinQuantity : !row.CanSell || row.Demand < q.MinQuantity) continue;
            double? distance = q.Origin is { } o && positions.TryGetValue(m.System, out var p) ? Distance(o, p) : null;
            if (q.MaxDistanceLy > 0 && q.Origin is not null && (distance is null || distance > q.MaxDistanceLy)) continue;
            offers.Add(new Offer(m, row, distance));
        }
        return q.Buying
            ? [.. offers.OrderBy(o => o.Row.Buy).ThenBy(o => o.DistanceLy ?? double.MaxValue)]
            : [.. offers.OrderByDescending(o => o.Row.Sell).ThenBy(o => o.DistanceLy ?? double.MaxValue)];
    }

    public static double Distance((double X, double Y, double Z) a, (double X, double Y, double Z) b)
    {
        var (dx, dy, dz) = (a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    // ---- The EDDN feed ----

    /// <summary>
    /// One message from the EDDN feed (schema without the base URL, e.g. "commodity/3"). Markets come from commodity/3;
    /// system positions from journal/1 and navroute/1; station types, pads, services and economies from journal/1
    /// Docked (and Location or CarrierJump while docked). True when used.
    /// </summary>
    public bool OnFeed(string schema, JsonObject envelope)
    {
        if (envelope["message"] is not JsonObject m) return false;
        try
        {
            if (schema.StartsWith("commodity/3", StringComparison.Ordinal)) return FeedCommodity(m);
            if (schema.StartsWith("journal/1", StringComparison.Ordinal)) return FeedJournal(m);
            if (schema.StartsWith("navroute/1", StringComparison.Ordinal)) return FeedRoute(m);
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException) { }
        return false;
    }

    private bool FeedCommodity(JsonObject m)
    {
        if (Long(m["marketId"]) is not { } id || Str(m["stationName"]) is not { Length: > 0 } station || Str(m["systemName"]) is not { } system) return false;
        if (m["commodities"] is not JsonArray list || list.Count == 0) return false;
        if (Str(m["timestamp"]) is not { } ts || !DateTimeOffset.TryParse(ts, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)) return false;
        // Messages dated in the future (a wrong clock) would hide later, correct ones.
        if (time > DateTimeOffset.UtcNow.AddMinutes(10)) time = DateTimeOffset.UtcNow;
        var rows = Rows(list.OfType<JsonObject>().Where(c => Str(c["name"]) is { Length: > 0 }).Select(c => (
            Str(c["name"])!, Long(c["buyPrice"]) ?? 0, Long(c["sellPrice"]) ?? 0, Long(c["meanPrice"]) ?? 0,
            Long(c["stock"]) ?? 0, Long(c["demand"]) ?? 0, (int)(Long(c["stockBracket"]) ?? 0), (int)(Long(c["demandBracket"]) ?? 0))));
        if (m["prohibited"] is JsonArray banned)
            PutProhibited(id, system, banned.Select(Str).OfType<string>(), time);
        return Put(new StoredMarket(id, station, system, Str(m["stationType"]), null, null, PriceSource.Eddn, time, rows));
    }

    private bool FeedJournal(JsonObject m)
    {
        var used = false;
        if (Str(m["StarSystem"]) is { Length: > 0 } system && Pos(m["StarPos"]) is { } pos)
        {
            PutSystem(system, pos);
            used = true;
        }
        var ev = Str(m["event"]);
        if (ev is "Docked" or "Location" or "CarrierJump" && Long(m["MarketID"]) is { } id)
        {
            var time = Str(m["timestamp"]) is { } ts && DateTimeOffset.TryParse(ts, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)
                ? t : DateTimeOffset.UtcNow;
            if (time > DateTimeOffset.UtcNow.AddMinutes(10)) time = DateTimeOffset.UtcNow;
            if (StationFacts.FromEvent(JsonSerializer.SerializeToElement(m), time) is { } station)
            {
                PutStation(StationInfo.From(station, PriceSource.Eddn));
                used = true;
            }
            else if (ev == "Docked")
            {
                // Without a name it still tells the market's type, pad and distance.
                char? pad = m["LandingPads"] is JsonObject pads
                    ? (Long(pads["Large"]) > 0 ? 'L' : Long(pads["Medium"]) > 0 ? 'M' : Long(pads["Small"]) > 0 ? 'S' : null)
                    : null;
                PutStation(id, Str(m["StationType"]), pad, Num(m["DistFromStarLS"]));
                used = true;
            }
        }
        return used;
    }

    private bool FeedRoute(JsonObject m)
    {
        if (m["Route"] is not JsonArray route) return false;
        foreach (var s in route.OfType<JsonObject>())
            if (Str(s["StarSystem"]) is { Length: > 0 } name && Pos(s["StarPos"]) is { } pos) PutSystem(name, pos);
        return route.Count > 0;
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static double? Num(JsonNode? n) => n is JsonValue v
        ? v.TryGetValue<double>(out var d) ? d : v.TryGetValue<long>(out var l) ? l : v.TryGetValue<int>(out var i) ? i : null
        : null;
    private static long? Long(JsonNode? n) => n is JsonValue v
        ? v.TryGetValue<long>(out var l) ? l : v.TryGetValue<int>(out var i) ? i : v.TryGetValue<double>(out var d) ? (long)Math.Round(d) : null
        : null;
    private static (double, double, double)? Pos(JsonNode? n) =>
        n is JsonArray a && a.Count == 3 && Num(a[0]) is { } x && Num(a[1]) is { } y && Num(a[2]) is { } z ? (x, y, z) : null;

    // ---- On disk ----

    /// <summary>Writes the book (gzip). Safe to call from any thread; the book can be used meanwhile.</summary>
    public void Save(string path)
    {
        List<string> symbols;
        List<KeyValuePair<string, (double X, double Y, double Z)>> systems;
        List<KeyValuePair<long, (string? Type, char? Pad, double? Ls)>> stations;
        List<StoredMarket> markets;
        List<StationInfo> info;
        List<ProhibitedList> prohibited;
        lock (_lock)
        {
            info = [.. _info.Values];
            prohibited = [.. _prohibited.Values];
            symbols = [.. _symbols];
            systems = [.. _systems];
            stations = [.. _stations];
            markets = [.. _markets.Values];
            _dirty = false;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            using (var file = File.Create(tmp))
            using (var gz = new GZipStream(file, CompressionLevel.Fastest))
            using (var w = new BinaryWriter(gz, Encoding.UTF8))
            {
                w.Write(Magic);
                w.Write(symbols.Count);
                foreach (var s in symbols) w.Write(s);
                w.Write(systems.Count);
                foreach (var (name, p) in systems) { w.Write(name); w.Write(p.X); w.Write(p.Y); w.Write(p.Z); }
                w.Write(stations.Count);
                foreach (var (id, s) in stations) { w.Write(id); w.Write(s.Type ?? ""); w.Write((byte)(s.Pad ?? '\0')); w.Write(s.Ls ?? double.NaN); }
                w.Write(markets.Count);
                foreach (var m in markets)
                {
                    w.Write(m.MarketId); w.Write(m.Station); w.Write(m.System); w.Write(m.StationType ?? "");
                    w.Write((byte)(m.Pad ?? '\0')); w.Write(m.DistanceLs ?? double.NaN); w.Write((byte)m.Source);
                    w.Write(m.Updated.UtcTicks);
                    w.Write(m.Rows.Length);
                    foreach (var r in m.Rows)
                    {
                        w.Write(r.Commodity); w.Write(r.Buy); w.Write(r.Sell); w.Write(r.Mean); w.Write(r.Stock); w.Write(r.Demand);
                        w.Write(r.StockBracket); w.Write(r.DemandBracket);
                    }
                }
                WriteStations(w, info);
                WriteProhibited(w, prohibited);
            }
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            lock (_lock) _dirty = true;
            Console.Error.WriteLine($"Could not save {path}: {ex.Message}");
        }
    }

    /// <summary>Reads a saved book into this one; what is already here and newer is kept. A missing or broken file reads as empty.</summary>
    public void Load(string path)
    {
        if (!File.Exists(path)) return;
        try
        {
            using var file = File.OpenRead(path);
            using var gz = new GZipStream(file, CompressionMode.Decompress);
            using var r = new BinaryReader(gz, Encoding.UTF8);
            var magic = r.ReadString();
            if (magic != Magic && magic != MagicV1) return;
            var symbols = new string[r.ReadInt32()];
            for (var i = 0; i < symbols.Length; i++) symbols[i] = r.ReadString();
            var systems = r.ReadInt32();
            var sys = new List<(string, (double, double, double))>(systems);
            for (var i = 0; i < systems; i++) sys.Add((r.ReadString(), (r.ReadDouble(), r.ReadDouble(), r.ReadDouble())));
            var stationCount = r.ReadInt32();
            var stations = new List<(long, string?, char?, double?)>(stationCount);
            for (var i = 0; i < stationCount; i++)
            {
                var id = r.ReadInt64();
                var type = r.ReadString();
                var pad = r.ReadByte();
                var ls = r.ReadDouble();
                stations.Add((id, type.Length > 0 ? type : null, pad == 0 ? null : (char)pad, double.IsNaN(ls) ? null : ls));
            }
            var count = r.ReadInt32();
            var markets = new List<StoredMarket>(count);
            for (var i = 0; i < count; i++)
            {
                var id = r.ReadInt64(); var station = r.ReadString(); var system = r.ReadString(); var type = r.ReadString();
                var pad = r.ReadByte(); var ls = r.ReadDouble(); var source = (PriceSource)r.ReadByte();
                var updated = new DateTimeOffset(r.ReadInt64(), TimeSpan.Zero);
                var rows = new (string, long, long, long, long, long, int, int)[r.ReadInt32()];
                for (var j = 0; j < rows.Length; j++)
                {
                    var c = r.ReadInt16();
                    rows[j] = (c >= 0 && c < symbols.Length ? symbols[c] : "", r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadByte(), r.ReadByte());
                }
                markets.Add(new StoredMarket(id, station, system, type.Length > 0 ? type : null, pad == 0 ? null : (char)pad,
                    double.IsNaN(ls) ? null : ls, source, updated, Rows(rows.Where(x => x.Item1.Length > 0))));
            }
            var info = magic == Magic ? ReadStations(r) : [];
            var prohibited = magic == Magic ? ReadProhibited(r) : [];
            lock (_lock)
            {
                foreach (var p in prohibited)
                    if (!_prohibited.TryGetValue(p.MarketId, out var had) || had.Updated < p.Updated) _prohibited[p.MarketId] = p;
                foreach (var s in info)
                    if (!_info.TryGetValue(s.MarketId, out var old) || old.Updated < s.Updated) _info[s.MarketId] = s;
                foreach (var (name, p) in sys) _systems.TryAdd(name, p);
                foreach (var (id, type, pad, ls) in stations) _stations.TryAdd(id, (type, pad, ls));
                foreach (var m in markets)
                    if (!_markets.TryGetValue(m.MarketId, out var old) || old.Updated < m.Updated) _markets[m.MarketId] = m;
                if (_markets.Count > MaxMarkets) Trim();
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or EndOfStreamException or UnauthorizedAccessException or FormatException)
        {
            Console.Error.WriteLine($"Could not read {path}: {ex.Message}");
        }
    }
}
