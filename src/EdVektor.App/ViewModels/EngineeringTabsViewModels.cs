using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal.Engineering;

namespace EdVektor.App.ViewModels;

/// <summary>Shared bits of the Engineering tabs.</summary>
internal static class Eng
{
    public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string N(long n) => n.ToString("#,0", Inv);

    /// <summary>"3× Graphene" with how many you hold, red when it is too few.</summary>
    public static IReadOnlyList<IngredientChip> Chips(IEnumerable<Ingredient> ingredients, IReadOnlyDictionary<string, int> have) =>
        [.. ingredients.Select(i =>
        {
            var n = have.GetValueOrDefault(i.Symbol);
            return new IngredientChip($"{i.Count}× {i.Name}", N(n), n < i.Count);
        })];

    /// <summary>How many times the recipe can be made from what you hold.</summary>
    public static int Times(IEnumerable<Ingredient> cost, IReadOnlyDictionary<string, int> have)
    {
        var times = int.MaxValue;
        foreach (var i in cost)
            if (i.Count > 0) times = Math.Min(times, have.GetValueOrDefault(i.Symbol) / i.Count);
        return times == int.MaxValue ? 0 : times;
    }

    public static double? Distance((double X, double Y, double Z)? a, (double X, double Y, double Z)? b) =>
        a is { } p && b is { } q ? Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y) + (p.Z - q.Z) * (p.Z - q.Z)) : null;

    /// <summary>A search text kept to letters, digits, spaces, hyphens and apostrophes (at most 40).</summary>
    public static string CleanFilter(string? text) =>
        new string((text ?? "").Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '\'').Take(40).ToArray());
}

// =========================================================================================== Material

/// <summary>Commander › Engineering › Material: every material by kind and trader family, against what the ship can hold.</summary>
public sealed class MaterialTabViewModel : ObservableObject
{
    private const string StateFile = "engineering-material.json";
    private readonly EngineeringService _service;
    private string _filter = "";
    private bool _heldOnly;

    private sealed record Saved(string? Filter, bool HeldOnly);

    public MaterialTabViewModel(EngineeringService service)
    {
        _service = service;
        if (SavedState.Load<Saved>(StateFile) is { } saved)
        {
            _filter = Eng.CleanFilter(saved.Filter);
            _heldOnly = saved.HeldOnly;
        }
        service.Changed += Refresh;
        Refresh();
    }

    public bool IsLoading => !_service.IsReady;
    public bool IsReady => _service.IsReady;

    public string Filter
    {
        get => _filter;
        set
        {
            if (!Set(ref _filter, Eng.CleanFilter(value))) return;
            Save();
            Refresh();
        }
    }

    public bool HeldOnly
    {
        get => _heldOnly;
        set
        {
            if (!Set(ref _heldOnly, value)) return;
            Save();
            Refresh();
        }
    }

    public IReadOnlyList<MaterialKindCard> Kinds { get; private set; } = [];

    public string ListedNote => _service.Tracker.MaterialsListed is { } t
        ? $"As the game listed them {Format.Ago(t)}, with what was collected, traded and spent since. A bar turns yellow when the ship can hold no more."
        : "The game has not listed your materials yet. It does at every start of the game.";

    private void Refresh()
    {
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsReady));
        if (!_service.IsReady) return;
        var have = _service.Tracker.Materials;
        var filter = _filter.Trim();
        var cards = new List<MaterialKindCard>();
        foreach (var kind in new[] { MaterialKind.Raw, MaterialKind.Manufactured, MaterialKind.Encoded })
        {
            var all = Materials.All.Where(m => m.Kind == kind).ToList();
            var total = all.Sum(m => have.GetValueOrDefault(m.Symbol));
            var groups = all
                .Where(m => filter.Length == 0 || m.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || m.Category.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .Where(m => !_heldOnly || have.GetValueOrDefault(m.Symbol) > 0)
                .GroupBy(m => m.Category)
                .Select(g => new MaterialFamily(
                    g.Key,
                    [.. g.OrderBy(m => m.Grade).ThenBy(m => m.Name, StringComparer.Ordinal).Select(m => new MaterialRow(m, have.GetValueOrDefault(m.Symbol)))]))
                .ToList();
            cards.Add(new MaterialKindCard($"{kind}", $"{Eng.N(total)} held", groups));
        }
        Kinds = cards;
        OnPropertyChanged(nameof(Kinds));
        OnPropertyChanged(nameof(ListedNote));
    }

    private void Save() => SavedState.Save(StateFile, new Saved(_filter, _heldOnly));
}

