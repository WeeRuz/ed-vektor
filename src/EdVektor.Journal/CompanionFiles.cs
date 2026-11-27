using System.Globalization;
using System.Text.Json;

namespace EdVektor.Journal;

/// <summary>One of the files the game rewrites next to the journal (Status.json, Market.json …).</summary>
/// <param name="Name">File name, e.g. "Status.json".</param>
/// <param name="About">What the game writes there, in one line.</param>
public sealed record CompanionFileInfo(string Name, string About);

/// <summary>A key and its value, for the readable view.</summary>
public sealed record CompanionField(string Key, string Value);

/// <summary>One element of the file's main list (route jumps, commodities, modules …), as one line.</summary>
public sealed record CompanionItem(string Label, string Details);

/// <summary>A companion file's content, ready to show.</summary>
/// <param name="Summary">One line on what the file says now.</param>
/// <param name="Fields">Top-level values (lists only as a count). Status flags are spelled out.</param>
/// <param name="ListName">Name of the main list, e.g. "Items"; null if the file has none.</param>
/// <param name="Items">The main list, one line per element.</param>
/// <param name="Json">The content, indented.</param>
public sealed record CompanionContent(
    string Summary,
    IReadOnlyList<CompanionField> Fields,
    string? ListName,
    IReadOnlyList<CompanionItem> Items,
    string Json,
    bool IsReadable = true)
{
    public static readonly CompanionContent Empty = new("Empty file", [], null, [], "");
}

