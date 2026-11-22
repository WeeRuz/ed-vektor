using EdVektor.Journal;

namespace EdVektor.Services.Market;

/// <summary>What the book knows about a station's services, from any source.</summary>
/// <param name="Pad">Largest landing pad: 'L', 'M', 'S', or null when not known.</param>
/// <param name="Economy">The station's main economy ("High Tech"); null when not known.</param>
public sealed record StationInfo(
    long MarketId, string Name, string System, string? Type, char? Pad, double? DistanceLs,
    StationServices Services, string? Economy, TraderKind Trader, BrokerKind Broker, PriceSource Source, DateTimeOffset Updated)
{
    public bool IsFleetCarrier => Type is { } t && (t.Equals("FleetCarrier", StringComparison.OrdinalIgnoreCase) || t.Contains("Carrier", StringComparison.OrdinalIgnoreCase) && !t.Contains("Stronghold", StringComparison.OrdinalIgnoreCase));

    public bool Has(StationServices s) => (Services & s) == s;

    public static StationInfo From(StationSighting s, PriceSource source) =>
        new(s.MarketId, s.Name, s.System, s.Type, s.Pad, s.DistanceLs, s.Services, s.Economy, s.Trader, s.Broker, source, s.Time);
}

/// <summary>A station service to look for (<see cref="PriceBook.FindServices"/>).</summary>
/// <param name="Need">Every one of these services.</param>
/// <param name="Trader">A material trader of this kind (None: any or none).</param>
/// <param name="Broker">A technology broker of this kind (None: any or none).</param>
/// <param name="MaxAge">Leave out stations last seen longer ago than this; null keeps all.</param>
public sealed record ServiceQuery(
    StationServices Need, (double X, double Y, double Z)? Origin, TraderKind Trader = TraderKind.None, BrokerKind Broker = BrokerKind.None,
    double MaxDistanceLy = 0, bool LargePadOnly = false, bool IncludeCarriers = false, TimeSpan? MaxAge = null, int Limit = 100);

/// <summary>A station with the service.</summary>
/// <param name="DistanceLy">From where you are; null when the system's position is not known.</param>
public sealed record ServiceHit(StationInfo Station, double? DistanceLy);

public sealed partial class PriceBook
{
    public const int MaxStations = 150_000;

    private readonly Dictionary<long, StationInfo> _info = [];

    /// <summary>Stations whose services are known.</summary>
    public int StationCount { get { lock (_lock) return _info.Count; } }

    /// <summary>When the feed last told about a station's services (this run).</summary>
    public DateTimeOffset? LastFeedStation { get { lock (_lock) return _lastFeedStation; } }

    private DateTimeOffset? _lastFeedStation;

    public StationInfo? Station(long marketId) { lock (_lock) return _info.GetValueOrDefault(marketId); }

    /// <summary>
    /// Keeps what <paramref name="s"/> says about a station. The newer look wins; what it leaves out (pads, economy,
    /// services) is taken from the older one. True when anything changed.
    /// </summary>
    public bool PutStation(StationInfo s)
    {
        if (s.Name.Length == 0 || s.System.Length == 0) return false;
        lock (_lock)
        {
            StationInfo kept;
            if (_info.TryGetValue(s.MarketId, out var old))
            {
                var (newer, older) = old.Updated > s.Updated ? (old, s) : (s, old);
                kept = Fill(newer, older);
                if (kept == old) return false;
            }
            else
            {
                if (_info.Count >= MaxStations) TrimStations();
                kept = s;
            }
            _info[s.MarketId] = kept;
            if (s.Source == PriceSource.Eddn) _lastFeedStation = DateTimeOffset.UtcNow;
            _dirty = true;
        }
        PutStation(s.MarketId, s.Type, s.Pad, s.DistanceLs);
        return true;
    }

    private static StationInfo Fill(StationInfo a, StationInfo b)
    {
        var services = a.Services != StationServices.None ? a.Services : b.Services;
        var trader = a.Trader != TraderKind.None ? a.Trader
            : services.HasFlag(StationServices.MaterialTrader) ? b.Trader : TraderKind.None;
        var broker = a.Broker != BrokerKind.None ? a.Broker
            : services.HasFlag(StationServices.TechBroker) ? b.Broker : BrokerKind.None;
        return a with
        {
            Type = a.Type ?? b.Type,
            Pad = a.Pad ?? b.Pad,
            DistanceLs = a.DistanceLs ?? b.DistanceLs,
            Economy = a.Economy ?? b.Economy,
            Services = services,
            Trader = trader,
            Broker = broker,
        };
    }

