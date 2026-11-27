using System.Reflection;

namespace EdVektor.Journal.Engineering;

/// <summary>What sort of on-foot goods a micro-resource is (the lists of the journal's ShipLocker event).</summary>
public enum MicroKind
{
    Item,
    Component,
    Data,
    Consumable,
}

/// <summary>One on-foot good (Odyssey micro-resource), e.g. "graphene" (Component).</summary>
public sealed record MicroResource(string Symbol, string Name, MicroKind Kind);

/// <summary>Every on-foot good, from EDCD's FDevIDs microresources.csv (embedded). Read once, on first use.</summary>
public static class MicroResources
{
    private static readonly Lazy<Dictionary<string, MicroResource>> Table = new(Load);

    public static IReadOnlyCollection<MicroResource> All => Table.Value.Values;

    public static MicroResource? Find(string? symbol) =>
        symbol is null ? null : Table.Value.GetValueOrDefault(Materials.Key(symbol));

    /// <summary>"Item", "Component", "Data", "Consumable", also "$MICRORESOURCE_CATEGORY_Data;".</summary>
    public static MicroKind? ParseKind(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = text.Trim().TrimStart('$').TrimEnd(';');
        s = s[(s.LastIndexOf('_') + 1)..];
        return s.ToLowerInvariant() switch
        {
            "item" or "items" or "goods" => MicroKind.Item,
            "component" or "components" => MicroKind.Component,
            "data" => MicroKind.Data,
            "consumable" or "consumables" => MicroKind.Consumable,
            _ => null,
        };
    }

    private static Dictionary<string, MicroResource> Load()
    {
        var table = new Dictionary<string, MicroResource>(StringComparer.Ordinal);
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("EdVektor.Journal.Data.microresources.csv");
        if (stream is null) return table;
        using var reader = new StreamReader(stream);
        reader.ReadLine(); // id,symbol,category,English name
        while (reader.ReadLine() is { } line)
        {
            var f = line.Split(',', 4);
            if (f.Length < 4 || ParseKind(f[2]) is not { } kind) continue;
            var symbol = f[1].Trim().ToLowerInvariant();
            table.TryAdd(symbol, new MicroResource(symbol, f[3].Trim(), kind));
        }
        return table;
    }
}
