using EdVektor.App.Navigation;
using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Services.Contextuals;

namespace EdVektor.App.ViewModels;

/// <summary>
/// System › App Contextuals: what the app does by itself as you move about the game. First: the page it opens for each
/// view of the game (a row per view: a tick, the page and, for a section with pages, which one), and when it may
/// switch (not while you use the app, the lock, back afterwards). Settings are saved as they change.
/// </summary>
public sealed class AppContextualsViewModel : ObservableObject
{
    private readonly AppContextualsService _service;
    private readonly JumpScreenService? _jump;

    public AppContextualsViewModel(AppContextualsService service, Func<SectionId, IReadOnlyList<PageTabViewModel>> tabsOf, Func<SectionId, string> groupOf,
        JumpScreenService? jump = null)
    {
        _service = service;
        _jump = jump;
        var sections = Sections.All.Where(s => s.Id != SectionId.Contextuals)
            .Select(s => (s, Group: groupOf(s.Id))).Select(x => new SectionOption(x.s.Id, x.Group == x.s.Title ? x.s.Title : $"{x.Group} › {x.s.Title}")).ToList();
        var tabs = new Dictionary<SectionId, IReadOnlyList<TabOption>>();
        IReadOnlyList<TabOption> TabsFor(SectionId id)
        {
            if (!tabs.TryGetValue(id, out var list))
            {
                var own = tabsOf(id);
                list = own.Count == 0 ? [] : [TabOption.Any, .. own.Select(t => new TabOption(t.Key, t.Title))];
                tabs[id] = list;
            }
            return list;
        }
        PageRuleRow Row(GameMode? m) => new(m, service, sections, TabsFor);
        Groups =
        [
            new("Where you are", "Where the ship or you are, when no screen is open.",
                [Row(GameMode.Docked), Row(GameMode.Supercruise), Row(GameMode.Space), Row(GameMode.Planet), Row(GameMode.MainMenu), Row(null)]),
            new("Screens", "A map or scanner open in the game. These win over where you are.",
                [Row(GameMode.Fss), Row(GameMode.Dss), Row(GameMode.SystemMap), Row(GameMode.GalaxyMap), Row(GameMode.StationMenu), Row(GameMode.Codex)]),
            new("Cockpit panels", "The four panels around the cockpit. Usually only open for a moment.",
                [Row(GameMode.LeftPanel), Row(GameMode.RightPanel), Row(GameMode.CommsPanel), Row(GameMode.RolePanel)]),
        ];
        foreach (var r in Groups.SelectMany(g => g.Rows)) r.Owner = this;
        _sections = sections;
        _tabsOf = TabsFor;
        service.Changed += Refresh;
    }

    private readonly IReadOnlyList<SectionOption> _sections;
    private readonly Func<SectionId, IReadOnlyList<TabOption>> _tabsOf;

    private ContextualSettings Settings => _service.Settings;

    public IReadOnlyList<RuleGroup> Groups { get; }

    public bool SwitchPages
    {
        get => Settings.SwitchPages;
        set { if (Settings.SwitchPages == value) return; Settings.SwitchPages = value; OnPropertyChanged(); Changed(); }
    }

    /// <summary>Jump screen: an empty screen with a bar over the system pages while you jump to another system.</summary>
    public bool JumpScreen
    {
        get => Settings.JumpScreen;
        set { if (Settings.JumpScreen == value) return; Settings.JumpScreen = value; OnPropertyChanged(); JumpChanged(); }
    }

    /// <summary>The jump screen covers every page, not only Exploration › Current system and Body.</summary>
    public bool JumpScreenEverywhere
    {
        get => Settings.JumpScreenEverywhere;
        set { if (Settings.JumpScreenEverywhere == value) return; Settings.JumpScreenEverywhere = value; OnPropertyChanged(); JumpChanged(); }
    }

    private void JumpChanged()
    {
        _service.Save();
        _jump?.SettingsChanged();
    }

    public bool HoldWhileUsing
    {
        get => Settings.HoldWhileUsing;
        set { if (Settings.HoldWhileUsing == value) return; Settings.HoldWhileUsing = value; OnPropertyChanged(); Changed(); }
    }

    /// <summary>Lock view, the same as the lock at the right of the section menu.</summary>
    public bool Locked
    {
        get => _service.Locked;
        set => _service.Locked = value;
    }

    public bool GoBack
    {
        get => Settings.GoBack;
        set { if (Settings.GoBack == value) return; Settings.GoBack = value; OnPropertyChanged(); Changed(); }
    }

    /// <summary>"Supercruise", or why it is not known.</summary>
    public string ModeText => _service.Mode is { } m ? GameModes.Label(m) : "Not known (the game is not running)";
    public bool KnowsMode => _service.Mode is not null;

    /// <summary>"20:41  FSS → Scanners › Exploration › Current system".</summary>
    public string LastSwitchText => _service.LastSwitch is { } s && _service.LastSwitchAt is { } at
        ? $"{at:HH:mm}  {ContextualSettings.Label(s.Mode)} → {(s.IsBack ? "back to " : "")}{Describe(s.To)}"
        : "None yet";

