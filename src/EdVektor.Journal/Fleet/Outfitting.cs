using System.Reflection;
using System.Text.RegularExpressions;

namespace EdVektor.Journal.Fleet;

/// <summary>Where a module sits: core internal, optional internal, hardpoint and so on.</summary>
public enum SlotKind { Hardpoint, Utility, Core, Optional, Military, Other, Cosmetic }

/// <summary>One ship module the game sells.</summary>
/// <param name="Symbol">Lower-case journal item, e.g. "int_hyperdrive_overcharge_size5_class5".</param>
/// <param name="Name">Base name, e.g. "Frame Shift Drive (SCO)", "Multi-cannon", "Lightweight Alloy".</param>
/// <param name="Category">FDevIDs category: standard, internal, hardpoint, utility or mercgear.</param>
/// <param name="Mount">"Fixed", "Gimballed" or "Turreted" for weapons.</param>
/// <param name="Ship">The ship's name for bulkheads, e.g. "Krait Mk II".</param>
/// <param name="Size">0 for utilities, 1 to 4 (small to huge) for hardpoints, 1 to 8 for internals.</param>
/// <param name="Rating">'A' to 'I'.</param>
public sealed record ModuleInfo(long Id, string Symbol, string Name, string Category, string? Mount, string? Ship, int Size, char Rating)
{
    public bool IsHardpoint => Symbol.StartsWith("hpt_", StringComparison.Ordinal) && Outfitting.HardpointSize(Symbol) is not null;

    /// <summary>What players read: "5A Frame Shift Drive (SCO)", "3C Fixed Multi-cannon", "Lightweight Alloy (Krait Mk II)".</summary>
    public string DisplayName
    {
        get
        {
            if (Ship is not null) return $"{Name} ({Ship})";
            if (IsHardpoint) return Mount is null ? $"{Size}{Rating} {Name}" : $"{Size}{Rating} {Mount} {Name}";
            if (Symbol.Contains("_size", StringComparison.Ordinal)) return $"{Size}{Rating} {Name}";
            return Name;
        }
    }
}

/// <summary>
/// Ship modules by journal item, from EDCD's FDevIDs outfitting table (embedded), and readable slot names. Read once,
/// on first use; thread-safe.
/// </summary>
public static partial class Outfitting
{
    private static readonly Lazy<Dictionary<string, ModuleInfo>> Table = new(Load);

    /// <summary>The module for a journal item (any case, "$…_name;" allowed); null when the table does not have it.</summary>
    public static ModuleInfo? Find(string? item) =>
        string.IsNullOrWhiteSpace(item) ? null : Table.Value.GetValueOrDefault(Commodity.Symbol(item));

    /// <summary>
    /// The name to show for a journal item: "5A Frame Shift Drive (SCO)", "Lightweight Alloy (Caspian Explorer)".
    /// Cosmetics get their kind ("Paint Job"); anything unknown a readable form of the symbol.
    /// </summary>
    public static string NameOf(string? item)
    {
        if (string.IsNullOrWhiteSpace(item)) return "";
        var symbol = Commodity.Symbol(item);
        if (Table.Value.TryGetValue(symbol, out var m)) return m.DisplayName;
        if (Cosmetic(symbol) is { } cosmetic) return cosmetic;
        // The Caspian's own bulkheads are not in the table: "explorer_nx_armour_grade1_default".
        if (symbol.EndsWith("_default", StringComparison.Ordinal) && symbol.Contains("_armour_grade1", StringComparison.Ordinal)
            && Table.Value.TryGetValue(symbol[..^"_default".Length], out var armour) && armour.Ship is { } ship)
            return $"Lightweight Alloy ({ship})";
        // Variants the table does not carry: drop trailing words until something matches.
        var cut = symbol;
        while (cut.LastIndexOf('_') is var i and > 0)
        {
            cut = cut[..i];
            if (!cut.Contains('_')) break;
            if (Table.Value.TryGetValue(cut, out var baseModule)) return baseModule.DisplayName;
        }
        return Pretty(symbol);
    }

    /// <summary>1 to 4 for "small", "medium", "large", "huge" in a hardpoint item; null otherwise.</summary>
    public static int? HardpointSize(string symbol)
    {
        foreach (var t in symbol.Split('_'))
        {
            switch (t)
            {
                case "small": return 1;
                case "medium": return 2;
                case "large": return 3;
                case "huge": return 4;
            }
        }
        return null;
    }

