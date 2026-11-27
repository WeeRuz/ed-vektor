using System.Reflection;
using System.Text.Json;

namespace EdVektor.Journal.Engineering;

/// <summary>One ingredient of a recipe: so many of a material.</summary>
public sealed record Ingredient(string Symbol, int Count)
{
    public string Name => Materials.Find(Symbol)?.Name ?? MicroResources.Find(Symbol)?.Name ?? Symbol;
}

/// <summary>One effect line, e.g. "Optimal Mass +55%" (good).</summary>
public sealed record Effect(string Property, string Value, bool Good);

/// <summary>A ship-module blueprint for one module type.</summary>
/// <param name="Module">Module type, e.g. "Frame Shift Drive".</param>
/// <param name="Symbol">The journal's BlueprintName, e.g. "FSD_LongRange" (compare without case).</param>
/// <param name="Name">The game's name, e.g. "Increased FSD Range".</param>
/// <param name="Grades">One recipe per grade; index 0 is grade 1. Each roll at a grade uses one recipe.</param>
/// <param name="Effects">Effect lines per grade (index 0 is grade 1).</param>
/// <param name="Engineers">Engineers who offer it and the highest grade each offers, best first.</param>
public sealed record Blueprint(
    string Module,
    string Symbol,
    string Name,
    IReadOnlyList<IReadOnlyList<Ingredient>> Grades,
    IReadOnlyList<IReadOnlyList<Effect>> Effects,
    IReadOnlyList<(string Engineer, int MaxGrade)> Engineers)
{
    public int MaxGrade => Grades.Count;

    /// <summary>The recipe for one roll at a grade (1-based); empty when the grade does not exist.</summary>
    public IReadOnlyList<Ingredient> Recipe(int grade) => grade >= 1 && grade <= Grades.Count ? Grades[grade - 1] : [];

    /// <summary>The effect lines at a grade (1-based); empty when the grade does not exist.</summary>
    public IReadOnlyList<Effect> EffectsAt(int grade) => grade >= 1 && grade <= Effects.Count ? Effects[grade - 1] : [];
}

/// <summary>An experimental effect.</summary>
/// <param name="Symbol">The journal's ExperimentalEffect, e.g. "special_fsd_heavy".</param>
/// <param name="Modules">Module types it is for (seeker racks are "Seeker Missile Rack").</param>
public sealed record Experimental(
    string Symbol,
    IReadOnlyList<string> Aliases,
    string Name,
    IReadOnlyList<string> Modules,
    IReadOnlyList<Ingredient> Cost,
    IReadOnlyList<Effect> Effects);

/// <summary>A ship or on-foot engineer and where to find them.</summary>
/// <param name="Body">The body the workshop is on, e.g. "1 A".</param>
/// <param name="Discovery">How you come to know of the engineer.</param>
/// <param name="Meeting">What earns an invitation.</param>
/// <param name="Unlock">What unlocks the workshop (ship engineers).</param>
/// <param name="Reputation">How standing with the engineer grows.</param>
/// <param name="Referral">What the engineer asks before telling you of the next ones.</param>
/// <param name="Modules">Ship engineers: module types offered and the highest grade, best first.</param>
/// <param name="Mods">On-foot engineers: the modifications offered (journal symbols, see <see cref="OdysseyMod"/>).</param>
public sealed record Engineer(
    int Id,
    string Name,
    bool OnFoot,
    string System,
    string Base,
    string Region,
    (double X, double Y, double Z)? Position,
    bool Permit,
    string Meeting,
    string Unlock,
    string Body = "",
    string Discovery = "",
    string Reputation = "",
    string Referral = "",
    IReadOnlyList<(string Module, int MaxGrade)>? Modules = null,
    IReadOnlyList<string>? Mods = null,
    IReadOnlyList<string>? ReferredBy = null)
{
    public IReadOnlyList<(string Module, int MaxGrade)> ModuleGrades => Modules ?? [];
    public IReadOnlyList<string> ModSymbols => Mods ?? [];
}

