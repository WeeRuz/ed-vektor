using System.Reflection;

namespace EdVektor.Journal;

/// <summary>A commodity the game knows: its symbol, English name and market category.</summary>
/// <param name="Symbol">Lower case, as the journal and EDDN write it (e.g. "lowtemperaturediamond").</param>
/// <param name="MarketId">Rare goods: the one station that sells it.</param>
public sealed record CommodityInfo(long Id, string Symbol, string Name, string Category, bool Rare, long? MarketId);

/// <summary>Every commodity, from EDCD's FDevIDs tables (embedded). Read once, on first use; thread-safe.</summary>
public static class CommodityCatalog
{
    private static readonly Lazy<Table> Data = new(Load);

    private sealed record Table(IReadOnlyList<CommodityInfo> All, Dictionary<string, CommodityInfo> BySymbol, Dictionary<string, CommodityInfo> ByName);

    /// <summary>Every commodity, by name.</summary>
    public static IReadOnlyList<CommodityInfo> All => Data.Value.All;

    /// <summary>Market commodities you can trade (not limpets, not unknown ones), by name.</summary>
    public static IEnumerable<CommodityInfo> Tradeable => All.Where(c => !c.Category.Equals("NonMarketable", StringComparison.OrdinalIgnoreCase));

    public static CommodityInfo? BySymbol(string symbol) => Data.Value.BySymbol.GetValueOrDefault(Commodity.Symbol(symbol));

    /// <summary>By its English name, any case (Spansh names commodities this way).</summary>
    public static CommodityInfo? ByName(string name) => Data.Value.ByName.GetValueOrDefault(name.Trim());

    /// <summary>The name to show for a symbol: the catalogue's, else a readable form of the symbol.</summary>
    public static string NameOf(string symbol) => BySymbol(symbol)?.Name ?? Commodity.Pretty(Commodity.Symbol(symbol));

    public static string CategoryOf(string symbol) => BySymbol(symbol)?.Category ?? "";

    /// <summary>
    /// Goods that are illegal in some systems, depending on the system's government and superpower: drugs and
    /// liquor (Legal Drugs, rares included), weapons other than reactive armour, slaves, and a few more. Sold on the
    /// black market where they are banned.
    /// </summary>
    public static bool IsIllegalSomewhere(CommodityInfo c) =>
        c.Symbol is "combatstabilisers" or "nerveagents" or "politicalprisoner"
        || c.Category.Equals("Legal Drugs", StringComparison.OrdinalIgnoreCase)
        || c.Category.Equals("Slavery", StringComparison.OrdinalIgnoreCase)
        || c.Category.Equals("Weapons", StringComparison.OrdinalIgnoreCase) && c.Symbol != "reactivearmour";

    /// <summary>True when the commodity (by symbol) is illegal in some systems (<see cref="IsIllegalSomewhere(CommodityInfo)"/>).</summary>
    public static bool IsIllegalSomewhere(string symbol) => BySymbol(symbol) is { } c && IsIllegalSomewhere(c);

    /// <summary>The same, by the English name the app shows.</summary>
    public static bool IsIllegalSomewhereByName(string name) => ByName(name) is { } c && IsIllegalSomewhere(c);

    private static Table Load()
    {
        var list = new List<CommodityInfo>();
        foreach (var row in Rows("commodity.csv"))
            if (row.Length >= 4 && long.TryParse(row[0], out var id))
                list.Add(new CommodityInfo(id, Commodity.Symbol(row[1]), row[3], row[2], false, null));
        foreach (var row in Rows("rare_commodity.csv"))
            if (row.Length >= 5 && long.TryParse(row[0], out var id))
                list.Add(new CommodityInfo(id, Commodity.Symbol(row[1]), row[4], row[3], true, long.TryParse(row[2], out var m) ? m : null));
        var bySymbol = new Dictionary<string, CommodityInfo>(StringComparer.Ordinal);
        var byName = new Dictionary<string, CommodityInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in list)
        {
            bySymbol.TryAdd(c.Symbol, c);
            byName.TryAdd(c.Name, c);
        }
        return new Table([.. list.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)], bySymbol, byName);
    }

    private static IEnumerable<string[]> Rows(string file)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("EdVektor.Journal.Data." + file);
        if (stream is null) yield break;
        using var reader = new StreamReader(stream);
        reader.ReadLine(); // header
        while (reader.ReadLine() is { } line)
            if (line.Length > 0) yield return Split(line);
    }

    /// <summary>One CSV line; fields may be quoted.</summary>
    internal static string[] Split(string line)
    {
        var fields = new List<string>();
        var sb = new System.Text.StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else sb.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { fields.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        fields.Add(sb.ToString());
        return [.. fields];
    }
}
