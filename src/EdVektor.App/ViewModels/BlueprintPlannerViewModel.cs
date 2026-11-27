using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal.Engineering;

namespace EdVektor.App.ViewModels;

/// <summary>A blueprint wanted: one module type, one blueprint, a span of grades, rolls per grade and maybe an experimental.</summary>
/// <param name="For">What it is for when it came from the ship ("Frame Shift Drive 5A"); null for a plain module type.</param>
public sealed record WishItem(string Module, string Blueprint, int From, int To, int Rolls, string? Experimental, string? For = null);

/// <summary>
/// Commander › Engineering › Blueprint: pick a module and a blueprint, see each grade's recipe against what you hold
/// and which engineers make it (nearest first); put it on the wishlist. The wishlist adds up into a shopping list, and
/// the material trader plan says what to trade for what you lack. The form and the wishlist are kept between runs.
/// </summary>
public sealed class BlueprintPlannerViewModel : ObservableObject
{
    private const string StateFile = "engineering-blueprint.json";
    private const int MaxRolls = 20;
    private const int MaxWishes = 200;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly EngineeringService _service;
    private readonly List<WishItem> _wishes;
    private string? _module;
    private string? _blueprint;
    private int _from = 1;
    private int _to = 5;
    private int _rolls = 3;
    private string _rollsText = "3";
    private ExperimentalChoice? _experimental;
    private string? _experimentalSymbol;
    private bool _crossCategory = true;
    private IReadOnlyList<string> _modules = [];

    private sealed record Saved(string? Module, string? Blueprint, int From, int To, int Rolls, string? Experimental, bool CrossCategory, List<WishItem>? Wishlist);

    public BlueprintPlannerViewModel(EngineeringService service)
    {
        _service = service;
        var saved = SavedState.Load<Saved>(StateFile);
        _wishes = saved?.Wishlist?.Where(w => !string.IsNullOrWhiteSpace(w.Module) && !string.IsNullOrWhiteSpace(w.Blueprint)).Take(MaxWishes).ToList() ?? [];
        if (saved is not null)
        {
            _module = saved.Module;
            _blueprint = saved.Blueprint;
            _from = Math.Clamp(saved.From, 1, 5);
            _to = Math.Clamp(saved.To, _from, 5);
            _rolls = Math.Clamp(saved.Rolls, 1, MaxRolls);
            _rollsText = _rolls.ToString(Inv);
            _experimentalSymbol = saved.Experimental;
            _crossCategory = saved.CrossCategory;
        }
        _module ??= "Frame Shift Drive";
        AddCommand = new RelayCommand(AddWish);
        ClearCommand = new RelayCommand(() =>
        {
            _wishes.Clear();
            Save();
            RefreshWishes();
        });
        service.Changed += Refresh;
        Refresh();
    }

    public bool IsLoading => !_service.IsReady;
    public bool IsReady => _service.IsReady;

    // ---- Picking a blueprint --------------------------------------------------------------

    public IReadOnlyList<string> Modules { get => _modules; private set => Set(ref _modules, value); }