public sealed record MaterialKindCard(string Title, string TotalText, IReadOnlyList<MaterialFamily> Families)
{
    public bool IsEmpty => Families.Count == 0;
}

public sealed record MaterialFamily(string Name, IReadOnlyList<MaterialRow> Rows);

public sealed class MaterialRow(Material m, int count)
{
    public string Name => m.Name;
    public string GradeText => $"G{m.Grade}";
    public string GradeTip => m.GradeName;
    public string CountText => $"{Eng.N(count)} / {Eng.N(m.Cap)}";
    public double Percent => m.Cap == 0 ? 0 : Math.Min(100, 100.0 * count / m.Cap);
    public bool IsFull => count >= m.Cap && m.Cap > 0;
    public bool IsEmpty => count == 0;
}

// =========================================================================================== Engineers

/// <summary>Commander › Engineering › Engineers: every engineer, where they are, what they make and your standing.</summary>
public sealed class EngineersTabViewModel : ObservableObject
{
    private const string StateFile = "engineering-engineers.json";
    private readonly EngineeringService _service;
    private string _show = "all";

    private sealed record Saved(string? Show);

    public EngineersTabViewModel(EngineeringService service)
    {
        _service = service;
        var saved = SavedState.Load<Saved>(StateFile)?.Show;
        _show = saved is "ship" or "foot" ? saved : "all";
        Shows =
        [
            new("All", () => _show == "all", () => Pick("all")),
            new("Ship", () => _show == "ship", () => Pick("ship")),
            new("On foot", () => _show == "foot", () => Pick("foot")),
        ];
        service.Changed += Refresh;
        Refresh();
    }

    public bool IsLoading => !_service.IsReady;
    public bool IsReady => _service.IsReady;

    public IReadOnlyList<SegmentChoice> Shows { get; }
    public IReadOnlyList<EngineerCardRow> Rows { get; private set; } = [];

    public string Note => _service.Tracker.Position is null
        ? "Unlocked first. Where you are is not known yet, so there are no distances."
        : $"Unlocked first, then nearest, from {_service.Tracker.System ?? "where you are"}.";

    private void Pick(string show)
    {
        _show = show;
        SavedState.Save(StateFile, new Saved(show));
        Refresh();
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsReady));
        if (_service.Data is not { } data) return;
        var here = _service.Tracker.Position;
        var standings = _service.Tracker.Engineers;
        var list = data.Engineers.Where(e => _show == "all" || (_show == "foot") == e.OnFoot).ToList();
        Shows[0].Count = data.Engineers.Count;
        Shows[1].Count = data.Engineers.Count(e => !e.OnFoot);
        Shows[2].Count = data.Engineers.Count(e => e.OnFoot);
        foreach (var s in Shows) s.Refresh();
        Rows = [.. list
            .Select(e => (Engineer: e, Standing: standings.GetValueOrDefault(e.Id), Distance: Eng.Distance(here, e.Position)))
            .OrderByDescending(x => x.Standing?.IsUnlocked == true)
            .ThenBy(x => x.Distance ?? double.MaxValue)
            .ThenBy(x => x.Engineer.Name, StringComparer.Ordinal)
            .Select(x => new EngineerCardRow(x.Engineer, x.Standing, x.Distance, data))];
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(Note));
    }
}

public sealed class EngineerCardRow(Engineer e, EngineerStanding? standing, double? distance, EngineeringData data)
{
    public string Name => e.Name;
    public string KindText => e.OnFoot ? "ON FOOT" : "SHIP";
    public bool IsOnFoot => e.OnFoot;
    public string System => e.System;
    public string WhereText => string.Join(" · ", new[] { e.Base, e.Body.Length > 0 ? e.Body : null, e.Region }.Where(x => !string.IsNullOrEmpty(x)));
    public bool NeedsPermit => e.Permit;
    public string DistanceText => distance is { } d ? $"{Eng.N((long)Math.Round(d))} ly" : "";