    // ---- Slots --------------------------------------------------------------------------------

    private static readonly Dictionary<string, string> CoreSlots = new(StringComparer.Ordinal)
    {
        ["armour"] = "Bulkheads", ["powerplant"] = "Power Plant", ["mainengines"] = "Thrusters",
        ["frameshiftdrive"] = "Frame Shift Drive", ["lifesupport"] = "Life Support", ["powerdistributor"] = "Power Distributor",
        ["radar"] = "Sensors", ["fueltank"] = "Fuel Tank",
    };

    /// <summary>The core slots in the order the outfitting screen lists them.</summary>
    private static readonly string[] CoreOrder = ["armour", "powerplant", "mainengines", "frameshiftdrive", "lifesupport", "powerdistributor", "radar", "fueltank"];

    private static readonly Dictionary<string, (string Label, SlotKind Kind)> OtherSlots = new(StringComparer.Ordinal)
    {
        ["planetaryapproachsuite"] = ("Planetary Approach Suite", SlotKind.Other),
        ["cargohatch"] = ("Cargo Hatch", SlotKind.Other),
        ["datalinkscanner"] = ("Data Link Scanner", SlotKind.Other),
        ["codexscanner"] = ("Codex Scanner", SlotKind.Other),
        ["discoveryscanner"] = ("Discovery Scanner", SlotKind.Other),
        ["colonisationsuite"] = ("Colonisation Suite", SlotKind.Other),
        ["shipcockpit"] = ("Cockpit", SlotKind.Cosmetic),
        ["paintjob"] = ("Paint Job", SlotKind.Cosmetic),
        ["vesselvoice"] = ("COVAS Voice", SlotKind.Cosmetic),
        ["weaponcolour"] = ("Weapon Colour", SlotKind.Cosmetic),
        ["enginecolour"] = ("Engine Colour", SlotKind.Cosmetic),
        ["stringlights"] = ("String Lights", SlotKind.Cosmetic),
        ["shipkitspoiler"] = ("Ship Kit (Spoiler)", SlotKind.Cosmetic),
        ["shipkitwings"] = ("Ship Kit (Wings)", SlotKind.Cosmetic),
        ["shipkittail"] = ("Ship Kit (Tail)", SlotKind.Cosmetic),
        ["shipkitbumper"] = ("Ship Kit (Bumper)", SlotKind.Cosmetic),
    };

    /// <summary>Numbered slot families: (prefix, label, kind, numbered from zero?).</summary>
    private static readonly (string Prefix, string Label, SlotKind Kind, bool ZeroBased)[] NumberedSlots =
    [
        ("tinyhardpoint", "Utility", SlotKind.Utility, false),
        ("smallhardpoint", "Small hardpoint", SlotKind.Hardpoint, false),
        ("mediumhardpoint", "Medium hardpoint", SlotKind.Hardpoint, false),
        ("largehardpoint", "Large hardpoint", SlotKind.Hardpoint, false),
        ("hugehardpoint", "Huge hardpoint", SlotKind.Hardpoint, false),
        ("military", "Military", SlotKind.Military, false),
        ("passenger", "Passenger", SlotKind.Optional, false),
        ("decal", "Decal", SlotKind.Cosmetic, false),
        ("bobble", "Bobblehead", SlotKind.Cosmetic, false),
        ("shipname", "Nameplate", SlotKind.Cosmetic, true),
        ("shipid", "Ship ID", SlotKind.Cosmetic, true),
    ];

    [GeneratedRegex(@"^slot(\d+)_size(\d+)$")]
    private static partial Regex OptionalSlotPattern();

