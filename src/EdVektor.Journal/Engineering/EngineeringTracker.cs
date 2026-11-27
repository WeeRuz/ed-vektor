using System.Text.Json;

namespace EdVektor.Journal.Engineering;

/// <summary>Where you stand with an engineer: "Known", "Invited", "Acquainted", "Unlocked" or "Barred".</summary>
public sealed record EngineerStanding(int Id, string Name, string Progress, int? Rank)
{
    public bool IsUnlocked => Progress.Equals("Unlocked", StringComparison.OrdinalIgnoreCase);
}

/// <summary>One engineered (or engineerable) module on the ship you fly.</summary>
/// <param name="Slot">The journal's slot, e.g. "FrameShiftDrive", "MediumHardpoint2".</param>
/// <param name="Item">The journal's item, e.g. "int_hyperdrive_overcharge_size5_class5".</param>
/// <param name="Blueprint">The journal's BlueprintName; null when the module is not engineered.</param>
public sealed record ShipModule(string Slot, string Item, string? Blueprint, int Level, double Quality, string? Experimental);

/// <summary>
/// Follows what engineering needs from the journal: the materials you hold, your standing with the engineers, where
/// you are and how the ship you fly is engineered. The Materials event (at every game start) gives the full counts;
/// collecting, trading, crafting, synthesis and the rest move them in between.
/// </summary>
public sealed class EngineeringTracker
{
    public static readonly IReadOnlySet<string> Events = new HashSet<string>(StringComparer.Ordinal)
    {
        "Materials", "MaterialCollected", "MaterialDiscarded", "MaterialTrade", "EngineerCraft", "Synthesis",
        "TechnologyBroker", "EngineerContribution", "MissionCompleted", "ScientificResearch",
        "EngineerProgress", "Location", "FSDJump", "CarrierJump", "Loadout",
        "ShipLocker", "ShipLockerMaterials", "BuySuit", "BuyWeapon", "UpgradeSuit", "UpgradeWeapon", "SuitLoadout", "CreateSuitLoadout",
    };

    private readonly Dictionary<string, int> _materials = new(StringComparer.Ordinal);
    private readonly Dictionary<int, EngineerStanding> _engineers = [];
    private List<ShipModule> _modules = [];
    private readonly Dictionary<string, int> _locker = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _gearGrades = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _gearMods = new(StringComparer.Ordinal);

    /// <summary>On-foot goods in the ship locker, by lower-case symbol (from the last full ShipLocker list).</summary>
    public IReadOnlyDictionary<string, int> Locker => _locker;

    /// <summary>When the locker was last listed in full (null: never).</summary>
    public DateTimeOffset? LockerListed { get; private set; }

    /// <summary>The highest grade seen of each suit and weapon you own, by item symbol ("utilitysuit").</summary>
    public IReadOnlyDictionary<string, int> GearGrades => _gearGrades;

    /// <summary>Modifications seen fitted on each suit or weapon you own, by item symbol.</summary>
    public IReadOnlyDictionary<string, HashSet<string>> GearMods => _gearMods;

    /// <summary>Materials held, by lower-case symbol.</summary>
    public IReadOnlyDictionary<string, int> Materials => _materials;

    /// <summary>When the game last listed every material (null: never, so the counts are only what was seen since).</summary>
    public DateTimeOffset? MaterialsListed { get; private set; }

    /// <summary>Your standing with each engineer the game has told you about, by engineer id.</summary>
    public IReadOnlyDictionary<int, EngineerStanding> Engineers => _engineers;

    /// <summary>Where you are (StarPos), null until the journal has said.</summary>
    public (double X, double Y, double Z)? Position { get; private set; }

    public string? System { get; private set; }

    /// <summary>The ship you fly: its type ("python") and the name you gave it.</summary>
    public string? ShipType { get; private set; }
    public string? ShipName { get; private set; }

    /// <summary>The modules of the ship you fly (from the last Loadout), with how they are engineered.</summary>
    public IReadOnlyList<ShipModule> Modules => _modules;

