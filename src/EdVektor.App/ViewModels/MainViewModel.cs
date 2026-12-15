using System.Collections.ObjectModel;
using EdVektor.App.Navigation;
using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>The main window: which section is open, the menu, history and the quick switcher.</summary>
public sealed class MainViewModel : ObservableObject
{
    /// <summary>Every section in menu order (the order of <see cref="Groups"/>).</summary>
    private readonly List<NavItemViewModel> _items = [];
    private readonly Dictionary<SectionId, NavItemViewModel> _byId;
    private List<EdVektor.Services.Ui.MenuGroupEntry> _menu = [];
    private readonly Dictionary<SectionId, object> _pages = [];
    private readonly List<NavItemViewModel> _back = [];
    private readonly List<NavItemViewModel> _forward = [];
    private NavItemViewModel _current;
    private object _currentPage;
    private bool _sidebarCollapsed;
    private bool _isSwitcherOpen;
    private string _switcherQuery = "";
    private NavItemViewModel? _switcherHighlight;
    private NavGroupViewModel _currentGroup;
    private MenuLayout _menuLayout;
    private StatusBarPlacement _statusPlacement;
    private PageTabStyle _pageTabStyle;

    private readonly SettingsStore _settings;

    public MainViewModel(SettingsStore settings, JournalService journal, ApiActivity api, Connections connections)
    {
        _settings = settings;
        // The exobiology database (megabytes of JSON) is read on first use, which is the first look at a planet with
        // biological signals: read it in the background now, while the journal is read, so that look does not wait.
        _ = Task.Run(() => EdVektor.Journal.Exo.ExoDb.Instance);
        Connections = connections;
        Journal = journal;
        Api = api;
        Routes = new RouteService(journal, connections.Lookup);
        CurrentSystem = new CurrentSystemService(journal, connections.Lookup);
        ExplorationHistory = new ExplorationHistoryService(journal);
        Exobiology = new ExobiologyService(journal);
        Sampling = new SamplingService(journal);
        DiscoveryLog = new DiscoveryLogService(journal);
        Market = new MarketService(journal, connections.Prices);
        Boxels = new BoxelService(journal, Routes);
        Travel = new TravelService(journal);
        Engineering = new EngineeringService(journal);
        Fleet = new FleetService(journal);
        StatusBar = new StatusBarViewModel(journal, api, Fleet);
        Factions = new FactionsService(journal);
        SystemView = new SystemViewOption(settings);
        Notable = new NotableOption(settings);
        Todo = new TodoOption(settings);
        // The voice engine. Nothing is loaded until something is spoken (or the Voice page warms it up).
        Voice = new EdVektor.Voice.VoiceService(settings.Current.Voice, new EdVektor.Voice.ModelInstaller());
        // With the voice on, KittenTTS is loaded in the background soon after start and kept ready to speak at once.
        _ = Task.Delay(TimeSpan.FromSeconds(3)).ContinueWith(_ => Voice.KeepReadyAsync(), TaskScheduler.Default);
        // Toasts and spoken alerts (System › Alerts), and what watches the system and the route for them.
        Alerts = new AlertService(settings, Voice);
        AlertWatcher = new AlertWatcher(Alerts, journal, CurrentSystem, Routes);
        Missions = new MissionService(journal, Alerts);
        Crime = new CrimeService(journal, Alerts);
        // Cargo banned where you are (System › Alerts › Market).
        Market.UseAlerts(Alerts);
        // Accolades: records, rare finds and milestones, with their own gold toast (Accolades, System › Alerts › Accolades).
        Accolades = new AccoladeService(journal, settings, Alerts);
        // Vektor Missions: made-up missions for accolade points (Accolades › Active Vektor Missions and Vektor Mission Board).
        AppMissions = new AppMissionService(journal, Accolades, Alerts);
        Colonisation = new ColonisationService(journal);
        Mining = new MiningService(journal, Alerts);
        Carrier = new FleetCarrierService(journal, Alerts);
        Bridge = new BridgeService(journal);
        CompanionFiles = new CompanionFileService(journal);
        // New versions on GitHub (Settings › Updates). Checks start once the window is up (App); installing is your choice.
        Updates = new UpdateService(settings, () =>
            (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown());
        OpenUpdatesCommand = new RelayCommand(OpenSettingsGeneral);
        OpenBugReportCommand = new RelayCommand(() =>
        {
            // Remember the page the bug was seen on; the report form lives in Settings.
            if (Current.Section.Id != SectionId.Settings) BugReportFrom = PageName();
            OpenSettingsGeneral();
        });
        // The in-game overlays. Their windows open once the main window is up (App), not here.
        // Next jump and Route show the same data, each with its own layout.
        var nextJump = new EdVektor.App.Overlays.NextJumpOverlay(Routes, Journal, Connections);
        Overlays = new EdVektor.App.Overlays.OverlayManager(settings,
        [
            (EdVektor.App.Overlays.NextJumpOverlay.Definition, nextJump),
            (EdVektor.App.Overlays.RouteOverlay.Definition, nextJump),
            (EdVektor.App.Overlays.TradeStopOverlay.Definition, new EdVektor.App.Overlays.TradeStopOverlay(Routes, Journal, Market)),
            (EdVektor.App.Overlays.SystemScanOverlay.Definition, new EdVektor.App.Overlays.SystemScanOverlay(CurrentSystem)),
            (EdVektor.App.Overlays.BodyInfoOverlay.Definition, new EdVektor.App.Overlays.BodyInfoOverlay(CurrentSystem, Journal)),
            (EdVektor.App.Overlays.ApproachOverlay.Definition, new EdVektor.App.Overlays.ApproachOverlay(Journal, CurrentSystem)),
            (EdVektor.App.Overlays.BiologyOverlay.Definition, new EdVektor.App.Overlays.BiologyOverlay(CurrentSystem, Journal, Exobiology)),
            (EdVektor.App.Overlays.SamplingOverlay.Definition, new SamplingViewModel(Sampling, CurrentSystem)),
            (EdVektor.App.Overlays.TodoOverlay.Definition, new TodoViewModel(CurrentSystem, _ => { }, overlay: true, rules: Todo)),
            (EdVektor.App.Overlays.NotableBodiesOverlay.Definition, new EdVektor.App.Overlays.NotableBodiesOverlay(CurrentSystem, Notable, SystemView, Todo)),
            (EdVektor.App.Overlays.UnsoldOverlay.Definition, new EdVektor.App.Overlays.UnsoldOverlay(Journal)),
            (EdVektor.App.Overlays.AppMissionsOverlay.Definition, new EdVektor.App.Overlays.AppMissionsOverlay(AppMissions)),
            (EdVektor.App.Overlays.ToastOverlay.Definition, Alerts.Toasts),
            (EdVektor.App.Overlays.AccoladeToastOverlay.Definition, Accolades.Toasts),
        ]);
        // Where you are in the game decides which overlays show (HUD overlays › Contextual settings).
        Overlays.Mode = Journal.Mode;
        Journal.ModeChanged += () => Overlays.Mode = Journal.Mode;
        Alerts.ToastEntry = Overlays.Entries.First(e => e.Definition.Key == EdVektor.App.Overlays.ToastOverlay.Key);
        Alerts.ToastEntry.ShowAlways = () => Alerts.Settings.ShowWithoutGame;
        Accolades.Entry = Overlays.Entries.First(e => e.Definition.Key == EdVektor.App.Overlays.AccoladeToastOverlay.Key);
        Overlays.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(EdVektor.App.Overlays.OverlayManager.IsEditing)) return;
            Alerts.Moving(Overlays.IsBeingMoved(Alerts.ToastEntry));
            Accolades.Moving(Overlays.IsBeingMoved(Accolades.Entry));
        };
        // The game's view opens the page you chose for it (System › App Contextuals).
        Contextuals = new AppContextualsService(settings, journal, CurrentPageRef, OpenPage, IsUsingApp);
        Contextuals.Changed += () => OnPropertyChanged(nameof(ViewLocked));
        // A jump to another system hides the system pages behind a bar that follows the jump (App Contextuals › Jump screen).
        JumpScreen = new JumpScreenService(settings, journal, CurrentPageRef);
        ToggleLockCommand = new RelayCommand(() => ViewLocked = !ViewLocked);
        _statusPlacement = Enum.TryParse<StatusBarPlacement>(settings.Current.StatusBarPlacement, out var placement)
            ? placement : StatusBarPlacement.Bottom;
        _byId = Sections.All.ToDictionary(s => s.Id, s => new NavItemViewModel(s, item => Navigate(item)));
        // The menu as you laid it out (System › Menu editor), or the default one.
        ApplyMenu(EdVektor.Services.Ui.MenuOrder.Resolve(EdVektor.Services.Ui.MenuOrder.Load(MenuPath), Sections.DefaultMenu()));