    private void TrimStations()
    {
        foreach (var id in _info.Values.OrderBy(s => s.Source == PriceSource.Own ? 1 : 0).ThenBy(s => s.Updated)
                     .Take(MaxStations / 20).Select(s => s.MarketId).ToList())
            _info.Remove(id);
    }

    /// <summary>Stations with the services asked for, nearest first (stations in systems without a known position last).</summary>
    public List<ServiceHit> FindServices(ServiceQuery q, DateTimeOffset? now = null)
    {
        List<StationInfo> stations;
        Dictionary<string, (double, double, double)> positions;
        lock (_lock)
        {
            stations = [.. _info.Values];
            positions = new(_systems, StringComparer.OrdinalIgnoreCase);
        }
        var need = q.Need
                   | (q.Trader != TraderKind.None ? StationServices.MaterialTrader : 0)
                   | (q.Broker != BrokerKind.None ? StationServices.TechBroker : 0);
        var oldest = q.MaxAge is { } age ? (now ?? DateTimeOffset.UtcNow) - age : DateTimeOffset.MinValue;
        var hits = new List<ServiceHit>();
        foreach (var s in stations)
        {
            if (!s.Has(need)) continue;
            if (q.Trader != TraderKind.None && s.Trader != q.Trader) continue;
            if (q.Broker != BrokerKind.None && s.Broker != q.Broker) continue;
            if (s.Updated < oldest) continue;
            if (!q.IncludeCarriers && s.IsFleetCarrier) continue;
            if (q.LargePadOnly && s.Pad != 'L') continue;
            double? distance = q.Origin is { } o && positions.TryGetValue(s.System, out var p) ? Distance(o, p) : null;
            if (q.MaxDistanceLy > 0 && q.Origin is not null && (distance is null || distance > q.MaxDistanceLy)) continue;
            hits.Add(new ServiceHit(s, distance));
        }
        return [.. hits
            .OrderBy(h => h.DistanceLy ?? double.MaxValue)
            .ThenBy(h => h.Station.DistanceLs ?? double.MaxValue)
            .ThenByDescending(h => h.Station.Updated)
            .Take(Math.Max(1, q.Limit))];
    }

    // ---- On disk (the last part of the file since EDVPRICE2) ----

    private static void WriteStations(BinaryWriter w, List<StationInfo> stations)
    {
        w.Write(stations.Count);
        foreach (var s in stations)
        {
            w.Write(s.MarketId); w.Write(s.Name); w.Write(s.System); w.Write(s.Type ?? "");
            w.Write((byte)(s.Pad ?? '\0')); w.Write(s.DistanceLs ?? double.NaN);
            w.Write((uint)s.Services); w.Write(s.Economy ?? "");
            w.Write((byte)s.Trader); w.Write((byte)s.Broker); w.Write((byte)s.Source);
            w.Write(s.Updated.UtcTicks);
        }
    }

    private static List<StationInfo> ReadStations(BinaryReader r)
    {
        var count = r.ReadInt32();
        var list = new List<StationInfo>(Math.Min(count, MaxStations));
        for (var i = 0; i < count; i++)
        {
            var id = r.ReadInt64(); var name = r.ReadString(); var system = r.ReadString(); var type = r.ReadString();
            var pad = r.ReadByte(); var ls = r.ReadDouble();
            var services = (StationServices)r.ReadUInt32(); var economy = r.ReadString();
            var trader = (TraderKind)r.ReadByte(); var broker = (BrokerKind)r.ReadByte(); var source = (PriceSource)r.ReadByte();
            var updated = new DateTimeOffset(r.ReadInt64(), TimeSpan.Zero);
            list.Add(new StationInfo(id, name, system, type.Length > 0 ? type : null, pad == 0 ? null : (char)pad,
                double.IsNaN(ls) ? null : ls, services, economy.Length > 0 ? economy : null, trader, broker, source, updated));
        }
        return list;
    }
}