    public int Count(string symbol) => _materials.TryGetValue(Engineering.Materials.Key(symbol), out var n) ? n : 0;

    /// <summary>Takes one journal event; true when it changed something.</summary>
    public bool Observe(string eventName, DateTimeOffset timestamp, JsonElement e)
    {
        switch (eventName)
        {
            case "Materials":
                _materials.Clear();
                foreach (var list in new[] { "Raw", "Manufactured", "Encoded" })
                    foreach (var m in Items(e, list))
                        if (Str(m, "Name") is { } name) _materials[Engineering.Materials.Key(name)] = Int(m, "Count");
                MaterialsListed = timestamp;
                return true;
            case "MaterialCollected":
                return Add(Str(e, "Name"), Int(e, "Count"));
            case "MaterialDiscarded":
                return Add(Str(e, "Name"), -Int(e, "Count"));
            case "MaterialTrade":
            {
                var changed = false;
                if (e.TryGetProperty("Paid", out var paid)) changed |= Add(Str(paid, "Material"), -Int(paid, "Quantity"));
                if (e.TryGetProperty("Received", out var got)) changed |= Add(Str(got, "Material"), Int(got, "Quantity"));
                return changed;
            }
            case "EngineerCraft":
            {
                var changed = Spend(e, "Ingredients");
                if (Str(e, "Slot") is { } slot && Str(e, "BlueprintName") is { } bp)
                {
                    var i = _modules.FindIndex(m => m.Slot.Equals(slot, StringComparison.OrdinalIgnoreCase));
                    if (i >= 0)
                    {
                        _modules[i] = _modules[i] with
                        {
                            Blueprint = bp,
                            Level = Int(e, "Level"),
                            Quality = Dbl(e, "Quality"),
                            Experimental = Str(e, "ApplyExperimentalEffect") ?? Str(e, "ExperimentalEffect") ?? _modules[i].Experimental,
                        };
                        changed = true;
                    }
                }
                return changed;
            }
            case "Synthesis":
                return Spend(e, "Materials");
            case "TechnologyBroker":
                return Spend(e, "Materials");
            case "EngineerContribution":
                return Str(e, "Type") == "Materials" && Add(Str(e, "Material"), -Int(e, "Quantity"));
            case "ScientificResearch":
                return Add(Str(e, "Name"), -Int(e, "Count"));
            case "MissionCompleted":
            {
                var changed = false;
                foreach (var m in Items(e, "MaterialsReward")) changed |= Add(Str(m, "Name"), Int(m, "Count"));
                return changed;
            }
            case "EngineerProgress":
            {
                var any = false;
                foreach (var g in Items(e, "Engineers")) any |= Standing(g);
                if (e.TryGetProperty("EngineerID", out _)) any |= Standing(e);
                return any;
            }
            case "Location" or "FSDJump" or "CarrierJump":
                if (e.TryGetProperty("StarPos", out var sp) && sp.ValueKind == JsonValueKind.Array && sp.GetArrayLength() == 3)
                    Position = (sp[0].GetDouble(), sp[1].GetDouble(), sp[2].GetDouble());
                System = Str(e, "StarSystem") ?? System;
                return true;
            case "ShipLocker" or "ShipLockerMaterials":
                return ApplyLocker(e, timestamp);
            case "BuySuit" or "BuyWeapon" or "UpgradeSuit" or "UpgradeWeapon":
            {
                var name = Str(e, "Name");
                var grade = e.TryGetProperty("Class", out _) ? Int(e, "Class") : OdysseyItem.ClassOf(name) ?? 1;
                return Gear(name, grade, []);
            }
            case "SuitLoadout" or "CreateSuitLoadout":
            {
                var changed = Gear(Str(e, "SuitName"), OdysseyItem.ClassOf(Str(e, "SuitName")) ?? 1, Strings(e, "SuitMods"));
                foreach (var m in Items(e, "Modules"))
                    changed |= Gear(Str(m, "ModuleName"), m.TryGetProperty("Class", out _) ? Int(m, "Class") : 1, Strings(m, "WeaponMods"));
                return changed;
            }
            case "Loadout":
                ShipType = Str(e, "Ship");
                ShipName = Str(e, "ShipName");
                _modules = [.. Items(e, "Modules").Select(Module).Where(m => m is not null).Select(m => m!)];
                return true;
        }
        return false;
    }