/// <summary>One synthesis recipe (the journal's Synthesis Name, e.g. "FSD Basic").</summary>
/// <param name="Family">e.g. "FSD Injection".</param>
/// <param name="Grade">1 basic, 2 standard, 3 premium.</param>
/// <param name="Effect">e.g. "+25% Jump Range"; empty for most basic grades.</param>
public sealed record SynthesisRecipe(string Family, string Name, int Grade, string Effect, IReadOnlyList<Ingredient> Cost)
{
    public string GradeName => Grade switch { 1 => "Basic", 2 => "Standard", 3 => "Premium", _ => "" };
}

/// <summary>A grade upgrade of a suit or hand weapon family at Pioneer Supplies.</summary>
/// <param name="Family">Maker: suits "Remlok", "Supratech", "Manticore"; weapons "Kinematic Armaments", "Manticore", "Takada".</param>
/// <param name="Grade">The grade it brings the item to (2 to 5).</param>
public sealed record OdysseyUpgrade(bool IsSuit, string Family, int Grade, IReadOnlyList<Ingredient> Cost);

/// <summary>An on-foot engineer modification.</summary>
/// <param name="Symbol">As in the journal's SuitMods/WeaponMods, e.g. "suit_increasedo2capacity".</param>
/// <param name="Variant">The weapon family the recipe is for; null for every suit or weapon.</param>
public sealed record OdysseyMod(bool IsSuit, string Symbol, string Name, string? Variant, long Credits, IReadOnlyList<Ingredient> Cost, IReadOnlyList<string> Engineers);

/// <summary>
/// The engineering data: ship blueprints, experimentals and engineers. Built from EDEngineer (MIT) and EDDiscovery
/// (Apache 2.0) data, embedded as engineering.json; read once, on first use (see THIRD-PARTY-NOTICES.md).
/// </summary>
public sealed class EngineeringData
{
    private static readonly Lazy<EngineeringData> Shared = new(() => Load(ReadEmbedded()));

    private readonly Dictionary<string, Engineer> _engineersByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<int, Engineer> _engineersById = [];

    public static EngineeringData Instance => Shared.Value;

    public IReadOnlyList<Blueprint> Blueprints { get; }
    public IReadOnlyList<Experimental> Experimentals { get; }
    public IReadOnlyList<Engineer> Engineers { get; }
    public IReadOnlyList<SynthesisRecipe> Synthesis { get; }
    public IReadOnlyList<OdysseyUpgrade> OdysseyUpgrades { get; }
    public IReadOnlyList<OdysseyMod> OdysseyMods { get; }

    /// <summary>Every module type that has blueprints, A to Z.</summary>
    public IReadOnlyList<string> ModuleTypes { get; }

    private EngineeringData(List<Blueprint> blueprints, List<Experimental> experimentals, List<Engineer> engineers,
        List<SynthesisRecipe> synthesis, List<OdysseyUpgrade> upgrades, List<OdysseyMod> mods)
    {
        Blueprints = blueprints;
        Experimentals = experimentals;
        Engineers = engineers;
        Synthesis = synthesis;
        OdysseyUpgrades = upgrades;
        OdysseyMods = mods;
        ModuleTypes = [.. blueprints.Select(b => b.Module).Distinct().Order(StringComparer.Ordinal)];
        foreach (var e in engineers)
        {
            if (e.Id != 0) _engineersById.TryAdd(e.Id, e);
            foreach (var k in EngineerKeys(e.Name)) _engineersByKey.TryAdd(k, e);
        }
    }

    /// <summary>The blueprints for a module type (or a journal item such as "int_hyperdrive_size5_class5").</summary>
    public IReadOnlyList<Blueprint> BlueprintsFor(string moduleOrItem)
    {
        var type = BlueprintModule(ModuleTypes.Contains(moduleOrItem) ? moduleOrItem : ModuleType.Of(moduleOrItem));
        return type is null ? [] : [.. Blueprints.Where(b => b.Module == type)];
    }