    private static (int Number, int Size)? OptionalSlot(string lower) =>
        OptionalSlotPattern().Match(lower) is { Success: true } m ? (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)) : null;

    private static (string Label, SlotKind Kind, int Number)? Numbered(string lower)
    {
        foreach (var (prefix, label, kind, zero) in NumberedSlots)
        {
            if (!lower.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var rest = lower[prefix.Length..];
            if (rest.Length > 0 && rest.All(char.IsAsciiDigit) && int.TryParse(rest, out var n)) return (label, kind, zero ? n + 1 : n);
        }
        return null;
    }

    /// <summary>What kind of slot a journal slot name is.</summary>
    public static SlotKind KindOf(string slot)
    {
        var lower = slot.Trim().ToLowerInvariant();
        if (OptionalSlot(lower) is not null) return SlotKind.Optional;
        if (CoreSlots.ContainsKey(lower)) return SlotKind.Core;
        if (OtherSlots.TryGetValue(lower, out var other)) return other.Kind;
        return Numbered(lower)?.Kind ?? SlotKind.Other;
    }

    /// <summary>"Slot03_Size6" → "Optional 3 (size 6)", "TinyHardpoint2" → "Utility 2", "Radar" → "Sensors".</summary>
    public static string SlotName(string slot)
    {
        var lower = slot.Trim().ToLowerInvariant();
        if (OptionalSlot(lower) is { } o) return $"Optional {o.Number} (size {o.Size})";
        if (CoreSlots.TryGetValue(lower, out var core)) return core;
        if (OtherSlots.TryGetValue(lower, out var other)) return other.Label;
        if (Numbered(lower) is { } n) return $"{n.Label} {n.Number}";
        var trimmed = slot.Trim();
        var digits = trimmed.Length - trimmed.Reverse().TakeWhile(char.IsAsciiDigit).Count();
        var word = SplitCamel(trimmed[..digits].Replace('_', ' '));
        return int.TryParse(trimmed[digits..], out var num) ? $"{word} {num}" : word;
    }

    /// <summary>
    /// Sort key that lists slots as the outfitting screen does: hardpoints (largest first), utilities, core internals in
    /// their usual order, optional internals (by number), military, then the rest.
    /// </summary>
    public static (int Group, int Order, int Number) SlotOrder(string slot)
    {
        var lower = slot.Trim().ToLowerInvariant();
        if (OptionalSlot(lower) is { } o) return (3, 0, o.Number);
        if (Array.IndexOf(CoreOrder, lower) is var c and >= 0) return (2, c, 0);
        if (Numbered(lower) is { } n)
        {
            return n.Kind switch
            {
                SlotKind.Hardpoint => (0, -Array.FindIndex(NumberedSlots, s => s.Label == n.Label), n.Number),
                SlotKind.Utility => (1, 0, n.Number),
                SlotKind.Military => (4, 0, n.Number),
                SlotKind.Optional => (5, 0, n.Number),
                _ => (7, 0, n.Number),
            };
        }
        return KindOf(lower) == SlotKind.Cosmetic ? (7, 0, 0) : (6, 0, 0);
    }

    /// <summary>"FSDOptimalMass" → "FSD Optimal Mass".</summary>
    public static string SplitCamel(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length + 4);
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (i > 0 && char.IsUpper(ch) && s[i - 1] != ' ')
            {
                var prev = s[i - 1];
                var nextLower = i + 1 < s.Length && char.IsLower(s[i + 1]);
                if (char.IsLower(prev) || char.IsAsciiDigit(prev) || (char.IsUpper(prev) && nextLower)) sb.Append(' ');
            }
            sb.Append(i == 0 ? char.ToUpperInvariant(ch) : ch);
        }
        return sb.ToString();
    }

    // ---- Loading ------------------------------------------------------------------------------

    [GeneratedRegex(@"\bMk(?=[IVX]+\b)")]
    private static partial Regex MarkPattern();

    /// <summary>"Krait MkII" → "Krait Mk II", "Multi-Cannon" → "Multi-cannon".</summary>
    internal static string Tidy(string name) => MarkPattern().Replace(name.Trim(), "Mk ").Replace("Multi-Cannon", "Multi-cannon");

    private static Dictionary<string, ModuleInfo> Load()
    {
        var table = new Dictionary<string, ModuleInfo>(StringComparer.Ordinal);
        foreach (var row in Rows("outfitting.csv"))
        {
            if (row.Length < 9 || !long.TryParse(row[0], out var id)) continue;
            var symbol = row[1].Trim().ToLowerInvariant();
            var category = row[2].Trim().ToLowerInvariant();
            if (symbol.Length == 0) continue;
            var isHpt = symbol.StartsWith("hpt_", StringComparison.Ordinal);
            var mount = isHpt ? Mount(row[4]) ?? MountOf(symbol) : null;
            int.TryParse(row[7], out var csvClass);
            // Where the item says its size, it wins (the table has a few typos).
            var size = (isHpt ? HardpointSize(symbol) ?? SizeOf(symbol) : SizeOf(symbol)) ?? csvClass;
            var rating = row[8].Trim() is [var r, ..] && char.IsAsciiLetter(r) ? char.ToUpperInvariant(r) : '?';
            var ship = symbol.Contains("_armour_", StringComparison.Ordinal) && row[6].Trim().Length > 0 ? Tidy(row[6]) : null;
            var info = new ModuleInfo(id, symbol, Tidy(row[3]), category, mount, ship, size, rating);
            // MercGear rows reuse a regular module's item: keep the regular one.
            if (!table.TryGetValue(symbol, out var had) || (had.Category == "mercgear" && category != "mercgear")) table[symbol] = info;
        }
        return table;
    }

    private static string? Mount(string s) => s.Trim().ToLowerInvariant() switch
    {
        "fixed" => "Fixed",
        "gimballed" or "gimbal" or "gimbaled" => "Gimballed",
        "turreted" or "turret" => "Turreted",
        _ => null,
    };

    private static string? MountOf(string symbol)
    {
        foreach (var t in symbol.Split('_'))
            if (t is "fixed" or "gimbal" or "turret") return Mount(t);
        return null;
    }

    private static int? SizeOf(string symbol)
    {
        foreach (var t in symbol.Split('_'))
            if (t.StartsWith("size", StringComparison.Ordinal) && int.TryParse(t.AsSpan(4), out var n)) return n;
        return null;
    }

    private static string? Cosmetic(string s)
    {
        if (s.EndsWith("_cockpit", StringComparison.Ordinal)) return "Cockpit";
        if (s.StartsWith("modularcargobaydoor", StringComparison.Ordinal)) return "Cargo Hatch";
        if (s.StartsWith("paintjob_", StringComparison.Ordinal)) return "Paint Job";
        if (s.StartsWith("decal_", StringComparison.Ordinal)) return "Decal";
        if (s.StartsWith("nameplate_", StringComparison.Ordinal)) return "Nameplate";
        if (s.StartsWith("voicepack_", StringComparison.Ordinal)) return "COVAS Voice";
        if (s.StartsWith("weaponcustomisation_", StringComparison.Ordinal)) return "Weapon Colour";
        if (s.StartsWith("enginecustomisation_", StringComparison.Ordinal)) return "Engine Colour";
        if (s.StartsWith("bobble_", StringComparison.Ordinal)) return "Bobblehead";
        if (s.StartsWith("string_lights", StringComparison.Ordinal)) return "String Lights";
        if (s.Contains("_shipkit", StringComparison.Ordinal)) return "Ship Kit";
        if (s == "int_codexscanner") return "Codex Scanner";
        if (s == "int_datalinkscanner") return "Data Link Scanner";
        return null;
    }

    /// <summary>Fallback: "int_newthing_size4_class2" → "4D Newthing".</summary>
    private static string Pretty(string symbol)
    {
        var body = symbol.StartsWith("int_", StringComparison.Ordinal) || symbol.StartsWith("hpt_", StringComparison.Ordinal) ? symbol[4..] : symbol;
        int? size = null, cls = null;
        string? mount = null;
        var words = new List<string>();
        foreach (var t in body.Split('_', StringSplitOptions.RemoveEmptyEntries))
        {
            if (t.StartsWith("size", StringComparison.Ordinal) && int.TryParse(t.AsSpan(4), out var s)) size = s;
            else if (t.StartsWith("class", StringComparison.Ordinal) && int.TryParse(t.AsSpan(5), out var c)) cls = c;
            else if (t is "fixed" or "gimbal" or "turret") mount = Mount(t);
            else if (HardpointSize(t) is { } h) size = h;
            else if (t != "tiny") words.Add(SplitCamel(t));
        }
        var rating = cls is >= 1 and <= 5 ? "EDCBA"[cls.Value - 1] : '?';
        var parts = new List<string>();
        if (size is not null) parts.Add($"{size}{rating}");
        if (mount is not null) parts.Add(mount);
        parts.AddRange(words);
        return string.Join(' ', parts);
    }

    internal static IEnumerable<string[]> Rows(string file)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("EdVektor.Journal.Data." + file);
        if (stream is null) yield break;
        using var reader = new StreamReader(stream);
        reader.ReadLine(); // header
        while (reader.ReadLine() is { } line)
            if (line.Length > 0) yield return CommodityCatalog.Split(line);
    }
}