    /// <summary>
    /// Takes a full list of the ship locker (a ShipLocker event or ShipLocker.json). A ShipLocker event without the
    /// lists only says the file was written; it changes nothing here. Older lists than the one held are ignored.
    /// </summary>
    public bool ApplyLocker(JsonElement e, DateTimeOffset timestamp)
    {
        if (!e.TryGetProperty("Items", out var first) || first.ValueKind != JsonValueKind.Array) return false;
        if (LockerListed is { } had && timestamp < had) return false;
        _locker.Clear();
        foreach (var list in new[] { "Items", "Components", "Consumables", "Data" })
            foreach (var m in Items(e, list))
                if (Str(m, "Name") is { } name)
                {
                    var key = Engineering.Materials.Key(name);
                    _locker[key] = (_locker.TryGetValue(key, out var n) ? n : 0) + Int(m, "Count");
                }
        LockerListed = timestamp;
        return true;
    }

    private bool Gear(string? name, int grade, IEnumerable<string> mods)
    {
        if (OdysseyItem.Find(name) is not { } item) return false;
        _gearGrades[item.Symbol] = Math.Max(grade, _gearGrades.TryGetValue(item.Symbol, out var g) ? g : 0);
        if (!_gearMods.TryGetValue(item.Symbol, out var set)) _gearMods[item.Symbol] = set = new(StringComparer.OrdinalIgnoreCase);
        foreach (var m in mods) set.Add(m);
        return true;
    }

    private static IEnumerable<string> Strings(JsonElement e, string name) =>
        Items(e, name).Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!);

    private static ShipModule? Module(JsonElement m)
    {
        if (Str(m, "Slot") is not { } slot || Str(m, "Item") is not { } item) return null;
        if (!m.TryGetProperty("Engineering", out var eng) || eng.ValueKind != JsonValueKind.Object)
            return new ShipModule(slot, item, null, 0, 0, null);
        return new ShipModule(slot, item, Str(eng, "BlueprintName"), Int(eng, "Level"), Dbl(eng, "Quality"), Str(eng, "ExperimentalEffect"));
    }

    private bool Standing(JsonElement g)
    {
        if (!g.TryGetProperty("EngineerID", out var idEl) || !idEl.TryGetInt32(out var id)) return false;
        var rank = g.TryGetProperty("Rank", out var r) && r.TryGetInt32(out var rk) ? rk : (int?)null;
        var old = _engineers.GetValueOrDefault(id);
        _engineers[id] = new EngineerStanding(id, Str(g, "Engineer") ?? old?.Name ?? "", Str(g, "Progress") ?? old?.Progress ?? "Known", rank ?? old?.Rank);
        return true;
    }

    private bool Spend(JsonElement e, string list)
    {
        var changed = false;
        foreach (var m in Items(e, list)) changed |= Add(Str(m, "Name"), -Int(m, "Count"));
        return changed;
    }

    private bool Add(string? symbol, int delta)
    {
        if (string.IsNullOrWhiteSpace(symbol) || delta == 0) return false;
        var key = Engineering.Materials.Key(symbol);
        // Only materials are kept: rewards and broker costs also name commodities and on-foot goods.
        if (Engineering.Materials.Find(key) is null) return false;
        _materials[key] = Math.Max(0, (_materials.TryGetValue(key, out var n) ? n : 0) + delta);
        return true;
    }

    private static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? (v.TryGetInt32(out var i) ? i : (int)Math.Round(v.GetDouble())) : 0;

    private static double Dbl(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
}