    public int TickedCount => Groups.Sum(g => g.Rows.Count(r => r.IsOn));
    public string TickedText => $"{TickedCount} of {ContextualSettings.Keys.Count} views open a page";

    private string Describe(PageRef page)
    {
        var section = _sections.FirstOrDefault(s => s.Id.ToString() == page.Section);
        if (section is null) return page.Section;
        var tab = page.Tab is null ? null : _tabsOf(section.Id).FirstOrDefault(t => t.Key == page.Tab);
        return tab is null ? section.Label : $"{section.Label} › {tab.Title}";
    }

    internal void Changed()
    {
        _service.SettingsChanged();
        OnPropertyChanged(nameof(TickedCount));
        OnPropertyChanged(nameof(TickedText));
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(ModeText));
        OnPropertyChanged(nameof(KnowsMode));
        OnPropertyChanged(nameof(LastSwitchText));
        OnPropertyChanged(nameof(Locked));
        foreach (var r in Groups.SelectMany(g => g.Rows)) r.RaiseCurrent();
    }
}

/// <summary>A heading and its rows.</summary>
public sealed record RuleGroup(string Title, string Caption, IReadOnlyList<PageRuleRow> Rows);

/// <summary>A section in the page picker: "Scanners › Exploration".</summary>
public sealed record SectionOption(SectionId Id, string Label);

/// <summary>A page of a section in the second picker; <see cref="Any"/> leaves the section on the page it has.</summary>
public sealed record TabOption(string? Key, string Title)
{
    public static readonly TabOption Any = new(null, "Its open page");
}

/// <summary>One game view: whether it opens a page, and which.</summary>
public sealed class PageRuleRow : ObservableObject
{
    private readonly AppContextualsService _service;
    private readonly PageRule _rule;
    private IReadOnlyList<TabOption>? _tabs;

    public PageRuleRow(GameMode? mode, AppContextualsService service, IReadOnlyList<SectionOption> sections,
        Func<SectionId, IReadOnlyList<TabOption>> tabsOf)
    {
        Mode = mode;
        _service = service;
        _rule = service.Settings.Rule(mode);
        Sections = sections;
        TabsOf = tabsOf;
    }

    /// <summary>The view; null: the game closed.</summary>
    public GameMode? Mode { get; }
    public string Label => ContextualSettings.Label(Mode);
    public string Caption => Mode switch
    {
        GameMode.MainMenu => "The game's main menu.",
        GameMode.Docked => "Docked, or on foot inside.",
        GameMode.StationMenu => "The station's services.",
        GameMode.Space => "Flying in normal space.",
        GameMode.Supercruise => "Between bodies and stars.",
        GameMode.Planet => "Orbit, landed, SRV, on foot.",
        GameMode.GalaxyMap => "Plotting a route.",
        GameMode.SystemMap => "The system map and orrery.",
        GameMode.Fss => "Full Spectrum Scanner.",
        GameMode.Dss => "Mapping a body with probes.",
        GameMode.Codex => "The codex.",
        GameMode.LeftPanel => "Navigation panel.",
        GameMode.RightPanel => "Systems panel.",
        GameMode.CommsPanel => "Comms panel.",
        GameMode.RolePanel => "Role panel.",
        null => "The journal says Shutdown.",
        _ => "",
    };

    public IReadOnlyList<SectionOption> Sections { get; }
    private Func<SectionId, IReadOnlyList<TabOption>> TabsOf { get; }

    public bool IsOn
    {
        get => _rule.On;
        set
        {
            if (_rule.On == value) return;
            _rule.On = value;
            OnPropertyChanged();
            Owner?.Changed();
        }
    }

    /// <summary>Set by the page once made, to save and count.</summary>
    internal AppContextualsViewModel? Owner { get; set; }

    public SectionOption? Section
    {
        get => Sections.FirstOrDefault(s => s.Id.ToString() == _rule.Section);
        set
        {
            if (value is null || value.Id.ToString() == _rule.Section) return;
            _rule.Section = value.Id.ToString();
            _rule.Tab = null;
            _tabs = null;
            // Picking a page is meant to be used: tick the row with it.
            _rule.On = true;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsOn));
            OnPropertyChanged(nameof(Tabs));
            OnPropertyChanged(nameof(HasTabs));
            OnPropertyChanged(nameof(Tab));
            Owner?.Changed();
        }
    }

    /// <summary>The section's pages, with "Its open page" first; empty for a section without pages.</summary>
    public IReadOnlyList<TabOption> Tabs => _tabs ??= Section is { } s ? TabsOf(s.Id) : [];
    public bool HasTabs => Tabs.Count > 0;

    public TabOption? Tab
    {
        get => Tabs.FirstOrDefault(t => t.Key == _rule.Tab) ?? (HasTabs ? TabOption.Any : null);
        set
        {
            if (value is null || value.Key == _rule.Tab) return;
            _rule.Tab = value.Key;
            OnPropertyChanged();
            Owner?.Changed();
        }
    }

    /// <summary>The game is in this view now (the game closed: not running).</summary>
    public bool IsCurrent => _service.Mode == Mode;

    internal void RaiseCurrent() => OnPropertyChanged(nameof(IsCurrent));
}
