using System.Reflection;

namespace EdVektor.Journal.Engineering;

/// <summary>Which material trader (and which list of the journal's Materials event) a material belongs to.</summary>
public enum MaterialKind
{
    Raw,
    Manufactured,
    Encoded,
}

/// <summary>One engineering material.</summary>
/// <param name="Symbol">Lower-case journal name, e.g. "disruptedwakeechoes".</param>
/// <param name="Name">English name as the game shows it, e.g. "Atypical Disrupted Wake Echoes".</param>
/// <param name="Category">
/// The trader family: "Category 1" … "Category 7" for raw materials, family names such as "Chemical" or "Wake Scans"
/// for the others, and "Guardian" or "Thargoid" for the materials no trader takes.
/// </param>
/// <param name="Grade">1 (very common) to 5 (very rare).</param>
/// <param name="Tradeable">Whether a material trader takes and sells it.</param>
public sealed record Material(string Symbol, string Name, MaterialKind Kind, string Category, int Grade, bool Tradeable)
{
    /// <summary>How many the ship can hold: 300, 250, 200, 150 or 100 by grade.</summary>
    public int Cap => Materials.CapFor(Grade);

    /// <summary>"Very common" … "Very rare".</summary>
    public string GradeName => Materials.GradeName(Grade);
}

/// <summary>
/// Every engineering material, from EDCD's FDevIDs material.csv (embedded) plus the Thargoid-war materials it lacks.
/// Read once, on first use.
/// </summary>
public static class Materials
{
    // The materials of the Thargoid war that FDevIDs does not list (names and grades as EDDiscovery has them).
    private static readonly (string Symbol, string Name, MaterialKind Kind, int Grade)[] Extra =
    [
        ("tg_abrasion03", "Hardened Surface Fragments", MaterialKind.Manufactured, 1),
        ("unknowncorechip", "Tactical Core Chip", MaterialKind.Manufactured, 2),
        ("tg_abrasion02", "Phasing Membrane Residue", MaterialKind.Manufactured, 3),
        ("tg_causticgeneratorparts", "Corrosive Mechanisms", MaterialKind.Manufactured, 3),
        ("tg_causticshard", "Caustic Shard", MaterialKind.Manufactured, 3),
        ("tg_causticcrystal", "Caustic Crystal", MaterialKind.Manufactured, 4),
        ("tg_abrasion01", "Heat Exposure Specimen", MaterialKind.Manufactured, 5),
        ("tg_interdictiondata", "Thargoid Interdiction Telemetry", MaterialKind.Encoded, 3),
        ("tg_shutdowndata", "Massive Energy Surge Analytics", MaterialKind.Encoded, 3),
        ("tg_structuraldata02", "Thargoid Capital Ship Data", MaterialKind.Encoded, 3),
    ];

    private static readonly Lazy<(IReadOnlyList<Material> List, Dictionary<string, Material> BySymbol)> Table = new(Load);

    public static IReadOnlyList<Material> All => Table.Value.List;

    /// <summary>The material with this journal name (any case, "$…_name;" wrappers allowed); null when it is not one.</summary>
    public static Material? Find(string? symbol) =>
        symbol is null ? null : Table.Value.BySymbol.GetValueOrDefault(Key(symbol));

    /// <summary>The game's name for a material, or the symbol made readable when it is not one.</summary>
    public static string NameOf(string symbol) => Find(symbol)?.Name ?? symbol;

    public static int CapFor(int grade) => grade switch { 1 => 300, 2 => 250, 3 => 200, 4 => 150, 5 => 100, _ => 0 };

    public static string GradeName(int grade) => grade switch
    {
        1 => "Very common",
        2 => "Common",
        3 => "Standard",
        4 => "Rare",
        5 => "Very rare",
        _ => "Unknown",
    };

    /// <summary>Highest grade that exists for a kind (raw materials stop at 4).</summary>
    public static int MaxGrade(MaterialKind kind) => kind == MaterialKind.Raw ? 4 : 5;

    /// <summary>"Raw", "Manufactured", "Encoded" in any case, also inside "$MICRORESOURCE_CATEGORY_Encoded;".</summary>
    public static MaterialKind? ParseKind(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = text.Trim().TrimStart('$').TrimEnd(';');
        s = s[(s.LastIndexOf('_') + 1)..];
        return s.ToLowerInvariant() switch
        {
            "raw" => MaterialKind.Raw,
            "manufactured" => MaterialKind.Manufactured,
            "encoded" => MaterialKind.Encoded,
            _ => null,
        };
    }

    /// <summary>The lower-case journal symbol: "Iron", "$iron_name;" → "iron".</summary>
    public static string Key(string symbol)
    {
        var s = symbol.Trim();
        if (s.StartsWith('$')) s = s[1..];
        if (s.EndsWith(';')) s = s[..^1];
        if (s.EndsWith("_name", StringComparison.OrdinalIgnoreCase)) s = s[..^5];
        return s.ToLowerInvariant();
    }

    private static (IReadOnlyList<Material>, Dictionary<string, Material>) Load()
    {
        var list = new List<Material>(160);
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("EdVektor.Journal.Data.material.csv");
        if (stream is not null)
        {
            using var reader = new StreamReader(stream);
            reader.ReadLine(); // id,symbol,rarity,type,category,name
            while (reader.ReadLine() is { } line)
            {
                var f = line.Split(',', 6);
                if (f.Length < 6 || ParseKind(f[3]) is not { } kind || !int.TryParse(f[2], out var grade)) continue;
                var symbol = f[1].Trim().ToLowerInvariant();
                var category = f[4].Trim();
                var tradeable = category.Length > 0 && !category.Equals("none", StringComparison.OrdinalIgnoreCase);
                category = !tradeable ? Untradeable(symbol) : kind == MaterialKind.Raw ? "Category " + category : category;
                list.Add(new Material(symbol, f[5].Trim().Trim('"'), kind, category, grade, tradeable));
            }
        }
        foreach (var (symbol, name, kind, grade) in Extra)
            if (!list.Exists(m => m.Symbol == symbol))
                list.Add(new Material(symbol, name, kind, Untradeable(symbol), grade, false));
        list.Sort((a, b) =>
        {
            var c = a.Kind.CompareTo(b.Kind);
            if (c == 0) c = b.Tradeable.CompareTo(a.Tradeable);
            if (c == 0) c = string.CompareOrdinal(a.Category, b.Category);
            if (c == 0) c = a.Grade.CompareTo(b.Grade);
            return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
        });
        var bySymbol = new Dictionary<string, Material>(StringComparer.Ordinal);
        foreach (var m in list) bySymbol.TryAdd(m.Symbol, m);
        return (list, bySymbol);
    }

    private static string Untradeable(string symbol) =>
        symbol.StartsWith("guardian", StringComparison.Ordinal) || symbol.StartsWith("ancient", StringComparison.Ordinal) ? "Guardian" : "Thargoid";
}
