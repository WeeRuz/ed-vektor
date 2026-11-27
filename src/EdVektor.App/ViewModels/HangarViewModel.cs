using System.Globalization;
using Avalonia.Threading;
using EdVektor.App.Navigation;
using EdVektor.App.Services;
using EdVektor.Journal.Engineering;
using EdVektor.Journal.Fleet;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Commander › Hangar: every ship you own with its build, value and where it is (Ships), and every module you have in
/// storage, by where it waits (Stored modules).
/// </summary>
public sealed class HangarViewModel : ObservableObject, IPageTabs
{
    public const string ShipsTab = "ships";
    public const string ModulesTab = "modules";
    private const string StateFile = "hangar.json";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly FleetService _fleet;
    private readonly SettingsStore? _settings;
    private readonly DispatcherTimer _clock;
    private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);
    private PageTabViewModel _tab;
    private long? _selectedId;

    private sealed record Saved(long? SelectedShip, List<string>? Expanded);

    public HangarViewModel(FleetService fleet, SettingsStore? settings = null)
    {
        _fleet = fleet;
        _settings = settings;
        Tabs =
        [
            new(ShipsTab, "Ships", "Every ship you own: how it is fitted and engineered, what it is worth and where it is.", Select),
            new(ModulesTab, "Stored modules", "Modules in storage, by where they wait, with what moving them costs.", Select),
        ];
        var savedTab = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Fleet));
        _tab = Tabs.FirstOrDefault(t => t.Key == savedTab) ?? Tabs[0];
        _tab.IsSelected = true;

        if (SavedState.Load<Saved>(StateFile) is { } saved)
        {
            _selectedId = saved.SelectedShip;
            foreach (var s in saved.Expanded ?? []) _expanded.Add(s);
        }

        // Transfers count down: refresh the arrival times while anything is on its way.
        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _clock.Tick += (_, _) => Refresh();

        fleet.Changed += Refresh;
        Refresh();
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }

    public bool IsShipsTab => _tab.Key == ShipsTab;
    public bool IsModulesTab => _tab.Key == ModulesTab;

    public bool IsLoading => !_fleet.IsReady;
    public bool IsReady => _fleet.IsReady;

    // ---- Ships --------------------------------------------------------------------------------

    public bool HasShips => IsReady && Ships.Count > 0;
    public bool HasNoShips => IsReady && Ships.Count == 0;

    public IReadOnlyList<ShipTileViewModel> Ships { get; private set; } = [];

    /// <summary>"4 ships · 744.6M CR".</summary>
    public string FleetText { get; private set; } = "";

    public ShipDetailViewModel? Selected { get; private set; }

    // ---- Stored modules -----------------------------------------------------------------------

    public IReadOnlyList<StoredPlaceGroup> StoredGroups { get; private set; } = [];
    public bool HasStored => IsReady && StoredGroups.Count > 0;
    public bool HasNoStored => IsReady && StoredGroups.Count == 0;

    /// <summary>"12 modules at 3 places · 18.2M CR".</summary>
    public string StoredText { get; private set; } = "";

    /// <summary>When and where the game last listed them.</summary>
    public string StoredNote { get; private set; } = "";

    // ---- Building -----------------------------------------------------------------------------

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsShipsTab));
        OnPropertyChanged(nameof(IsModulesTab));
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Fleet)] = tab.Key;
        _settings.Save();
    }

    private void SelectShip(long id)
    {
        if (_selectedId == id) return;
        _selectedId = id;
        Save();
        Refresh();
    }

    private void Toggle(string key)
    {
        if (!_expanded.Remove(key)) _expanded.Add(key);
        Save();
    }

    private void Save() => SavedState.Save(StateFile, new Saved(_selectedId, [.. _expanded]));

    private void Refresh()
    {
        var now = DateTimeOffset.UtcNow;
        var t = _fleet.Tracker;
        var data = _fleet.Data;

        var ships = t.Ships.Values
            .OrderByDescending(s => s.Id == t.CurrentShipId)
            .ThenByDescending(s => s.TotalValue)
            .ThenBy(s => s.Id)
            .ToList();
        var selected = ships.FirstOrDefault(s => s.Id == _selectedId) ?? t.Current ?? ships.FirstOrDefault();
        Ships = [.. ships.Select(s => new ShipTileViewModel(s, s.Id == t.CurrentShipId, s == selected, Where(t, s, now), () => SelectShip(s.Id)))];
        FleetText = ships.Count == 0 ? "" : $"{Plural(ships.Count, "ship")} · {Format.CreditsShort(t.TotalValue)}";
        Selected = selected is null ? null : new ShipDetailViewModel(selected, selected.Id == t.CurrentShipId, Where(t, selected, now), data, _expanded, Toggle);

        var stored = t.StoredModules;
        StoredGroups = [.. stored
            .GroupBy(m => (m.Place.MarketId, m.Place.System, m.Place.InTransit))
            .Select(g => StoredPlaceGroup.From([.. g], t, data, now))
            .OrderBy(g => g.Order)
            .ThenBy(g => g.TransferSeconds)
            .ThenBy(g => g.System, StringComparer.OrdinalIgnoreCase)];
        var value = stored.Sum(m => m.BuyPrice ?? 0);
        StoredText = stored.Count == 0 ? "" :
            $"{Plural(stored.Count, "module")} at {Plural(StoredGroups.Count, "place")}" + (value > 0 ? $" · {Format.CreditsShort(value)}" : "");
        StoredNote = t.StoredModulesListed is { } listed
            ? $"The game lists stored modules when you open outfitting. Last listed {Format.Ago(listed, now)}; storing, fetching and selling since are followed."
            : "The game lists stored modules when you open outfitting at a station. Dock and open it once to fill this in.";

        var moving = t.Ships.Values.Any(s => s.Place.InTransit && s.Place.Arrives > now)
            || stored.Any(m => m.Place.InTransit && m.Place.Arrives > now);
        _clock.IsEnabled = moving;

        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(Ships));
        OnPropertyChanged(nameof(HasShips));
        OnPropertyChanged(nameof(HasNoShips));
        OnPropertyChanged(nameof(FleetText));
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(StoredGroups));
        OnPropertyChanged(nameof(HasStored));
        OnPropertyChanged(nameof(HasNoStored));
        OnPropertyChanged(nameof(StoredText));
        OnPropertyChanged(nameof(StoredNote));
    }

    /// <summary>Where a ship is, in words, and the system to copy.</summary>
    private static (string Text, string? System) Where(FleetTracker t, OwnedShip s, DateTimeOffset now)
    {
        if (s.Id == t.CurrentShipId)
            return t.Docked && t.Station is { } docked ? ($"Docked at {docked}", t.System) : ("In flight", t.System);
        var p = s.Place;
        if (p.InTransit) return ($"In transit to {p.Station ?? "this station"}{Arrival(p, now)}", p.System);
        if (p.Station is { } station) return (station, p.System);
        if (p.System is not null) return ("Stored", p.System);
        return ("Where it is is not known yet", null);
    }

    internal static string Arrival(FleetPlace p, DateTimeOffset now) =>
        p.Arrives is not { } at ? "" : at > now ? $" · arrives in {Duration(at - now)}" : " · arrived";

    /// <summary>"45 min", "3 h 40 min", "2 days 3 h".</summary>
    internal static string Duration(TimeSpan d)
    {
        if (d < TimeSpan.FromMinutes(1)) return "under a minute";
        if (d < TimeSpan.FromHours(1)) return $"{(int)Math.Ceiling(d.TotalMinutes)} min";
        if (d < TimeSpan.FromDays(1)) return d.Minutes > 0 ? $"{(int)d.TotalHours} h {d.Minutes} min" : $"{(int)d.TotalHours} h";
        var days = (int)d.TotalDays;
        return (days == 1 ? "1 day" : $"{days} days") + (d.Hours > 0 ? $" {d.Hours} h" : "");
    }

    internal static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{n.ToString("#,0", Inv)} {word}s";

    /// <summary>"Increased FSD Range" for "FSD_LongRange" on an FSD; a readable form of the symbol when unknown.</summary>
    internal static string BlueprintName(EngineeringData? data, string item, string blueprint)
    {
        if (data?.BlueprintFor(item, blueprint) is { } bp) return bp.Name;
        var last = blueprint.Contains('_') ? blueprint[(blueprint.LastIndexOf('_') + 1)..] : blueprint;
        return Outfitting.SplitCamel(last);
    }
}

