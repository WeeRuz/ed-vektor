using EdVektor.Journal;

namespace EdVektor.Services.Market;

/// <summary>What a station bans: the EDDN commodity feed lists each market's prohibited goods.</summary>
public sealed record ProhibitedList(long MarketId, string System, IReadOnlyList<string> Symbols, DateTimeOffset Updated);

public sealed partial class PriceBook
{
    private const string ProhibitedTag = "PROHIBITED1";
    private readonly Dictionary<long, ProhibitedList> _prohibited = [];

    /// <summary>
    /// The goods banned in <paramref name="system"/>: every known station's list there, together (lower-case symbols).
    /// Empty when no station's list is known yet (the EDDN feed brings them).
    /// </summary>
    public IReadOnlySet<string> ProhibitedIn(string system)
    {
        lock (_lock)
            return _prohibited.Values.Where(p => p.System.Equals(system, StringComparison.OrdinalIgnoreCase))
                .SelectMany(p => p.Symbols).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>True when a station's prohibited list is known in <paramref name="system"/>.</summary>
    public bool KnowsProhibited(string system)
    {
        lock (_lock) return _prohibited.Values.Any(p => p.System.Equals(system, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Keeps a market's prohibited goods; an older list does not replace a newer one.</summary>
    public void PutProhibited(long marketId, string system, IEnumerable<string> names, DateTimeOffset updated)
    {
        var symbols = names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(Commodity.Symbol).Distinct().ToList();
        lock (_lock)
        {
            if (_prohibited.TryGetValue(marketId, out var old) && old.Updated > updated) return;
            if (old is not null && old.System == system && old.Symbols.SequenceEqual(symbols)) return;
            _prohibited[marketId] = new ProhibitedList(marketId, system, symbols, updated);
            _dirty = true;
        }
    }

    // Written after the station facts; an app that does not know the section stops reading before it.
    private static void WriteProhibited(BinaryWriter w, List<ProhibitedList> lists)
    {
        w.Write(ProhibitedTag);
        w.Write(lists.Count);
        foreach (var p in lists)
        {
            w.Write(p.MarketId); w.Write(p.System); w.Write(p.Updated.UtcTicks);
            w.Write(p.Symbols.Count);
            foreach (var s in p.Symbols) w.Write(s);
        }
    }

    private static List<ProhibitedList> ReadProhibited(BinaryReader r)
    {
        var list = new List<ProhibitedList>();
        try
        {
            if (r.ReadString() != ProhibitedTag) return list;
            var count = r.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var id = r.ReadInt64(); var system = r.ReadString(); var updated = new DateTimeOffset(r.ReadInt64(), TimeSpan.Zero);
                var symbols = new string[r.ReadInt32()];
                for (var j = 0; j < symbols.Length; j++) symbols[j] = r.ReadString();
                list.Add(new ProhibitedList(id, system, symbols, updated));
            }
        }
        catch (EndOfStreamException)
        {
            // A book saved before the section existed.
        }
        return list;
    }
}