        _pageTabStyle = Enum.TryParse<PageTabStyle>(settings.Current.PageTabStyle, out var tabStyle) ? tabStyle : PageTabStyle.Bar;
        _menuLayout = Enum.TryParse<MenuLayout>(settings.Current.MenuLayout, out var layout) ? layout : MenuLayout.Tabs;

        var last = Enum.TryParse<SectionId>(settings.Current.LastSection, out var id) ? id : SectionId.Dashboard;
        _current = Item(last);
        _current.IsSelected = true;
        _currentPage = PageFor(_current);
        _currentGroup = GroupOf(_current);
        _currentGroup.IsActive = true;
        _currentGroup.LastItem = _current;

        // Pages that follow the whole journal are made at once, so they fill in while the journal is read in the
        // background and are ready when opened.
        PageFor(Item(SectionId.Dashboard));
        PageFor(Item(SectionId.Discoveries));
        PageFor(Item(SectionId.Market));
        PageFor(Item(SectionId.MarketData));
        PageFor(Item(SectionId.Engineering));
        PageFor(Item(SectionId.Missions));
        PageFor(Item(SectionId.Colonisation));
        PageFor(Item(SectionId.Mining));
        PageFor(Item(SectionId.Fleet));
        PageFor(Item(SectionId.Carrier));
        PageFor(Item(SectionId.Bgs));
        PageFor(Item(SectionId.Crime));
        PageFor(Item(SectionId.AccoladesOverview));
        PageFor(Item(SectionId.PersonalRecords));
        PageFor(Item(SectionId.AppMissions));
        PageFor(Item(SectionId.MissionBoard));