/// <summary>One ship in the list on the left.</summary>
public sealed class ShipTileViewModel
{
    public ShipTileViewModel(OwnedShip s, bool current, bool selected, (string Text, string? System) where, Action select)
    {
        Title = s.Title;
        TypeText = s.Name.Length > 0 ? s.TypeName : s.Ident;
        HasTypeText = TypeText.Length > 0;
        IsCurrent = current;
        IsSelected = selected;
        IsHot = s.Hot;
        IsInTransit = s.Place.InTransit && !current;
        JumpText = s.MaxJumpRange > 0 ? s.MaxJumpRange.ToString("0.0", CultureInfo.InvariantCulture) + " ly" : "";
        HasJump = JumpText.Length > 0;
        ValueText = s.TotalValue > 0 ? Format.CreditsShort(s.TotalValue) : "";
        EngineeredText = s.EngineeredModules > 0 ? $"{s.EngineeredModules} engineered" : "";
        HasEngineered = EngineeredText.Length > 0;
        PlaceText = where.Text;
        System = where.System ?? "";
        HasSystem = System.Length > 0;
        SelectCommand = new RelayCommand(select);
    }

    public string Title { get; }
    public string TypeText { get; }
    public bool HasTypeText { get; }
    public bool IsCurrent { get; }
    public bool IsSelected { get; }
    public bool IsHot { get; }
    public bool IsInTransit { get; }
    public string JumpText { get; }
    public bool HasJump { get; }
    public string ValueText { get; }
    public string EngineeredText { get; }
    public bool HasEngineered { get; }
    public string PlaceText { get; }
    public string System { get; }
    public bool HasSystem { get; }
    public RelayCommand SelectCommand { get; }
}