    public string StatusText => standing is null ? "Not known" : standing.Rank is { } r && standing.IsUnlocked ? $"Unlocked · rank {r}" : standing.Progress;
    public bool IsUnlocked => standing?.IsUnlocked == true;
    public bool IsUnknown => standing is null;

    /// <summary>"Frame Shift Drive G5 · Thrusters G5 · …" or the on-foot modifications.</summary>
    public string Makes => e.OnFoot
        ? string.Join(" · ", e.ModSymbols.Select(m => data.FindMod(m)?.Name ?? m).Distinct())
        : string.Join(" · ", e.ModuleGrades.Select(m => $"{m.Module} G{m.MaxGrade}"));

    /// <summary>What to do next with this engineer: nothing when unlocked, else the step you are at.</summary>
    public string NextStep => standing?.Progress switch
    {
        "Unlocked" => "",
        "Invited" or "Acquainted" => e.Unlock.Length > 0 ? $"Unlock: {e.Unlock}" : "",
        "Barred" => "Barred.",
        _ => string.Join("  ", new[] { e.Meeting.Length > 0 ? $"Invitation: {e.Meeting}" : null, e.Unlock.Length > 0 ? $"Unlock: {e.Unlock}" : null }.Where(x => x is not null)),
    };

    public bool HasNextStep => NextStep.Length > 0;
    public string Tip => string.Join("\n", new[]
    {
        e.Discovery.Length > 0 ? $"Found by: {e.Discovery}" : null,
        e.Reputation.Length > 0 ? $"Standing: {e.Reputation}" : null,
        e.Referral.Length > 0 ? $"Referral: {e.Referral}" : null,
    }.Where(x => x is not null));
}

// =========================================================================================== Gear

/// <summary>Commander › Engineering › Gear: grade upgrades and modifications for suits and hand weapons, against the ship locker.</summary>
public sealed class GearTabViewModel : ObservableObject
{
    private const string StateFile = "engineering-gear.json";
    private readonly EngineeringService _service;
    private string _selected;

    private sealed record Saved(string? Selected);

    public GearTabViewModel(EngineeringService service)
    {
        _service = service;
        var saved = SavedState.Load<Saved>(StateFile)?.Selected;
        _selected = OdysseyItem.Find(saved)?.Symbol ?? OdysseyItem.All[0].Symbol;
        service.Changed += Refresh;
        Refresh();
    }

    public bool IsLoading => !_service.IsReady;
    public bool IsReady => _service.IsReady;

    public IReadOnlyList<GearItemRow> Suits { get; private set; } = [];
    public IReadOnlyList<GearItemRow> Weapons { get; private set; } = [];

    public string Title { get; private set; } = "";
    public string Family { get; private set; } = "";
    public string OwnedText { get; private set; } = "";
    public bool IsOwned { get; private set; }
    public IReadOnlyList<GearUpgradeRow> Upgrades { get; private set; } = [];
    public IReadOnlyList<GearModRow> Mods { get; private set; } = [];

    public string LockerNote => _service.Tracker.LockerListed is { } t
        ? $"Ship locker as the game listed it {Format.Ago(t)}."
        : "The game has not listed your ship locker yet. It does when you log in on foot or open the locker.";