        ToggleSidebarCommand = new RelayCommand(() => SidebarCollapsed = !SidebarCollapsed);
        OpenSwitcherCommand = new RelayCommand(OpenSwitcher);
    }

    public JournalService Journal { get; }

    /// <summary>New versions of the app (Settings › Updates).</summary>
    public UpdateService Updates { get; }

    /// <summary>The top bar's "update available" button: opens Settings, where the update and its notes are.</summary>
    public RelayCommand OpenUpdatesCommand { get; }

    /// <summary>The bug button in the top bar: Settings, where the report form is.</summary>
    public RelayCommand OpenBugReportCommand { get; }

    /// <summary>The page that was open when the bug button was pressed, until you leave Settings again.</summary>
    public string? BugReportFrom { get => _bugReportFrom; private set => Set(ref _bugReportFrom, value); }
    private string? _bugReportFrom;

    /// <summary>Speaks: KittenTTS once it is downloaded, the Windows voice until then (System › Alerts › Voice).</summary>
    public EdVektor.Voice.VoiceService Voice { get; }

    /// <summary>Toasts and spoken alerts: anything with something to tell hands an alert to <see cref="AlertService.Fire"/>.</summary>
    public AlertService Alerts { get; }

    /// <summary>Gives alerts for the current system and the route.</summary>
    public AlertWatcher AlertWatcher { get; }

    /// <summary>How systems are drawn on Exploration and Body (Settings).</summary>
    public SystemViewOption SystemView { get; }

    /// <summary>What makes a body notable (Settings › Notable bodies).</summary>
    public NotableOption Notable { get; }

    /// <summary>What counts as left to do (Settings › To-do).</summary>
    public TodoOption Todo { get; }
    public ApiActivity Api { get; }
    public Connections Connections { get; }
    public StatusBarViewModel StatusBar { get; }

    /// <summary>Pages opened by the game's view (System › App Contextuals).</summary>
    public AppContextualsService Contextuals { get; }

    /// <summary>The empty screen with a bar shown over the system pages during a jump (System › App Contextuals).</summary>
    public JumpScreenService JumpScreen { get; }

    /// <summary>Lock view: the game's view opens no page by itself until unlocked (the lock at the right of the section menu).</summary>
    public bool ViewLocked
    {
        get => Contextuals.Locked;
        set { if (Contextuals.Locked != value) { Contextuals.Locked = value; OnPropertyChanged(); } }
    }

    public RelayCommand ToggleLockCommand { get; }

    /// <summary>When you last clicked, scrolled, typed or moved the mouse in the main window (set by the window).</summary>
    public DateTime LastInput { get; set; } = DateTime.MinValue;

    /// <summary>How long after your last touch of the window the app still counts as in use.</summary>
    public static readonly TimeSpan InUseFor = TimeSpan.FromSeconds(8);

    /// <summary>
    /// You are using the app: its window touched lately (a scroll reaches it even when the game has the focus, so
    /// whether it is the active window does not matter), the quick switcher open, or overlays being moved.
    /// </summary>
    public bool IsUsingApp() =>
        IsSwitcherOpen || Overlays.IsEditing || DateTime.UtcNow - LastInput < InUseFor;

    /// <summary>The open page: its section and, for a section with pages, the open one.</summary>
    public EdVektor.Services.Contextuals.PageRef CurrentPageRef() =>
        new(_current.Section.Id.ToString(), PageTabs.FirstOrDefault(t => t.IsSelected)?.Key);

    /// <summary>Opens a section, and in it the page with this key (if it has it).</summary>
    public void OpenPage(EdVektor.Services.Contextuals.PageRef page)
    {
        if (!Enum.TryParse<SectionId>(page.Section, out var id) || !Enum.IsDefined(id)) return;
        Navigate(id);
        if (page.Tab is { } key && PageTabs.FirstOrDefault(t => t.Key == key) is { IsSelected: false } tab) tab.SelectCommand.Execute(null);
    }

    /// <summary>A section's own pages (made now if the section is not yet), for the page pickers.</summary>
    public IReadOnlyList<PageTabViewModel> TabsOf(SectionId id) =>
        id == SectionId.Contextuals ? [] : (PageFor(Item(id)) as IPageTabs)?.Tabs ?? [];

    /// <summary>The in-game overlays (System › HUD overlays).</summary>
    public EdVektor.App.Overlays.OverlayManager Overlays { get; }

    /// <summary>The current route: the game's, or one another page hands over (<see cref="RouteService.Feed"/>).</summary>
    public RouteService Routes { get; }

    /// <summary>The system you are in, its bodies and signals.</summary>
    public CurrentSystemService CurrentSystem { get; }

    /// <summary>Every system scanned, from the whole journal (Exploration › History).</summary>
    public ExplorationHistoryService ExplorationHistory { get; }

    /// <summary>Sales, deaths and footfalls, from the whole journal (Commander › Discoveries).</summary>
    public DiscoveryLogService DiscoveryLog { get; }

    /// <summary>Markets you opened, the hold and your trades (Economy › Market).</summary>
    public MarketService Market { get; }

    /// <summary>Exobiology and the codex, from the whole journal (Scanners › Exobiology).</summary>
    public ExobiologyService Exobiology { get; }

    /// <summary>The plant you are sampling, with the places of the samples (Scanners › Exobiology › Sampling).</summary>
    public SamplingService Sampling { get; }

    /// <summary>Your path through the galaxy, from the whole journal (Scanners › Galaxy map).</summary>
    public TravelService Travel { get; }

    /// <summary>Materials, engineers and the ship's engineering, from the whole journal (Commander › Engineering).</summary>
    public EngineeringService Engineering { get; }

    /// <summary>Records, rare finds and milestones, and the accolade toast (Accolades).</summary>
    public AccoladeService Accolades { get; }

    /// <summary>The Vektor Mission Board, what you took and what you did (Accolades).</summary>
    public AppMissionService AppMissions { get; }

    /// <summary>Your missions, massacre stacks and mission history, from the whole journal (Commander › Missions).</summary>
    public MissionService Missions { get; }

    /// <summary>Construction depots, your deliveries and claims, from the whole journal (Economy › Colonisation).</summary>
    public ColonisationService Colonisation { get; }
    /// <summary>Mining sessions, ring hotspots and Rhino surface mining, from the whole journal (Economy › Mining).</summary>
    public MiningService Mining { get; }

    /// <summary>Your ships, their builds and your stored modules, from the whole journal (Commander › Hangar).</summary>
    public FleetService Fleet { get; }
    /// <summary>The commander, where you are and your play sessions, from the whole journal (Cockpit › Bridge).</summary>
    public BridgeService Bridge { get; }

    /// <summary>Status.json, Market.json … as the game last wrote them (Records › Logbook).</summary>
    public CompanionFileService CompanionFiles { get; }

    /// <summary>Your fleet carrier and your squadron's, from the whole journal (Economy › Fleet carrier).</summary>
    public FleetCarrierService Carrier { get; }
    /// <summary>BGS work, factions, reputation and Powerplay, from the whole journal (Commander › Factions).</summary>
    public FactionsService Factions { get; }

    /// <summary>Crimes, fines, bounties and crime statistics, from the whole journal (Commander › Crime).</summary>
    public CrimeService Crime { get; }

    /// <summary>Boxel systems the game has shown to exist (Scanners › Boxel).</summary>
    public BoxelService Boxels { get; }

    /// <summary>Where the status bar is; saved with the settings and applied at once.</summary>
    public StatusBarPlacement StatusBarPlacement
    {
        get => _statusPlacement;
        set
        {
            if (!Set(ref _statusPlacement, value)) return;
            _settings.Current.StatusBarPlacement = value.ToString();
            _settings.Save();
            OnPropertyChanged(nameof(IsStatusBottom));
            OnPropertyChanged(nameof(IsStatusTop));
            OnPropertyChanged(nameof(IsStatusSide));
            OnPropertyChanged(nameof(IsStatusHidden));
        }
    }

    public bool IsStatusBottom => StatusBarPlacement == StatusBarPlacement.Bottom;
    public bool IsStatusTop => StatusBarPlacement == StatusBarPlacement.Top;
    public bool IsStatusSide => StatusBarPlacement == StatusBarPlacement.Side;
    public bool IsStatusHidden => StatusBarPlacement == StatusBarPlacement.Hidden;

    /// <summary>How the menu is shown; saved with the settings and applied at once.</summary>
    public MenuLayout MenuLayout
    {
        get => _menuLayout;
        set
        {
            if (!Set(ref _menuLayout, value)) return;
            _settings.Current.MenuLayout = value.ToString();
            _settings.Save();
            OnPropertyChanged(nameof(IsTabsNav));
            OnPropertyChanged(nameof(IsRailNav));
            OnPropertyChanged(nameof(IsDockNav));
        }
    }

    /// <summary>How a section's own pages are shown; saved with the settings and applied at once.</summary>
    public PageTabStyle PageTabStyle
    {
        get => _pageTabStyle;
        set
        {
            if (!Set(ref _pageTabStyle, value)) return;
            _settings.Current.PageTabStyle = value.ToString();
            _settings.Save();
            RaisePageTabs();
        }
    }

    /// <summary>The open section's pages; empty when it has none.</summary>
    public IReadOnlyList<PageTabViewModel> PageTabs => (CurrentPage as IPageTabs)?.Tabs ?? [];
    public bool HasPageTabs => PageTabs.Count > 0;
    public bool IsPageTabBar => HasPageTabs && PageTabStyle == PageTabStyle.Bar;
    public bool IsPageTabHeading => HasPageTabs && PageTabStyle == PageTabStyle.Heading;
    public bool IsPageTabSwitch => HasPageTabs && PageTabStyle == PageTabStyle.Switch;
    public bool IsPageTabSide => HasPageTabs && PageTabStyle == PageTabStyle.Side;

    private void RaisePageTabs()
    {
        foreach (var n in new[] { nameof(PageTabs), nameof(HasPageTabs), nameof(IsPageTabBar), nameof(IsPageTabHeading), nameof(IsPageTabSwitch), nameof(IsPageTabSide) })
            OnPropertyChanged(n);
    }

    public bool IsTabsNav => MenuLayout == MenuLayout.Tabs;
    public bool IsRailNav => MenuLayout == MenuLayout.Rail;
    public bool IsDockNav => MenuLayout == MenuLayout.Dock;

    /// <summary>"Version 0.1.0", from the build (a release build gets the tag's version).</summary>
    public string VersionText { get; } = "Version " + (
        System.Reflection.Assembly.GetExecutingAssembly()
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion.Split('+')[0] ?? "dev");
    public IReadOnlyList<NavGroupViewModel> Groups { get; private set; } = [];

    /// <summary>Where your own menu is kept: menu.json next to settings.json.</summary>
    public string MenuPath => Path.Combine(_settings.Folder, "menu.json");

    /// <summary>The menu as it is now: every group in order (empty ones too), with its pages.</summary>
    public IReadOnlyList<EdVektor.Services.Ui.MenuGroupEntry> Menu => _menu;

    /// <summary>The menu changed (System › Menu editor).</summary>
    public event Action? MenuChanged;

    /// <summary>
    /// Lays the menu out like this and saves it to <see cref="MenuPath"/>; null goes back to the default menu (and
    /// removes the file). Pages that are missing are put back where they belong by default.
    /// </summary>
    public void SetMenu(IReadOnlyList<EdVektor.Services.Ui.MenuGroupEntry>? menu)
    {
        var defaults = Sections.DefaultMenu();
        var resolved = EdVektor.Services.Ui.MenuOrder.Resolve(menu is null ? null : new EdVektor.Services.Ui.MenuFile { Groups = [.. menu] }, defaults);
        if (EdVektor.Services.Ui.MenuOrder.IsDefault(resolved, defaults)) EdVektor.Services.Ui.MenuOrder.Delete(MenuPath);
        else EdVektor.Services.Ui.MenuOrder.Save(MenuPath, resolved);
        using (Perf.Activity("Lay out menu")) ApplyMenu(resolved);
        Perf.Raise(MenuChanged, "MenuChanged");
    }

    /// <summary>Builds <see cref="Groups"/> from the menu. Groups with no pages are left out of the menu.</summary>
    private void ApplyMenu(List<EdVektor.Services.Ui.MenuGroupEntry> menu)
    {
        _menu = menu;
        var old = Groups;
        var groups = new List<NavGroupViewModel>();
        _items.Clear();
        foreach (var g in menu)
        {
            var items = g.Pages.Select(p => Enum.TryParse<SectionId>(p, out var id) && _byId.TryGetValue(id, out var item) ? item : null)
                .OfType<NavItemViewModel>().ToList();
            if (items.Count == 0) continue;
            foreach (var item in items) item.Group = g.Name;
            var group = new NavGroupViewModel(g.Name, g.Icon ?? "Icon.Settings", items, gr => Navigate(gr.LastItem));
            if (old.FirstOrDefault(o => o.Title == g.Name) is { } before && items.Contains(before.LastItem)) group.LastItem = before.LastItem;
            groups.Add(group);
            _items.AddRange(items);
        }
        Groups = groups;
        OnPropertyChanged(nameof(Groups));
        if (_current is null) return;
        _currentGroup = GroupOf(_current);
        _currentGroup.IsActive = true;
        _currentGroup.LastItem = _current;
        OnPropertyChanged(nameof(CurrentGroup));
    }
    public RelayCommand ToggleSidebarCommand { get; }
    public RelayCommand OpenSwitcherCommand { get; }

    public NavItemViewModel Current
    {
        get => _current;
        private set
        {
            if (_current == value) return;
            var started = Perf.StartLoad();
            if (value.Section.Id != SectionId.Settings) BugReportFrom = null;
            _current.IsSelected = false;
            value.IsSelected = true;
            Set(ref _current, value);
            using (Perf.Activity("Open " + value.Section.Title)) CurrentPage = PageFor(value);
            Perf.FinishLoad(started, PageName());
            var group = GroupOf(value);
            group.LastItem = value;
            if (group != _currentGroup)
            {
                _currentGroup.IsActive = false;
                group.IsActive = true;
                Set(ref _currentGroup, group, nameof(CurrentGroup));
            }
            _settings.Current.LastSection = value.Section.Id.ToString();
        }
    }

    /// <summary>Every section's page, made now if not yet (the open one first), to be preloaded behind the loading cover.</summary>
    public IReadOnlyList<(string Name, object Page)> MakeAllPages() =>
        [.. _items.OrderBy(i => i != _current).Select(i => (i.Section.Title, PageFor(i)))];

    /// <summary>"Market › Station": the open section and its open tab, for the load time in the status bar.</summary>
    public string PageName() =>
        PageTabs.FirstOrDefault(t => t.IsSelected) is { } tab ? $"{_current.Section.Title} › {tab.Title}" : _current.Section.Title;

    /// <summary>The group of the open section.</summary>
    public NavGroupViewModel CurrentGroup => _currentGroup;

    /// <summary>The content view model of the open section.</summary>
    public object CurrentPage
    {
        get => _currentPage;
        private set
        {
            if (Set(ref _currentPage, value)) RaisePageTabs();
        }
    }

    public bool SidebarCollapsed { get => _sidebarCollapsed; set => Set(ref _sidebarCollapsed, value); }

    public bool CanGoBack => _back.Count > 0;
    public bool CanGoForward => _forward.Count > 0;

    public void Navigate(SectionId id) => Navigate(Item(id));

    /// <summary>Settings › General: the journal folder, updates and bug reports are there.</summary>
    private void OpenSettingsGeneral()
    {
        Navigate(SectionId.Settings);
        (PageFor(Item(SectionId.Settings)) as SettingsViewModel)?.ShowGeneral();
    }

    public void Navigate(NavItemViewModel item)
    {
        CloseSwitcher();
        if (item == Current) return;
        _back.Add(Current);
        _forward.Clear();
        Current = item;
        RaiseHistory();
    }

    /// <summary>Opens the Body page with the body of the current system that has this id.</summary>
    public void OpenBody(int bodyId)
    {
        ((BodyViewModel)PageFor(Item(SectionId.Body))).Show(bodyId);
        Navigate(SectionId.Body);
    }

    /// <summary>Opens Navigation on the Current route tab (a page fed it a route).</summary>
    public void ShowCurrentRoute()
    {
        ((NavigationViewModel)PageFor(Item(SectionId.Navigation))).ShowRoute();
        Navigate(SectionId.Navigation);
    }

    /// <summary>Next (or previous) section in menu order, wrapping around.</summary>
    public void Step(int delta)
    {
        var i = _items.IndexOf(Current);
        Navigate(_items[((i + delta) % _items.Count + _items.Count) % _items.Count]);
    }

    public void GoBack()
    {
        if (_back.Count == 0) return;
        _forward.Add(Current);
        Current = Pop(_back);
        RaiseHistory();
    }

    public void GoForward()
    {
        if (_forward.Count == 0) return;
        _back.Add(Current);
        Current = Pop(_forward);
        RaiseHistory();
    }

    // ---- Quick switcher -------------------------------------------------------------------

    public bool IsSwitcherOpen { get => _isSwitcherOpen; private set => Set(ref _isSwitcherOpen, value); }

    public ObservableCollection<NavItemViewModel> SwitcherResults { get; } = [];

    public string SwitcherQuery
    {
        get => _switcherQuery;
        set
        {
            if (Set(ref _switcherQuery, value ?? "")) Filter();
        }
    }

    public NavItemViewModel? SwitcherHighlight
    {
        get => _switcherHighlight;
        set
        {
            if (_switcherHighlight == value) return;
            if (_switcherHighlight != null) _switcherHighlight.IsHighlighted = false;
            if (value != null) value.IsHighlighted = true;
            Set(ref _switcherHighlight, value);
        }
    }

    public void OpenSwitcher()
    {
        _switcherQuery = "";
        OnPropertyChanged(nameof(SwitcherQuery));
        Filter();
        IsSwitcherOpen = true;
    }

    public void CloseSwitcher()
    {
        IsSwitcherOpen = false;
        SwitcherHighlight = null;
    }

    public void MoveSwitcherHighlight(int delta)
    {
        if (SwitcherResults.Count == 0) return;
        var i = SwitcherHighlight is { } h ? SwitcherResults.IndexOf(h) : -1;
        i = Math.Clamp(i + delta, 0, SwitcherResults.Count - 1);
        SwitcherHighlight = SwitcherResults[i];
    }

    public void AcceptSwitcher()
    {
        if (SwitcherHighlight is { } item) Navigate(item);
    }

    private void Filter()
    {
        var q = SwitcherQuery.Trim();
        var ranked = _items
            .Select(i => (Item: i, Score: QuickMatch.Score(q, i.Section)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => _items.IndexOf(x.Item))
            .Select(x => x.Item)
            .ToList();

        SwitcherResults.Clear();
        foreach (var item in ranked) SwitcherResults.Add(item);
        SwitcherHighlight = SwitcherResults.FirstOrDefault();
    }

    /// <summary>System › Alerts, on its Voice tab.</summary>
    /// <summary>Navigation › Carrier plotter, filled in from a carrier (Economy › Fleet carrier).</summary>
    private void PlanCarrierRoute(EdVektor.Journal.Carriers.FleetCarrier carrier)
    {
        ((NavigationViewModel)PageFor(Item(SectionId.Navigation))).ShowCarrierPlotter(carrier);
        Navigate(SectionId.Navigation);
    }

    private void OpenVoiceSettings()
    {
        Navigate(SectionId.Alerts);
        (PageFor(Item(SectionId.Alerts)) as AlertsViewModel)?.ShowVoiceTab();
    }

    // ---- Helpers ----------------------------------------------------------------------------

    private NavItemViewModel Item(SectionId id) => _byId[id];

    private NavGroupViewModel GroupOf(NavItemViewModel item) => Groups.First(g => g.Items.Contains(item));

    /// <summary>One content view model per section, kept for the session so pages keep their state.</summary>
    private object PageFor(NavItemViewModel item)
    {
        if (!_pages.TryGetValue(item.Section.Id, out var page))
        {
            page = item.Section.Id switch
            {
                SectionId.Navigation => new NavigationViewModel(Routes, Journal, Connections, () => Navigate(SectionId.Accounts), _settings,
                    new RouteFactions(Factions, Crime)),
                SectionId.Exploration => new ExplorationViewModel(CurrentSystem, Journal, _settings, OpenBody, () => Navigate(SectionId.Accounts), SystemView, ExplorationHistory, Todo),
                SectionId.Exobiology => new ExobiologyViewModel(Exobiology, CurrentSystem, _settings, OpenBody,
                    new FindPlanetsViewModel(Connections, Journal, CurrentSystem, Routes, ShowCurrentRoute, () => Navigate(SectionId.Accounts), ExplorationHistory),
                    new SamplingViewModel(Sampling, CurrentSystem)),
                SectionId.Boxel => new BoxelViewModel(Connections, CurrentSystem, Routes, Boxels, ExplorationHistory, ShowCurrentRoute,
                    () => Navigate(SectionId.Accounts), _settings),
                SectionId.GalaxyMap => new GalaxyMapViewModel(Travel, ExplorationHistory, Routes, Connections.Gec),
                SectionId.Engineering => new EngineeringViewModel(Engineering, _settings),
                SectionId.Missions => new MissionsViewModel(Missions, _settings),
                SectionId.AccoladesOverview => new AccoladesOverviewViewModel(Accolades, AppMissions, _settings),
                SectionId.PersonalRecords => new PersonalRecordsViewModel(Accolades, _settings),
                SectionId.AppMissions => new ActiveMissionsViewModel(AppMissions, () => Navigate(SectionId.MissionBoard), _settings),
                SectionId.MissionBoard => new MissionBoardViewModel(AppMissions, () => Navigate(SectionId.AppMissions)),
                SectionId.Colonisation => new ColonisationViewModel(Colonisation, Market, Connections, () => Navigate(SectionId.Accounts), _settings),
                SectionId.Mining => new MiningViewModel(Mining, _settings, Market, Connections),
                SectionId.Fleet => new HangarViewModel(Fleet, _settings),
                SectionId.Dashboard => new BridgeViewModel(Bridge, Journal, Fleet, Factions, CurrentSystem, Routes, Missions, Carrier,
                    _settings, Navigate),
                SectionId.Carrier => new FleetCarrierViewModel(Carrier, _settings, PlanCarrierRoute),
                SectionId.Bgs => new FactionsViewModel(Factions, _settings),
                SectionId.Crime => new CrimeViewModel(Crime, Journal, _settings),
                SectionId.Discoveries => new DiscoveriesViewModel(ExplorationHistory, Exobiology, DiscoveryLog, _settings),
                SectionId.Market => new MarketViewModel(Market, _settings, Connections, () => Navigate(SectionId.Accounts), Routes, ShowCurrentRoute),
                SectionId.Body => new BodyViewModel(CurrentSystem, Journal, SystemView),
                SectionId.Logbook => new LogbookViewModel(Journal, CompanionFiles, OpenSettingsGeneral),
                SectionId.Accounts => new AccountsViewModel(Connections),
                SectionId.MarketData => new MarketDataViewModel(Connections, () => Navigate(SectionId.Accounts)),
                SectionId.Storage => new StorageViewModel(Connections, Journal, Voice, () => Navigate(SectionId.MarketData), OpenVoiceSettings),
                SectionId.Alerts => new AlertsViewModel(Voice, _settings, Alerts, Overlays, AlertWatcher, Accolades),
                SectionId.Overlays => new OverlaysViewModel(Overlays, _settings),
                SectionId.Contextuals => new AppContextualsViewModel(Contextuals, TabsOf, id => _byId[id].Group, JumpScreen),
                SectionId.Settings => new SettingsViewModel(_settings, Journal, this),
                SectionId.MenuEditor => new MenuEditorViewModel(this),
                _ => new PlaceholderViewModel(item),
            };
            _pages[item.Section.Id] = page;
        }
        return page;
    }

    private static NavItemViewModel Pop(List<NavItemViewModel> stack)
    {
        var last = stack[^1];
        stack.RemoveAt(stack.Count - 1);
        return last;
    }

    private void RaiseHistory()
    {
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
    }
}