    public string? SelectedModule
    {
        get => _module;
        set
        {
            if (value is null || value == _module) return;
            _module = value;
            _blueprint = null;
            _experimentalSymbol = null;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedModuleIndex));
            Save();
            RefreshBlueprints();
        }
    }

    /// <summary>The picked module as a place in <see cref="Modules"/> (what the list box binds to).</summary>
    public int SelectedModuleIndex
    {
        get => _module is null ? -1 : IndexOf(Modules, _module);
        set
        {
            if (value >= 0 && value < Modules.Count) SelectedModule = Modules[value];
        }
    }

    private static int IndexOf(IReadOnlyList<string> list, string item)
    {
        for (var i = 0; i < list.Count; i++)
            if (list[i] == item) return i;
        return -1;
    }

    public IReadOnlyList<BlueprintChoice> Blueprints { get; private set; } = [];

    public bool HasBlueprint => Current is not null;
    public bool HasNoBlueprint => IsReady && Current is null;

    public string BlueprintName => Current?.Name ?? "";
    public string BlueprintModule => Current?.Module ?? "";

    public IReadOnlyList<GradeRow> Grades { get; private set; } = [];
    public IReadOnlyList<EffectRow> Effects { get; private set; } = [];
    public string EffectsTitle => $"Effects at grade {_to}";
    public IReadOnlyList<EngineerRow> Engineers { get; private set; } = [];
    public string EngineersNote => _service.Tracker.Position is null
        ? "Where you are is not known yet, so the engineers are not in order of distance."
        : $"Nearest first, from {_service.Tracker.System ?? "where you are"}. Green: unlocked.";

    public IReadOnlyList<SegmentChoice> FromChoices { get; private set; } = [];
    public IReadOnlyList<SegmentChoice> ToChoices { get; private set; } = [];

    /// <summary>Rolls planned at every grade. Only digits are kept; 1 to 20.</summary>
    public string RollsText
    {
        get => _rollsText;
        set
        {
            var digits = new string((value ?? "").Where(char.IsAsciiDigit).Take(2).ToArray());
            Set(ref _rollsText, digits);
            if (int.TryParse(digits, Inv, out var n) && n >= 1)
            {
                var rolls = Math.Min(n, MaxRolls);
                if (rolls == _rolls) return;
                _rolls = rolls;
                Save();
                RefreshDetail();
            }
        }
    }

    public IReadOnlyList<ExperimentalChoice> ExperimentalChoices { get; private set; } = [];
    public bool HasExperimentals => ExperimentalChoices.Count > 1;

    public ExperimentalChoice? SelectedExperimental
    {
        get => _experimental;
        set
        {
            if (value is null || value == _experimental) return;
            _experimental = value;
            _experimentalSymbol = value.Symbol;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ExperimentalCost));
            OnPropertyChanged(nameof(ExperimentalEffects));
            OnPropertyChanged(nameof(HasExperimentalDetail));
            OnPropertyChanged(nameof(PlanText));
            Save();
        }
    }

    public IReadOnlyList<IngredientChip> ExperimentalCost => _experimental?.Experimental is { } x ? Chips(x.Cost, 1) : [];
    public IReadOnlyList<EffectRow> ExperimentalEffects => _experimental?.Experimental is { } x ? [.. x.Effects.Select(e => new EffectRow(e))] : [];
    public bool HasExperimentalDetail => _experimental?.Experimental is not null;

    /// <summary>"G1 to G5, 3 rolls each, with Mass Manager".</summary>
    public string PlanText
    {
        get
        {
            var to = Math.Min(_to, Current?.MaxGrade ?? _to);
            var grades = _from == to ? $"G{to}" : $"G{_from} to G{to}";
            var rolls = _rolls == 1 ? "1 roll" : $"{_rolls} rolls each";
            return _experimental?.Experimental is { } x ? $"{grades}, {rolls}, with {x.Name}" : $"{grades}, {rolls}";
        }
    }

    public RelayCommand AddCommand { get; }

    // ---- From the ship --------------------------------------------------------------------

    public string ShipTitle => _service.Tracker.ShipName is { Length: > 0 } n ? $"From your ship · {n}" : "From your ship";
    public IReadOnlyList<ShipModuleRow> ShipModules { get; private set; } = [];
    public bool HasShipModules => ShipModules.Count > 0;
    public string ShipNote => _service.Tracker.Modules.Count == 0
        ? "The journal has not listed your ship's modules yet. It does when you board or change ship."
        : "Every engineered module on this ship is at grade 5 already.";
    public bool HasShipNote => IsReady && ShipModules.Count == 0;

    // ---- Wishlist and shopping list -------------------------------------------------------

    public string WishlistTitle => _wishes.Count == 0 ? "Wishlist" : $"Wishlist · {_wishes.Count}";
    public IReadOnlyList<WishRow> Wishes { get; private set; } = [];
    public bool HasWishes => _wishes.Count > 0;
    public bool HasNoWishes => _wishes.Count == 0;
    public RelayCommand ClearCommand { get; }

    public IReadOnlyList<MaterialShoppingRow> Shopping { get; private set; } = [];
    public double ShoppingPercent { get; private set; }
    public string ShoppingText { get; private set; } = "";

    public bool CrossCategory
    {
        get => _crossCategory;
        set
        {
            if (!Set(ref _crossCategory, value)) return;
            Save();
            RefreshWishes();
        }
    }

    public IReadOnlyList<MaterialTradeRow> Trades { get; private set; } = [];
    public bool HasTrades => Trades.Count > 0;
    public IReadOnlyList<MaterialCollectRow> StillToCollect { get; private set; } = [];
    public bool HasStillToCollect => StillToCollect.Count > 0;
    public bool IsAllInHand => HasWishes && Shopping.All(s => s.IsDone);
    public string MaterialsNote => _service.Tracker.MaterialsListed is { } t
        ? $"Materials as the game listed them {Format.Ago(t)}, with what was collected and spent since."
        : "The game has not listed your materials yet. It does at every start of the game.";

    // ---- Work ---------------------------------------------------------------------------------

    private Blueprint? Current =>
        _service.Data is { } data && _module is not null && _blueprint is not null ? data.BlueprintFor(_module, _blueprint) : null;

    private void Refresh()
    {
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsReady));
        if (_service.Data is not { } data) return;
        if (Modules.Count == 0)
        {
            Modules = data.ModuleTypes;
            if (!data.ModuleTypes.Contains(_module ?? "")) _module = data.ModuleTypes.FirstOrDefault();
            OnPropertyChanged(nameof(SelectedModule));
            OnPropertyChanged(nameof(SelectedModuleIndex));
        }
        RefreshBlueprints();
        RefreshShip();
        OnPropertyChanged(nameof(MaterialsNote));
    }

    private void RefreshBlueprints()
    {
        var data = _service.Data;
        var list = data is null || _module is null ? [] : data.BlueprintsFor(_module);
        if (list.Count > 0 && (_blueprint is null || !list.Any(b => b.Symbol.Equals(_blueprint, StringComparison.OrdinalIgnoreCase))))
            _blueprint = list[0].Symbol;
        Blueprints = [.. list.Select(b => new BlueprintChoice(b.Name, b.Symbol, b.Symbol.Equals(_blueprint, StringComparison.OrdinalIgnoreCase), () => PickBlueprint(b.Symbol)))];
        OnPropertyChanged(nameof(Blueprints));

        var experimentals = data is null || _module is null ? [] : data.ExperimentalsFor(_module);
        ExperimentalChoices = [new ExperimentalChoice(null, "No experimental"), .. experimentals.Select(x => new ExperimentalChoice(x, x.Name))];
        _experimental = ExperimentalChoices.FirstOrDefault(c => c.Symbol == _experimentalSymbol) ?? ExperimentalChoices[0];
        OnPropertyChanged(nameof(ExperimentalChoices));
        OnPropertyChanged(nameof(HasExperimentals));
        OnPropertyChanged(nameof(SelectedExperimental));
        OnPropertyChanged(nameof(ExperimentalCost));
        OnPropertyChanged(nameof(ExperimentalEffects));
        OnPropertyChanged(nameof(HasExperimentalDetail));
        RefreshDetail();
    }

    private void PickBlueprint(string symbol)
    {
        if (symbol == _blueprint) return;
        _blueprint = symbol;
        foreach (var b in Blueprints) b.IsSelected = b.Symbol == symbol;
        Save();
        RefreshDetail();
    }

    private void PickGrades(int from, int to)
    {
        _from = from;
        _to = Math.Max(from, to);
        Save();
        RefreshDetail();
    }

    private void RefreshDetail()
    {
        var bp = Current;
        var max = bp?.MaxGrade ?? 5;
        if (_to > max) _to = max;
        if (_from > _to) _from = _to;
        FromChoices = [.. Enumerable.Range(1, max).Select(g => new SegmentChoice($"G{g}", () => _from == g, () => PickGrades(g, Math.Max(g, _to))))];
        ToChoices = [.. Enumerable.Range(1, max).Select(g => new SegmentChoice($"G{g}", () => _to == g, () => PickGrades(Math.Min(_from, g), g)))];
        Grades = bp is null ? [] :
            [.. Enumerable.Range(1, bp.MaxGrade).Select(g => new GradeRow($"G{g}", g >= _from && g <= _to, Chips(bp.Recipe(g), 1)))];
        Effects = bp is null ? [] : [.. bp.EffectsAt(_to).Select(e => new EffectRow(e))];
        Engineers = bp is null ? [] : EngineerRows(bp);
        foreach (var n in new[]
                 {
                     nameof(FromChoices), nameof(ToChoices), nameof(Grades), nameof(Effects), nameof(EffectsTitle), nameof(Engineers),
                     nameof(EngineersNote), nameof(HasBlueprint), nameof(HasNoBlueprint), nameof(BlueprintName), nameof(BlueprintModule),
                     nameof(PlanText), nameof(ExperimentalCost),
                 })
            OnPropertyChanged(n);
        RefreshWishes();
    }

    private IReadOnlyList<EngineerRow> EngineerRows(Blueprint bp)
    {
        var data = _service.Data!;
        var here = _service.Tracker.Position;
        var rows = new List<(EngineerRow Row, double Distance)>();
        foreach (var (name, maxGrade) in bp.Engineers)
        {
            var engineer = data.FindEngineer(name);
            var standing = engineer is null ? null : _service.Tracker.Engineers.GetValueOrDefault(engineer.Id);
            double? distance = here is { } h && engineer?.Position is { } p
                ? Math.Sqrt((h.X - p.X) * (h.X - p.X) + (h.Y - p.Y) * (h.Y - p.Y) + (h.Z - p.Z) * (h.Z - p.Z))
                : null;
            rows.Add((new EngineerRow(
                engineer?.Name ?? name,
                $"G{maxGrade}",
                maxGrade < _to,
                standing?.Progress ?? "",
                standing?.IsUnlocked == true,
                engineer?.System ?? "",
                distance is { } d ? $"{d.ToString("#,0", Inv)} ly" : "",
                engineer?.Permit == true), distance ?? double.MaxValue));
        }
        return [.. rows.OrderBy(r => r.Distance).ThenBy(r => r.Row.Name, StringComparer.Ordinal).Select(r => r.Row)];
    }

    private void RefreshShip()
    {
        var data = _service.Data;
        var rows = new List<ShipModuleRow>();
        if (data is not null)
        {
            foreach (var m in _service.Tracker.Modules)
            {
                if (m.Blueprint is null || m.Level >= 5 || data.BlueprintFor(m.Item, m.Blueprint) is not { } bp) continue;
                var label = ModuleLabel(bp.Module, m.Item);
                var x = data.FindExperimental(m.Experimental);
                rows.Add(new ShipModuleRow(label, bp.Name, $"G{m.Level} → G5", x?.Name ?? "",
                    () => Add(new WishItem(bp.Module, bp.Symbol, Math.Min(5, m.Level + 1), 5, _rolls, null, label))));
            }
        }
        ShipModules = rows;
        OnPropertyChanged(nameof(ShipModules));
        OnPropertyChanged(nameof(HasShipModules));
        OnPropertyChanged(nameof(ShipNote));
        OnPropertyChanged(nameof(HasShipNote));
        OnPropertyChanged(nameof(ShipTitle));
    }

    private static string ModuleLabel(string type, string item) => ModuleType.Rating(item) is { } r ? $"{type} {r}" : type;

    private void AddWish()
    {
        if (Current is not { } bp) return;
        var to = Math.Min(_to, bp.MaxGrade);
        Add(new WishItem(bp.Module, bp.Symbol, Math.Min(_from, to), to, _rolls, _experimental?.Symbol));
    }

    private void Add(WishItem wish)
    {
        if (_wishes.Count >= MaxWishes) _wishes.RemoveAt(0);
        _wishes.Add(wish);
        Save();
        RefreshWishes();
    }

    private void RefreshWishes()
    {
        var data = _service.Data;
        var have = _service.Tracker.Materials;
        var total = new List<(string Symbol, int Count)>();
        var rows = new List<WishRow>();
        foreach (var w in _wishes.ToList())
        {
            var bp = data?.BlueprintFor(w.Module, w.Blueprint);
            var x = data?.FindExperimental(w.Experimental);
            var needs = bp is null ? [] : MaterialTrader.Needs(bp, w.From, w.To, w.Rolls, x);
            foreach (var (s, n) in needs)
            {
                var i = total.FindIndex(t => t.Symbol == s);
                if (i >= 0) total[i] = (s, total[i].Count + n);
                else total.Add((s, n));
            }
            var shortBy = needs.Sum(n => Math.Max(0, n.Count - have.GetValueOrDefault(n.Symbol)));
            var grades = w.From == w.To ? $"G{w.To}" : $"G{w.From}–G{w.To}";
            rows.Add(new WishRow(
                bp?.Name ?? w.Blueprint,
                w.For ?? w.Module,
                $"{grades} ×{w.Rolls}",
                x?.Name ?? "",
                bp is null ? "Unknown blueprint" : shortBy == 0 ? "All in hand" : $"{shortBy} short",
                bp is not null && shortBy == 0,
                () => Remove(w),
                () => Open(w)));
        }
        Wishes = rows;

        var shopping = new List<MaterialShoppingRow>();
        var held = 0;
        var needed = 0;
        foreach (var (symbol, count) in total)
        {
            var m = Materials.Find(symbol);
            var h = have.GetValueOrDefault(symbol);
            held += Math.Min(h, count);
            needed += count;
            shopping.Add(new MaterialShoppingRow(
                m?.Name ?? symbol,
                m is null ? "" : $"G{m.Grade} {m.Kind.ToString().ToLowerInvariant()}",
                h.ToString("#,0", Inv),
                count.ToString("#,0", Inv),
                h >= count ? "✓" : $"−{(count - h).ToString("#,0", Inv)}",
                h >= count,
                m?.Kind ?? MaterialKind.Raw,
                m?.Grade ?? 0));
        }
        Shopping = [.. shopping.OrderBy(s => s.IsDone).ThenBy(s => s.Kind).ThenByDescending(s => s.Grade).ThenBy(s => s.Name, StringComparer.Ordinal)];
        ShoppingPercent = needed == 0 ? 0 : 100.0 * held / needed;
        ShoppingText = needed == 0 ? "" : $"{held.ToString("#,0", Inv)} of {needed.ToString("#,0", Inv)} materials in hand";

        var plan = MaterialTrader.Plan(total, have, _crossCategory);
        Trades = [.. plan.Trades.Select(t => new MaterialTradeRow(
            $"{t.GiveCount.ToString("#,0", Inv)} × {Materials.NameOf(t.Give)}",
            $"{t.ReceiveCount.ToString("#,0", Inv)} × {Materials.NameOf(t.Receive)}",
            $"{t.Trader.ToString().ToLowerInvariant()} trader",
            t.CrossCategory))];
        StillToCollect = [.. plan.StillToCollect.Select(s => new MaterialCollectRow(
            $"{s.Count.ToString("#,0", Inv)} × {Materials.NameOf(s.Symbol)}",
            s.Reason switch
            {
                ShortReason.NotTradeable => "no trader deals in it",
                ShortReason.OverCap => "more than the ship can hold",
                ShortReason.NotAMaterial => "not a material",
                _ => "not enough to trade for it",
            }))];

        foreach (var n in new[]
                 {
                     nameof(Wishes), nameof(WishlistTitle), nameof(HasWishes), nameof(HasNoWishes), nameof(Shopping), nameof(ShoppingPercent),
                     nameof(ShoppingText), nameof(Trades), nameof(HasTrades), nameof(StillToCollect), nameof(HasStillToCollect), nameof(IsAllInHand),
                 })
            OnPropertyChanged(n);
    }

    private void Remove(WishItem wish)
    {
        _wishes.Remove(wish);
        Save();
        RefreshWishes();
    }

    /// <summary>Shows a wish's blueprint and grades in the planner.</summary>
    private void Open(WishItem wish)
    {
        _module = wish.Module;
        _blueprint = wish.Blueprint;
        _from = wish.From;
        _to = wish.To;
        _rolls = wish.Rolls;
        _rollsText = wish.Rolls.ToString(Inv);
        _experimentalSymbol = wish.Experimental;
        OnPropertyChanged(nameof(SelectedModule));
        OnPropertyChanged(nameof(SelectedModuleIndex));
        OnPropertyChanged(nameof(RollsText));
        Save();
        RefreshBlueprints();
    }

    private IReadOnlyList<IngredientChip> Chips(IReadOnlyList<Ingredient> ingredients, int times)
    {
        var have = _service.Tracker.Materials;
        return [.. ingredients.Select(i =>
        {
            var n = have.GetValueOrDefault(i.Symbol);
            return new IngredientChip($"{i.Count * times}× {i.Name}", n.ToString("#,0", Inv), n < i.Count * times);
        })];
    }

    private void Save() =>
        SavedState.Save(StateFile, new Saved(_module, _blueprint, _from, _to, _rolls, _experimentalSymbol, _crossCategory, [.. _wishes]));
}