    /// <summary>
    /// The blueprint with this journal BlueprintName on a module type or journal item. Older spellings
    /// ("Sensor_Sensor_LightWeight", "AFM_Shielded") are matched on their last word within the module.
    /// </summary>
    public Blueprint? BlueprintFor(string moduleOrItem, string symbol)
    {
        var list = BlueprintsFor(moduleOrItem);
        var s = symbol.Trim();
        return list.FirstOrDefault(b => b.Symbol.Equals(s, StringComparison.OrdinalIgnoreCase))
            ?? list.FirstOrDefault(b => LastWord(b.Symbol).Equals(LastWord(s), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Experimental effects for a module type (missile racks also get the seeker ones).</summary>
    public IReadOnlyList<Experimental> ExperimentalsFor(string moduleType) =>
        [.. Experimentals.Where(x => x.Modules.Any(m => m.Equals(moduleType, StringComparison.OrdinalIgnoreCase)
            || (moduleType == "Missile Rack" && m == "Seeker Missile Rack")))];

    public Experimental? FindExperimental(string? symbol) =>
        string.IsNullOrWhiteSpace(symbol) ? null : Experimentals.FirstOrDefault(x =>
            x.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase) || x.Aliases.Any(a => a.Equals(symbol, StringComparison.OrdinalIgnoreCase)));

    public Engineer? FindEngineer(int id) => _engineersById.GetValueOrDefault(id);

    /// <summary>The upgrade that brings a suit or weapon to a grade (2 to 5).</summary>
    public OdysseyUpgrade? UpgradeFor(OdysseyItem item, int grade) =>
        OdysseyUpgrades.FirstOrDefault(u => u.IsSuit == item.IsSuit && u.Family == item.Family && u.Grade == grade);

    /// <summary>The modifications for a suit or weapon (a weapon gets the recipes for its family, or for every weapon).</summary>
    public IReadOnlyList<OdysseyMod> ModsFor(OdysseyItem item) =>
        [.. OdysseyMods.Where(m => m.IsSuit == item.IsSuit && (m.Variant is null || m.Variant == item.Family))];

    public OdysseyMod? FindMod(string symbol) =>
        OdysseyMods.FirstOrDefault(m => m.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase));

    /// <summary>An engineer by name, also without a nickname or title ("Tod McQuinn", "Bris Dekker").</summary>
    public Engineer? FindEngineer(string name) =>
        EngineerKeys(name).Select(k => _engineersByKey.GetValueOrDefault(k)).FirstOrDefault(e => e is not null);

    /// <summary>The module type blueprints are filed under (seeker racks share the missile-rack blueprints).</summary>
    private static string? BlueprintModule(string? type) => type == "Seeker Missile Rack" ? "Missile Rack" : type;

    private static string LastWord(string symbol) => symbol[(symbol.LastIndexOf('_') + 1)..];

    private static IEnumerable<string> EngineerKeys(string name)
    {
        yield return NameKey(name);
        var noNick = new System.Text.StringBuilder();
        var inQuote = false;
        foreach (var c in name)
        {
            if (c is '\'' or '"') inQuote = !inQuote;
            else if (!inQuote) noNick.Append(c);
        }
        yield return NameKey(noNick.ToString());
        foreach (var title in new[] { "The ", "Colonel ", "Professor " })
            if (name.StartsWith(title, StringComparison.Ordinal)) yield return NameKey(name[title.Length..]);
    }

    private static string NameKey(string s) => new([.. s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);

    private static string ReadEmbedded()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("EdVektor.Journal.Engineering.engineering.json");
        if (stream is null) return "{}";
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Reads the data file (tests can hand in their own).</summary>
    internal static EngineeringData Load(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var blueprints = new List<Blueprint>();
        foreach (var b in Items(root, "blueprints"))
        {
            blueprints.Add(new Blueprint(
                Str(b, "module"), Str(b, "symbol"), Str(b, "name"),
                [.. Items(b, "grades").Select(Ingredients)],
                [.. Items(b, "effects").Select(Effects)],
                [.. Items(b, "engineers").Where(e => e.GetArrayLength() >= 2).Select(e => (e[0].GetString() ?? "", e[1].GetInt32()))]));
        }
        var experimentals = new List<Experimental>();
        foreach (var x in Items(root, "experimentals"))
        {
            experimentals.Add(new Experimental(
                Str(x, "symbol"),
                [.. Items(x, "aliases").Select(a => a.GetString() ?? "")],
                Str(x, "name"),
                [.. Items(x, "modules").Select(a => a.GetString() ?? "")],
                Ingredients(x.TryGetProperty("cost", out var c) ? c : default),
                Effects(x.TryGetProperty("effects", out var ef) ? ef : default)));
        }
        var engineers = new List<Engineer>();
        foreach (var e in Items(root, "engineers"))
        {
            var pos = e.TryGetProperty("pos", out var p) && p.ValueKind == JsonValueKind.Array && p.GetArrayLength() == 3
                ? (p[0].GetDouble(), p[1].GetDouble(), p[2].GetDouble())
                : ((double, double, double)?)null;
            engineers.Add(new Engineer(
                e.TryGetProperty("id", out var id) && id.TryGetInt32(out var i) ? i : 0,
                Str(e, "name"), Str(e, "kind") == "OnFoot", Str(e, "system"), Str(e, "base"), Str(e, "region"),
                pos, e.TryGetProperty("permit", out var permit) && permit.ValueKind == JsonValueKind.True,
                Str(e, "meeting"), Str(e, "unlock"), Str(e, "body"), Str(e, "discovery"), Str(e, "reputation"), Str(e, "referral"),
                [.. Items(e, "modules").Where(m => m.GetArrayLength() >= 2).Select(m => (m[0].GetString() ?? "", m[1].GetInt32()))],
                [.. Items(e, "mods").Select(m => m.GetString() ?? "")],
                [.. Items(e, "referred_by").Select(m => m.GetString() ?? "")]));
        }
        var synthesis = new List<SynthesisRecipe>();
        foreach (var r in Items(root, "synthesis"))
            synthesis.Add(new SynthesisRecipe(Str(r, "family"), Str(r, "name"), r.TryGetProperty("grade", out var g) && g.TryGetInt32(out var gi) ? gi : 0,
                Str(r, "effect"), Ingredients(r.TryGetProperty("cost", out var rc) ? rc : default)));
        var upgrades = new List<OdysseyUpgrade>();
        foreach (var u in Items(root, "odyssey_upgrades"))
            upgrades.Add(new OdysseyUpgrade(Str(u, "kind") == "Suit", Str(u, "family"), u.TryGetProperty("grade", out var ug) && ug.TryGetInt32(out var ugi) ? ugi : 0,
                Ingredients(u.TryGetProperty("cost", out var uc) ? uc : default)));
        var mods = new List<OdysseyMod>();
        foreach (var m in Items(root, "odyssey_mods"))
            mods.Add(new OdysseyMod(Str(m, "kind") == "Suit", Str(m, "symbol"), Str(m, "name"),
                m.TryGetProperty("variant", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null,
                m.TryGetProperty("credits", out var cr) && cr.TryGetInt64(out var crl) ? crl : 0,
                Ingredients(m.TryGetProperty("cost", out var mc) ? mc : default),
                [.. Items(m, "engineers").Select(x => x.GetString() ?? "")]));
        return new EngineeringData(blueprints, experimentals, engineers, synthesis, upgrades, mods);
    }

    private static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray() : [];

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static IReadOnlyList<Ingredient> Ingredients(JsonElement list) =>
        list.ValueKind != JsonValueKind.Array ? [] :
        [.. list.EnumerateArray().Where(i => i.GetArrayLength() >= 2).Select(i => new Ingredient(Materials.Key(i[0].GetString() ?? ""), i[1].GetInt32()))];

    private static IReadOnlyList<Effect> Effects(JsonElement list) =>
        list.ValueKind != JsonValueKind.Array ? [] :
        [.. list.EnumerateArray().Where(i => i.GetArrayLength() >= 3).Select(i => new Effect(i[0].GetString() ?? "", i[1].GetString() ?? "", i[2].ValueKind == JsonValueKind.True))];
}
