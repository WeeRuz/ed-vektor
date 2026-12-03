using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>
/// The Codex tab's collection view, built like the Collection card on Exobiology › Statistics: one card per kind, entries as
/// chips that light up once logged. Biology lists every species there is (by genus) so the gaps show; the other kinds have
/// no full list in the journal, so they show what you have logged.
/// </summary>
public static class CodexCollection
{
    public static CodexCollectionCard Biology(IReadOnlyList<CodexRecord> logged, string search, bool showCard)
    {
        var catalogue = ExobiologyValue.AllSpecies;
        var bySpecies = logged.GroupBy(r => SpeciesOf(r.Name, catalogue), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var q = search.Trim();

        var groups = new List<CodexCollectionGroup>();
        foreach (var genus in catalogue.GroupBy(ExobiologyValue.GenusOf))
        {
            var chips = genus.Where(s => q.Length == 0 || s.Contains(q, StringComparison.OrdinalIgnoreCase) || bySpecies.ContainsKey(s))
                .Select(s => CodexChip.Species(genus.Key, s, bySpecies.GetValueOrDefault(s) ?? []))
                .ToList();
            if (chips.Count > 0) groups.Add(new CodexCollectionGroup(genus.Key, chips, Counted: true));
        }
        // Biology the species list does not know (Thargoid, Guardian and the like): what was logged.
        var known = catalogue.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var others = bySpecies.Where(p => !known.Contains(p.Key)).OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .Select(p => CodexChip.Entry(p.Key, p.Value)).ToList();
        if (others.Count > 0) groups.Add(new CodexCollectionGroup("Other", others, Counted: false));

        var have = groups.Where(g => g.Counted).Sum(g => g.Have);
        var total = groups.Where(g => g.Counted).Sum(g => g.Chips.Count);
        return new CodexCollectionCard("Biology", showCard && groups.Count > 0,
            "Every species there is, by genus. The ones in your codex are lit; ×2 means two colours. Hover for colours and regions, click to copy the system it was last logged in.",
            q.Length == 0 ? $"{have} / {total}" : $"{have} / {total} shown", groups);
    }

    public static CodexCollectionCard Logged(string title, IReadOnlyList<CodexRecord> logged, bool showCard)
    {
        var chips = logged.GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => CodexChip.Entry(g.Key, [.. g])).ToList();
        IReadOnlyList<CodexCollectionGroup> groups = chips.Count == 0 ? [] : [new CodexCollectionGroup("", chips, Counted: false)];
        return new CodexCollectionCard(title, showCard && chips.Count > 0,
            "What you have logged. ×n is how many regions. Hover for where, click to copy the system it was last logged in.",
            $"{chips.Count} logged", groups);
    }

    /// <summary>"Bacterium Acies" for "Bacterium Acies - Cobalt"; "Brain Tree" for "Roseum Brain Tree" when the list has it so.</summary>
    internal static string SpeciesOf(string name, IReadOnlyList<string> catalogue)
    {
        var i = name.LastIndexOf(" - ", StringComparison.Ordinal);
        var species = (i < 0 ? name : name[..i]).Trim();
        if (ExobiologyValue.Of(species) is not null) return catalogue.First(s => s.Equals(species, StringComparison.OrdinalIgnoreCase));
        return catalogue.Where(s => species.Contains(s, StringComparison.OrdinalIgnoreCase)).MaxBy(s => s.Length) ?? species;
    }
}

/// <summary>A card of the collection view: a kind of codex entry.</summary>
public sealed record CodexCollectionCard(string Title, bool IsShown, string Caption, string CountText, IReadOnlyList<CodexCollectionGroup> Groups)
{
    public bool HasGroups => Groups.Count > 0;
    public bool IsBiology => Title == "Biology";
}

/// <summary>A row of a card: a genus with its species, or (no name) everything of one kind.</summary>
public sealed record CodexCollectionGroup(string Name, IReadOnlyList<CodexChip> Chips, bool Counted)
{
    public int Have => Chips.Count(c => c.IsDone);
    public bool HasName => Name.Length > 0;
    public string CountText => Counted ? $"{Have}/{Chips.Count}" : $"{Chips.Count}";
    public bool IsComplete => Counted && Have == Chips.Count;
}

/// <summary>An entry of the collection: lit once it is in your codex.</summary>
public sealed class CodexChip
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private CodexChip(string name, string text, bool done, string tip, string? system)
    {
        Name = name;
        Text = text;
        IsDone = done;
        Tip = tip;
        LastSystem = system;
    }

    public string Name { get; }
    public string Text { get; }
    public bool IsDone { get; }
    public string Tip { get; }

    /// <summary>The system it was last logged in; a click copies it.</summary>
    public string? LastSystem { get; }

    internal static CodexChip Species(string genus, string species, IReadOnlyList<CodexRecord> logged)
    {
        var shortName = species.StartsWith(genus + " ", StringComparison.OrdinalIgnoreCase) ? species[(genus.Length + 1)..]
            : species.EndsWith(" " + genus, StringComparison.OrdinalIgnoreCase) ? species[..^(genus.Length + 1)] : species;
        var colours = logged.Select(r => ColourOf(r.Name)).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        var tip = $"{species} · {Format.CreditsShort(ExobiologyValue.Of(species) ?? 0)}"
            + (logged.Count == 0 ? "\nNot in your codex yet"
                : (colours.Count > 0 ? "\nColours: " + string.Join(", ", colours) : "") + Where(logged));
        return new CodexChip(species, colours.Count > 1 ? $"{shortName} ×{colours.Count}" : shortName, logged.Count > 0, tip,
            logged.Count == 0 ? null : logged.MaxBy(r => r.Timestamp)!.System);
    }

    internal static CodexChip Entry(string name, IReadOnlyList<CodexRecord> logged)
    {
        var regions = logged.Select(r => r.Region).Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        return new CodexChip(name, regions > 1 ? $"{name} ×{regions}" : name, true, name + Where(logged),
            logged.MaxBy(r => r.Timestamp)?.System);
    }

    private static string Where(IReadOnlyList<CodexRecord> logged)
    {
        var first = logged.MinBy(r => r.Timestamp)!;
        var last = logged.MaxBy(r => r.Timestamp)!;
        var regions = logged.Where(r => r.Region.Length > 0).GroupBy(r => r.Region, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Key + (g.Any(r => r.IsNew) ? " (new)" : "")).ToList();
        return $"\nFirst logged {first.Timestamp.ToLocalTime().ToString("yyyy-MM-dd", Inv)} in {first.System}"
            + (logged.Count > 1 ? $"\nLast logged in {last.System}" : "")
            + (regions.Count > 0 ? $"\n{(regions.Count == 1 ? "Region" : "Regions")}: " + string.Join(", ", regions) : "");
    }

    /// <summary>"Teal" from "Fonticulua Campestris - Teal".</summary>
    private static string? ColourOf(string name)
    {
        var i = name.LastIndexOf(" - ", StringComparison.Ordinal);
        return i < 0 ? null : name[(i + 3)..].Trim() is { Length: > 0 } c ? c : null;
    }
}