/// <summary>The companion files and how to read them. Never throws on unexpected content.</summary>
public static class CompanionFiles
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    // Shown to a person, not sent anywhere: keep ' and & as they are instead of \u0027.
    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Every companion file, in the order shown.</summary>
    public static readonly IReadOnlyList<CompanionFileInfo> All =
    [
        new("Status.json", "Ship and on-foot status, rewritten several times a second while you play."),
        new("NavRoute.json", "The route plotted in the galaxy map."),
        new("Cargo.json", "What is in the cargo hold (or the SRV's)."),
        new("ModulesInfo.json", "Modules fitted to the current ship, with power draw and priority."),
        new("Market.json", "Commodity prices at the last market you opened."),
        new("Outfitting.json", "Modules for sale at the last outfitting you opened."),
        new("Shipyard.json", "Ships for sale at the last shipyard you opened."),
        new("Backpack.json", "What your suit carries on foot."),
        new("ShipLocker.json", "Items, components, consumables and data in the ship locker."),
        new("FCMaterials.json", "Materials traded at the last fleet carrier bar you opened."),
    ];

    // Status.json "Flags" and "Flags2", bit by bit (from the game's journal documentation).
    private static readonly string[] Flags1 =
    [
        "Docked", "Landed", "Landing gear down", "Shields up", "Supercruise", "Flight assist off",
        "Hardpoints deployed", "In wing", "Lights on", "Cargo scoop deployed", "Silent running", "Scooping fuel",
        "SRV handbrake", "SRV turret view", "SRV turret retracted", "SRV drive assist", "FSD mass locked",
        "FSD charging", "FSD cooldown", "Low fuel", "Overheating", "Has lat/long", "In danger",
        "Being interdicted", "In main ship", "In fighter", "In SRV", "HUD in analysis mode", "Night vision",
        "Altitude from average radius", "FSD jump", "SRV high beam",
    ];

    private static readonly string[] Flags2 =
    [
        "On foot", "In taxi", "In multicrew", "On foot in station", "On foot on planet", "Aim down sight",
        "Low oxygen", "Low health", "Cold", "Hot", "Very cold", "Very hot", "Glide mode", "On foot in hangar",
        "On foot social space", "On foot exterior", "Breathable atmosphere", "Telepresence multicrew",
        "Physical multicrew", "FSD hyperdrive charging",
    ];

    /// <summary>Names of the bits set in a Status.json flags value.</summary>
    public static IReadOnlyList<string> FlagNames(long value, bool second)
    {
        var names = second ? Flags2 : Flags1;
        var result = new List<string>();
        for (var bit = 0; bit < 64; bit++)
        {
            if ((value & (1L << bit)) == 0) continue;
            result.Add(bit < names.Length ? names[bit] : $"Bit {bit}");
        }
        return result;
    }

    /// <summary>Reads a file's text into a <see cref="CompanionContent"/>. Bad JSON is shown as it is.</summary>
    public static CompanionContent Parse(string name, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return CompanionContent.Empty;
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var json = JsonSerializer.Serialize(root, Pretty);
            if (root.ValueKind != JsonValueKind.Object) return new("Not a JSON object", [], null, [], json);

            var list = MainList(root);
            return new CompanionContent(
                Summary(name, root),
                Fields(root),
                list?.Name,
                list is { } l ? Items(l.Value) : [],
                json);
        }
        catch (JsonException)
        {
            // The game can be half-way through rewriting the file; show the text and try again next time.
            return new CompanionContent("Not readable right now (the game may be writing it)", [], null, [], text, IsReadable: false);
        }
    }

    // ---- One-line summaries ----

    private static string Summary(string name, JsonElement e)
    {
        var text = name switch
        {
            "Status.json" => StatusSummary(e),
            "NavRoute.json" => Count(e, "Route") is var n and > 0
                ? $"{Plural(n - 1, "jump", "jumps")} to {Last(e, "Route", "StarSystem")}"
                : "No route plotted",
            "Cargo.json" => $"{Plural((int)(Num(e, "Count") ?? 0), "tonne", "tonnes")}, {Plural(Count(e, "Inventory"), "kind", "kinds")}"
                            + Wrap(" (", Str(e, "Vessel"), ")"),
            "ModulesInfo.json" => Plural(Count(e, "Modules"), "module", "modules"),
            "Market.json" => Station(e) + Plural(Count(e, "Items"), "commodity", "commodities"),
            "Outfitting.json" => Station(e) + Plural(Count(e, "Items"), "module", "modules") + " for sale",
            "Shipyard.json" => Station(e) + Plural(Count(e, "PriceList"), "ship", "ships") + " for sale",
            "Backpack.json" or "ShipLocker.json" => Plural(Stored(e), "item", "items"),
            "FCMaterials.json" => Wrap("", Str(e, "CarrierName"), ": ") + Plural(Count(e, "Items"), "material", "materials"),
            _ => null,
        };
        return text ?? Str(e, "event") ?? "";
    }

    private static string StatusSummary(JsonElement e)
    {
        var flags = (long)(Num(e, "Flags") ?? 0);
        var flags2 = (long)(Num(e, "Flags2") ?? 0);
        if (flags == 0 && flags2 == 0) return "Not in the game";
        string[] important =
        [
            "Docked", "Landed", "Supercruise", "FSD jump", "In SRV", "In fighter", "On foot", "In taxi",
            "Being interdicted", "In danger", "Low fuel", "Overheating", "Scooping fuel",
        ];
        var set = FlagNames(flags, false).Concat(FlagNames(flags2, true)).ToHashSet();
        var shown = important.Where(set.Contains).Take(3).ToList();
        if (shown.Count == 0) shown.Add(set.Contains("In main ship") ? "In normal space" : "In the game");
        var fuel = e.TryGetProperty("Fuel", out var f) && Num(f, "FuelMain") is { } main ? $", fuel {main.ToString("0.#", Inv)} t" : "";
        return string.Join(", ", shown) + fuel;
    }

    private static string Station(JsonElement e) => Wrap("", Str(e, "StationName"), ": ");

    /// <summary>Total count of everything in Backpack / ShipLocker (they have several lists).</summary>
    private static int Stored(JsonElement e)
    {
        var total = 0;
        foreach (var p in e.EnumerateObject())
        {
            if (p.Value.ValueKind != JsonValueKind.Array) continue;
            foreach (var item in p.Value.EnumerateArray()) total += (int)(Num(item, "Count") ?? 1);
        }
        return total;
    }

    // ---- Readable fields ----

    private static IReadOnlyList<CompanionField> Fields(JsonElement root)
    {
        var fields = new List<CompanionField>();
        foreach (var p in root.EnumerateObject())
        {
            switch (p.Value.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var q in p.Value.EnumerateObject())
                        fields.Add(new($"{p.Name} › {q.Name}", Scalar(q.Value)));
                    break;
                case JsonValueKind.Array when !HasObjects(p.Value):
                    // Short lists of plain values (Status.json "Pips": [4,8,0]) are shown as they are.
                    fields.Add(new(p.Name, p.Value.GetArrayLength() == 0 ? "none"
                        : string.Join(", ", p.Value.EnumerateArray().Take(20).Select(Scalar))
                          + (p.Value.GetArrayLength() > 20 ? " …" : "")));
                    break;
                case JsonValueKind.Array:
                    fields.Add(new(p.Name, Plural(p.Value.GetArrayLength(), "entry", "entries")));
                    break;
                default:
                    fields.Add(new(p.Name, Scalar(p.Value)));
                    break;
            }
            if (p.Name is "Flags" or "Flags2" && p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt64(out var bits))
            {
                var names = FlagNames(bits, p.Name == "Flags2");
                fields.Add(new($"{p.Name} set", names.Count == 0 ? "none" : string.Join(", ", names)));
            }
        }
        return fields;
    }

    private static bool HasObjects(JsonElement array) =>
        array.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.Object);

    /// <summary>The longest top-level array of objects (route jumps, commodities …).</summary>
    private static (string Name, JsonElement Value)? MainList(JsonElement root)
    {
        (string Name, JsonElement Value)? best = null;
        foreach (var p in root.EnumerateObject())
        {
            if (p.Value.ValueKind != JsonValueKind.Array || !HasObjects(p.Value)) continue;
            if (best is null || p.Value.GetArrayLength() > best.Value.Value.GetArrayLength()) best = (p.Name, p.Value);
        }
        return best;
    }

    private static readonly string[] LabelKeys =
    [
        "Name_Localised", "Type_Localised", "ShipType_Localised", "StarSystem", "Name", "Type", "ShipType", "Item", "Slot",
    ];

    private static IReadOnlyList<CompanionItem> Items(JsonElement list)
    {
        var items = new List<CompanionItem>(list.GetArrayLength());
        foreach (var e in list.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object)
            {
                items.Add(new(Scalar(e), ""));
                continue;
            }
            var labelKey = LabelKeys.FirstOrDefault(k => Str(e, k) is not null);
            var label = labelKey is null ? "" : Str(e, labelKey)!;
            var labelBase = labelKey?.Replace("_Localised", "");
            // "Category" next to "Category_Localised": show the localised text under the plain name.
            var details = e.EnumerateObject()
                .Where(p => p.Value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
                .Where(p => p.Name != "id" && p.Name != labelKey && p.Name != labelBase)
                .Where(p => !e.TryGetProperty(p.Name + "_Localised", out _))
                .Take(5)
                .Select(p => $"{p.Name.Replace("_Localised", "")} {Scalar(p.Value)}");
            items.Add(new(label, string.Join(" · ", details)));
        }
        return items;
    }

    // ---- Helpers ----

    private static string Scalar(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => v.GetString() ?? "",
        JsonValueKind.Number => v.TryGetInt64(out var i) ? i.ToString("#,0", Inv) : v.GetDouble().ToString("0.###", Inv),
        JsonValueKind.True => "yes",
        JsonValueKind.False => "no",
        JsonValueKind.Null => "—",
        JsonValueKind.Array => Plural(v.GetArrayLength(), "entry", "entries"),
        _ => "{…}",
    };

    private static string? Str(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
        && v.GetString() is { Length: > 0 } s ? s : null;

    private static double? Num(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static int Count(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array ? v.GetArrayLength() : 0;

    private static string? Last(JsonElement e, string list, string key)
    {
        if (!e.TryGetProperty(list, out var v) || v.ValueKind != JsonValueKind.Array || v.GetArrayLength() == 0) return null;
        return Str(v[v.GetArrayLength() - 1], key);
    }

    private static string Plural(int n, string one, string many) => $"{n.ToString("#,0", Inv)} {(n == 1 ? one : many)}";

    private static string Wrap(string before, string? value, string after) => value is null ? "" : before + value + after;
}