/// <summary>Ship names by journal symbol ("explorer_nx" → "Caspian Explorer"), from FDevIDs' shipyard table and a few extra.</summary>
public static class ShipCatalog
{
    private static readonly Lazy<Dictionary<string, string>> Names = new(Load);

    /// <summary>SRVs, fighters and hulls the table may not list yet.</summary>
    private static readonly Dictionary<string, string> Extra = new(StringComparer.Ordinal)
    {
        ["empire_fighter"] = "Imperial Fighter", ["federation_fighter"] = "F63 Condor", ["independent_fighter"] = "Taipan Fighter",
        ["gdn_hybrid_fighter_v1"] = "XG7 Trident", ["gdn_hybrid_fighter_v2"] = "XG8 Javelin", ["gdn_hybrid_fighter_v3"] = "XG9 Lance",
        ["testbuggy"] = "SRV Scarab", ["combat_multicrew_srv_01"] = "SRV Scorpion", ["mev_rhino"] = "Rhino MEV", ["lander01"] = "Nomad",
        ["smallcombat01_nx"] = "Kestrel Mk II", ["mediumtransport01"] = "Lynx Highliner", ["explorer_nx"] = "Caspian Explorer",
    };

    private static readonly HashSet<string> LargePad = new(StringComparer.Ordinal)
    {
        "anaconda", "federation_corvette", "cutter", "type7", "type9", "type9_military", "belugaliner", "panthermkii", "explorer_nx",
    };