/// <summary>A figure in the ship's facts: "Jump range" "78.15 ly".</summary>
public sealed record ShipStat(string Key, string Value, bool IsWarn = false, bool IsGold = false)
{
    public string KeyText => Key.ToUpperInvariant();
}

/// <summary>The ship picked on the left: its facts and its modules.</summary>
public sealed class ShipDetailViewModel
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public ShipDetailViewModel(OwnedShip s, bool current, (string Text, string? System) where, EngineeringData? data,
        IReadOnlySet<string> expanded, Action<string> toggle)
    {
        Title = s.Title;
        Subtitle = string.Join(" · ", new[] { s.Name.Length > 0 ? s.TypeName : null, s.Ident.Length > 0 ? s.Ident : null }.OfType<string>());
        HasSubtitle = Subtitle.Length > 0;
        IsCurrent = current;
        IsHot = s.Hot;
        PlaceText = where.Text;
        System = where.System ?? "";
        HasSystem = System.Length > 0;
        LoadoutJson = s.LoadoutJson;
        EdsyUrl = LoadoutLinks.Edsy(s.LoadoutJson);
        CoriolisUrl = LoadoutLinks.Coriolis(s.LoadoutJson);
        HasLoadout = s.LoadoutJson is not null;

        if (!current && s.TransferPrice is { } price && s.TransferTime is { } time)
            TransferText = $"Moving it to {s.TransferQuotedAt ?? "the last shipyard you visited"} costs {Format.Credits(price)} and takes {HangarViewModel.Duration(time)} (as the shipyard said then).";
        HasTransfer = TransferText.Length > 0;

        var stats = new List<ShipStat>();
        if (HasLoadout)
        {
            stats.Add(new("Jump range", s.MaxJumpRange.ToString("0.00", Inv) + " ly"));
            stats.Add(new("Cargo", s.CargoCapacity.ToString("#,0", Inv) + " t"));
            stats.Add(new("Fuel", s.FuelMain.ToString("0.#", Inv) + " t" + (s.FuelReserve > 0 ? $" + {s.FuelReserve.ToString("0.##", Inv)} reserve" : "")));
            stats.Add(new("Unladen mass", s.UnladenMass.ToString("#,0.#", Inv) + " t"));
            stats.Add(new("Hull", (s.HullHealth * 100).ToString("0", Inv) + "%", IsWarn: s.HullHealth < 0.8));
            stats.Add(new("Rebuy", Format.CreditsShort(s.Rebuy)));
            stats.Add(new("Hull value", Format.CreditsShort(s.HullValue)));
            stats.Add(new("Modules", Format.CreditsShort(s.ModulesValue)));
            stats.Add(new("Total value", Format.CreditsShort(s.TotalValue), IsGold: true));
            if (s.LoadoutSeen is { } seen) stats.Add(new("Build seen", seen.ToLocalTime().ToString("d MMM yyyy", Inv)));
        }
        else if (s.TotalValue > 0)
        {
            stats.Add(new("Value", Format.CreditsShort(s.TotalValue), IsGold: true));
        }
        Stats = stats;

        var groups = new List<ModuleGroupViewModel>();
        foreach (var g in s.Modules
                     .Where(m => m.Kind != SlotKind.Cosmetic && !m.Item.EndsWith("_cockpit", StringComparison.Ordinal))
                     .OrderBy(m => Outfitting.SlotOrder(m.Slot))
                     .GroupBy(m => GroupOf(m.Kind)))
        {
            groups.Add(new ModuleGroupViewModel(g.Key, [.. g.Select(m => new ModuleRowViewModel(s.Id, m, data, expanded, toggle))]));
        }
        ModuleGroups = groups;
        HasModules = groups.Count > 0;
        NoModulesText = HasLoadout
            ? "No modules in the last build."
            : "The full build shows once you fly this ship: the game writes it when you board.";
    }

    public string Title { get; }
    public string Subtitle { get; }
    public bool HasSubtitle { get; }
    public bool IsCurrent { get; }
    public bool IsHot { get; }
    public string PlaceText { get; }
    public string System { get; }
    public bool HasSystem { get; }
    public string TransferText { get; } = "";
    public bool HasTransfer { get; }
    public IReadOnlyList<ShipStat> Stats { get; }
    public string? LoadoutJson { get; }
    public string? EdsyUrl { get; }
    public string? CoriolisUrl { get; }
    public bool HasLoadout { get; }
    public IReadOnlyList<ModuleGroupViewModel> ModuleGroups { get; }
    public bool HasModules { get; }
    public bool HasNoModules => !HasModules;
    public string NoModulesText { get; }

    private static string GroupOf(SlotKind kind) => kind switch
    {
        SlotKind.Hardpoint => "Hardpoints",
        SlotKind.Utility => "Utility mounts",
        SlotKind.Core => "Core internals",
        SlotKind.Optional or SlotKind.Military => "Optional internals",
        _ => "Built in",
    };
}

public sealed record ModuleGroupViewModel(string Title, IReadOnlyList<ModuleRowViewModel> Rows);

/// <summary>One engineered value: "FSD Optimal Mass" "7,333.77" "+57.0%".</summary>
public sealed record ModifierRow(string Label, string Value, string Change, bool IsGood, bool IsBad);

/// <summary>A fitted module; an engineered one opens to show what the engineering changed.</summary>
public sealed class ModuleRowViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly string _key;
    private readonly Action<string> _toggle;
    private bool _isExpanded;

    public ModuleRowViewModel(long shipId, FittedModule m, EngineeringData? data, IReadOnlySet<string> expanded, Action<string> toggle)
    {
        _key = $"{shipId}:{m.Slot}";
        _toggle = toggle;
        Slot = m.SlotName;
        Name = m.Name;
        IsOff = !m.On;
        HealthText = (m.Health * 100).ToString("0", Inv) + "%";
        IsWorn = m.Health < 0.8;
        ValueText = m.Value is { } v and > 0 ? Format.CreditsShort(v) : "";
        Tip = IsOff ? "Switched off" : $"Priority {m.Priority + 1}";
        if (m.Engineering is { } e)
        {
            HasEngineering = true;
            Blueprint = $"G{e.Level} {HangarViewModel.BlueprintName(data, m.Item, e.Blueprint)}";
            Experimental = e.ExperimentalName ?? data?.FindExperimental(e.Experimental)?.Name
                ?? (e.Experimental is { } x ? Outfitting.SplitCamel(x.Replace("special_", "", StringComparison.Ordinal).Replace('_', ' ')) : "");
            HasExperimental = Experimental.Length > 0;
            EngineerText = (e.Engineer is { } who ? $"By {who}" : "Engineered") + $" · grade {e.Level}, {(e.Quality * 100).ToString("0", Inv)}% into the roll";
            Modifiers = [.. e.Modifiers.Select(Modifier)];
            _isExpanded = expanded.Contains(_key);
        }
        ToggleCommand = new RelayCommand(Toggle);
    }

    public string Slot { get; }
    public string Name { get; }
    public bool IsOff { get; }
    public string HealthText { get; }
    public bool IsWorn { get; }
    public string ValueText { get; }
    public string Tip { get; }
    public bool HasEngineering { get; }
    public string Blueprint { get; } = "";
    public string Experimental { get; } = "";
    public bool HasExperimental { get; }
    public string EngineerText { get; } = "";
    public IReadOnlyList<ModifierRow> Modifiers { get; } = [];
    public RelayCommand ToggleCommand { get; }

    public bool IsExpanded
    {
        get => _isExpanded;
        private set => Set(ref _isExpanded, value);
    }

    /// <summary>"▸" or "▾" beside an engineered module.</summary>
    public string Chevron => _isExpanded ? "▾" : "▸";

    private void Toggle()
    {
        if (!HasEngineering) return;
        IsExpanded = !IsExpanded;
        OnPropertyChanged(nameof(Chevron));
        _toggle(_key);
    }

    private static ModifierRow Modifier(ModuleModifier m)
    {
        var pct = m.ImprovementPercent;
        var change = pct is { } p ? (p >= 0 ? "+" : "−") + Math.Abs(p).ToString("0.0", Inv) + "%" : "";
        return new ModifierRow(Outfitting.SplitCamel(m.Label), Number(m.Value) + "  (was " + Number(m.Original) + ")", change,
            pct > 0.05, pct < -0.05);
    }

    private static string Number(double v) => Math.Abs(v) >= 100 ? v.ToString("#,0.#", Inv) : v.ToString("0.###", Inv);
}

/// <summary>Stored modules at one place (a station, a system, or on their way here).</summary>
public sealed class StoredPlaceGroup
{
    private StoredPlaceGroup(string title, string system, string detail, int order, double transferSeconds, IReadOnlyList<StoredModuleRow> rows)
    {
        Title = title;
        System = system;
        HasSystem = system.Length > 0;
        Detail = detail;
        Order = order;
        TransferSeconds = transferSeconds;
        Rows = rows;
    }

    public string Title { get; }
    public string System { get; }
    public bool HasSystem { get; }
    public string Detail { get; }
    public int Order { get; }
    public double TransferSeconds { get; }
    public IReadOnlyList<StoredModuleRow> Rows { get; }

    internal static StoredPlaceGroup From(IReadOnlyList<StoredModule> modules, FleetTracker t, EngineeringData? data, DateTimeOffset now)
    {
        var p = modules[0].Place;
        var here = t.Docked && p.MarketId is not null && p.MarketId == t.MarketId;
        var count = HangarViewModel.Plural(modules.Count, "module");
        string title;
        int order;
        var detail = count;
        if (p.InTransit)
        {
            title = $"On the way to {p.Station ?? "a station"}";
            order = 1;
        }
        else if (here)
        {
            title = $"Here at {p.Station ?? "this station"}";
            order = 0;
        }
        else
        {
            title = p.Station ?? p.System ?? "Somewhere";
            order = 2;
            var cost = modules.Where(m => m.TransferCost is not null).Sum(m => m.TransferCost!.Value);
            var time = modules.Select(m => m.TransferTime).Where(x => x is not null).Max();
            if (time is { } longest)
                detail += $" · moving them all costs {Format.Credits(cost)} and takes {HangarViewModel.Duration(longest)}";
        }
        var rows = modules.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).Select(m => new StoredModuleRow(m, data, now)).ToList();
        var seconds = modules.Select(m => m.TransferTime?.TotalSeconds ?? 0).DefaultIfEmpty().Max();
        // A place known only by its system has the system as its title already.
        var system = p.System is { } sys && sys != title ? sys : "";
        return new StoredPlaceGroup(title, system, detail, order, seconds, rows);
    }
}

/// <summary>One stored module.</summary>
public sealed class StoredModuleRow
{
    public StoredModuleRow(StoredModule m, EngineeringData? data, DateTimeOffset now)
    {
        Name = m.Name;
        if (m.Blueprint is { } bp)
        {
            Blueprint = (m.Level > 0 ? $"G{m.Level} " : "") + HangarViewModel.BlueprintName(data, m.Item, bp);
            HasBlueprint = true;
        }
        IsHot = m.Hot;
        StatusText = m.Place.InTransit ? "In transit" + HangarViewModel.Arrival(m.Place, now) : "";
        HasStatus = StatusText.Length > 0;
        ValueText = m.BuyPrice is { } v and > 0 ? Format.CreditsShort(v) : "";
    }

    public string Name { get; }
    public string Blueprint { get; } = "";
    public bool HasBlueprint { get; }
    public bool IsHot { get; }
    public string StatusText { get; }
    public bool HasStatus { get; }
    public string ValueText { get; }
}