    private void Select(string symbol)
    {
        if (symbol == _selected) return;
        _selected = symbol;
        SavedState.Save(StateFile, new Saved(symbol));
        Refresh();
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsReady));
        if (_service.Data is not { } data) return;
        var grades = _service.Tracker.GearGrades;
        var locker = _service.Tracker.Locker;
        GearItemRow Row(OdysseyItem i) => new(i.Name, grades.TryGetValue(i.Symbol, out var g) ? $"G{g}" : "", i.Symbol == _selected, () => Select(i.Symbol));
        Suits = [.. OdysseyItem.All.Where(i => i.IsSuit).Select(Row)];
        Weapons = [.. OdysseyItem.All.Where(i => !i.IsSuit).Select(Row)];

        var item = OdysseyItem.Find(_selected) ?? OdysseyItem.All[0];
        var owned = grades.TryGetValue(item.Symbol, out var og) ? og : 0;
        Title = item.Name;
        Family = $"{(item.IsSuit ? "Suit" : "Weapon")} · {item.Family}";
        IsOwned = owned > 0;
        OwnedText = owned > 0 ? $"Yours at G{owned}" : "Not owned";
        Upgrades = [.. Enumerable.Range(2, 4).Select(g =>
        {
            var up = data.UpgradeFor(item, g);
            var cost = up?.Cost ?? [];
            return new GearUpgradeRow($"G{g}", item.UpgradeCredits(g) is { } cr ? $"{Eng.N(cr)} CR" : "", Eng.Chips(cost, locker),
                owned >= g, owned + 1 == g, cost.Count > 0 && Eng.Times(cost, locker) > 0);
        })];
        var fitted = _service.Tracker.GearMods.GetValueOrDefault(item.Symbol);
        Mods = [.. data.ModsFor(item).OrderBy(m => m.Name, StringComparer.Ordinal).Select(m => new GearModRow(
            m.Name, Eng.N(m.Credits) + " CR", string.Join(", ", m.Engineers), Eng.Chips(m.Cost, locker),
            fitted?.Contains(m.Symbol) == true, Eng.Times(m.Cost, locker) > 0))];
        foreach (var n in new[] { nameof(Suits), nameof(Weapons), nameof(Title), nameof(Family), nameof(OwnedText), nameof(IsOwned), nameof(Upgrades), nameof(Mods), nameof(LockerNote) })
            OnPropertyChanged(n);
    }
}

public sealed class GearItemRow(string name, string gradeText, bool selected, Action select)
{
    public string Name => name;
    public string GradeText => gradeText;
    public bool IsOwned => gradeText.Length > 0;
    public bool IsSelected => selected;
    public RelayCommand SelectCommand { get; } = new(select);
}

public sealed record GearUpgradeRow(string GradeText, string CreditsText, IReadOnlyList<IngredientChip> Ingredients, bool IsDone, bool IsNext, bool CanMake)
{
    public string StateText => IsDone ? "done" : CanMake ? "in hand" : "";
}

public sealed record GearModRow(string Name, string CreditsText, string Engineers, IReadOnlyList<IngredientChip> Ingredients, bool IsFitted, bool CanMake);

// =========================================================================================== Synthesis

/// <summary>Commander › Engineering › Synthesis: every recipe by family, and how many you can make from what you hold.</summary>
public sealed class SynthesisTabViewModel : ObservableObject
{
    private readonly EngineeringService _service;

    public SynthesisTabViewModel(EngineeringService service)
    {
        _service = service;
        service.Changed += Refresh;
        Refresh();
    }

    public bool IsLoading => !_service.IsReady;
    public bool IsReady => _service.IsReady;
    public IReadOnlyList<SynthesisFamily> Families { get; private set; } = [];

    private void Refresh()
    {
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsReady));
        if (_service.Data is not { } data) return;
        var have = _service.Tracker.Materials;
        Families = [.. data.Synthesis
            .GroupBy(r => r.Family)
            .Select(g => new SynthesisFamily(g.Key, [.. g.OrderBy(r => r.Grade).Select(r =>
            {
                var times = Eng.Times(r.Cost, have);
                return new SynthesisRow(r.GradeName.Length > 0 ? r.GradeName : r.Name, r.Name, r.Effect,
                    times > 0 ? $"can make {Eng.N(times)}" : "short", times > 0, Eng.Chips(r.Cost, have));
            })]))];
        OnPropertyChanged(nameof(Families));
    }
}

public sealed record SynthesisFamily(string Name, IReadOnlyList<SynthesisRow> Recipes);

public sealed record SynthesisRow(string GradeText, string Name, string Effect, string MakeText, bool CanMake, IReadOnlyList<IngredientChip> Ingredients)
{
    public bool HasEffect => Effect.Length > 0;
}