    private static readonly HashSet<string> SmallPad = new(StringComparer.Ordinal)
    {
        "sidewinder", "eagle", "empire_eagle", "hauler", "adder", "viper", "viper_mkiv", "cobramkiii", "cobramkiv", "cobramkv",
        "diamondback", "diamondbackxl", "dolphin", "vulture", "empire_courier", "smallcombat01_nx",
    };

    /// <summary>The landing pad the ship needs: 'S', 'M' or 'L'; null when not a known ship.</summary>
    public static char? PadOf(string? symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol) || IsNotAShip(symbol)) return null;
        var key = symbol.Trim().ToLowerInvariant();
        return LargePad.Contains(key) ? 'L' : SmallPad.Contains(key) ? 'S' : 'M';
    }

    /// <summary>The ship's name; a readable form of the symbol when unknown.</summary>
    public static string NameOf(string? symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol)) return "";
        var key = symbol.Trim().ToLowerInvariant();
        if (Names.Value.TryGetValue(key, out var n)) return n;
        if (Extra.TryGetValue(key, out var x)) return x;
        return Outfitting.SplitCamel(symbol.Trim().Replace('_', ' '));
    }

    /// <summary>
    /// Not a ship for the hangar: a suit, a taxi or dropship, an SRV, a fighter or the Nomad lander (LoadGame and Loadout
    /// name these when you are on foot, a passenger or driving).
    /// </summary>
    public static bool IsNotAShip(string? symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol)) return true;
        var s = symbol.Trim().ToLowerInvariant();
        if (s.Contains("suit", StringComparison.Ordinal) || s.Contains("taxi", StringComparison.Ordinal)) return true;
        if (s.Contains("dropship", StringComparison.Ordinal) && !s.StartsWith("federation_dropship", StringComparison.Ordinal)) return true;
        return s.StartsWith("lander", StringComparison.Ordinal) || s.Contains("fighter", StringComparison.Ordinal)
            || s is "testbuggy" or "combat_multicrew_srv_01" or "mev_rhino" || s.Contains("srv", StringComparison.Ordinal);
    }

    private static Dictionary<string, string> Load()
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in Outfitting.Rows("shipyard.csv"))
            if (row.Length >= 3 && row[1].Trim().Length > 0) names[row[1].Trim().ToLowerInvariant()] = Outfitting.Tidy(row[2]);
        return names;
    }
}