/// <summary>One blueprint of the picked module, as a button.</summary>
/// <param name="symbol">The blueprint's journal name (kept for matching).</param>
public sealed class BlueprintChoice(string name, string symbol, bool selected, Action pick) : ObservableObject
{
    private bool _isSelected = selected;
    public string Name { get; } = name;
    public string Symbol { get; } = symbol;
    public RelayCommand SelectCommand { get; } = new(pick);
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
}

public sealed record ExperimentalChoice(Experimental? Experimental, string Name)
{
    public string? Symbol => Experimental?.Symbol;
    public override string ToString() => Name;
}

/// <summary>"1× Atypical Disrupted Wake Echoes", and how many you hold.</summary>
public sealed record IngredientChip(string Text, string HaveText, bool IsShort);

public sealed record GradeRow(string GradeText, bool IsPlanned, IReadOnlyList<IngredientChip> Ingredients);

public sealed record EffectRow(string Property, string Value, bool IsGood)
{
    public EffectRow(Effect e) : this(e.Property, e.Value, e.Good) { }
    public bool IsBad => !IsGood;
}

public sealed record EngineerRow(string Name, string MaxText, bool IsBelowPlan, string StatusText, bool IsUnlocked, string System, string DistanceText, bool NeedsPermit)
{
    public bool HasStatus => StatusText.Length > 0;
    public string Tip => IsBelowPlan ? $"Makes this blueprint up to {MaxText} only" : $"Makes this blueprint up to {MaxText}";
}

public sealed record ShipModuleRow(string Module, string Blueprint, string GradeText, string Experimental, Action add)
{
    public RelayCommand AddCommand { get; } = new(add);
    public bool HasExperimental => Experimental.Length > 0;
}

public sealed record WishRow(string Blueprint, string Module, string GradesText, string Experimental, string StatusText, bool IsReady, Action remove, Action open)
{
    public RelayCommand RemoveCommand { get; } = new(remove);
    public RelayCommand OpenCommand { get; } = new(open);
    public bool HasExperimental => Experimental.Length > 0;
}

public sealed record MaterialShoppingRow(string Name, string KindText, string HaveText, string NeedText, string MissingText, bool IsDone, MaterialKind Kind, int Grade)
{
    public bool IsShort => !IsDone;
}

public sealed record MaterialTradeRow(string Give, string Receive, string Trader, bool IsCross);

public sealed record MaterialCollectRow(string Text, string Reason);
