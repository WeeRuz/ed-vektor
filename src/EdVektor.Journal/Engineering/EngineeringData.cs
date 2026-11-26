using System.Reflection;
using System.Text.Json;

namespace EdVektor.Journal.Engineering;

/// <summary>One ingredient of a recipe: so many of a material.</summary>
public sealed record Ingredient(string Symbol, int Count)
{
    public string Name => Materials.NameOf(Symbol);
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
    string Unlock);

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

    /// <summary>Every module type that has blueprints, A to Z.</summary>
    public IReadOnlyList<string> ModuleTypes { get; }

    private EngineeringData(List<Blueprint> blueprints, List<Experimental> experimentals, List<Engineer> engineers)
    {
        Blueprints = blueprints;
        Experimentals = experimentals;
        Engineers = engineers;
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
                Str(e, "meeting"), Str(e, "unlock")));
        }
        return new EngineeringData(blueprints, experimentals, engineers);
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
