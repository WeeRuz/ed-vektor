using System.Globalization;
using Avalonia.Threading;
using EdVektor.App.Navigation;
using EdVektor.App.Services;
using EdVektor.Journal;
using EdVektor.Journal.Carriers;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Cockpit › Bridge: everything at a glance. Overview: who you are (ranks, mode, squadron), your ship, where you are
/// (and how far from the galaxy's landmarks), the system you are in, what you hold, this session and the latest activity.
/// Sessions: every play session with what you did in it.
/// </summary>
/// <remarks>
/// Built from the other pages' services, so it shows the same data they do. Many events can arrive at once; they are
/// gathered into one refresh, and only what changed is handed to the view.
/// </remarks>
public sealed class BridgeViewModel : ObservableObject, IPageTabs
{
    public const string OverviewTab = "overview";
    public const string SessionTab = "session";
    public const string SessionsTab = "sessions";
    private const int ActivityRows = 14;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly Landmark Colonia = Galaxy.Landmarks.First(l => l.Name == "Colonia");

    private readonly BridgeService _bridge;
    private readonly JournalService _journal;
    private readonly FleetService _fleet;
    private readonly FactionsService _factions;
    private readonly CurrentSystemService _current;
    private readonly RouteService _routes;
    private readonly MissionService _missions;
    private readonly FleetCarrierService _carrier;
    private readonly SettingsStore? _settings;
    private readonly Action<SectionId> _navigate;
    private readonly DispatcherTimer _clock;
    private PageTabViewModel _tab;
    private GalaxyRegions? _regions;
    private bool _queued;
    private string _ranksKey = "", _stationKey = "", _sessionsKey = "", _activityKey = "", _politicsKey = "", _galaxyKey = "";

    public BridgeViewModel(BridgeService bridge, JournalService journal, FleetService fleet, FactionsService factions,
        CurrentSystemService current, RouteService routes, MissionService missions, FleetCarrierService carrier,
        SettingsStore? settings, Action<SectionId> navigate)
    {
        _bridge = bridge;
        _journal = journal;
        _fleet = fleet;
        _factions = factions;
        _current = current;
        _routes = routes;
        _missions = missions;
        _carrier = carrier;
        _settings = settings;
        _navigate = navigate;

        Tabs =
        [
            new(OverviewTab, "Overview", "You, your ship, where you are, this session and the latest activity at a glance.", Select),
            new(SessionTab, "This session", "Your latest session in detail: where you went, what you found and what you earned.", Select),
            new(SessionsTab, "Sessions", "Every time you played: how long, how far, what you scanned and what you earned.", Select),
        ];
        var savedTab = settings?.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Dashboard));
        _tab = Tabs.FirstOrDefault(t => t.Key == savedTab) ?? Tabs[0];
        _tab.IsSelected = true;

        OpenHangarCommand = new RelayCommand(() => _navigate(SectionId.Fleet));
        OpenRouteCommand = new RelayCommand(() => _navigate(SectionId.Navigation));
        OpenExplorationCommand = new RelayCommand(() => _navigate(SectionId.Exploration));
        OpenFactionsCommand = new RelayCommand(() => _navigate(SectionId.Bgs));
        OpenMissionsCommand = new RelayCommand(() => _navigate(SectionId.Missions));
        OpenCarrierCommand = new RelayCommand(() => _navigate(SectionId.Carrier));
        OpenDiscoveriesCommand = new RelayCommand(() => _navigate(SectionId.Discoveries));
        OpenEngineeringCommand = new RelayCommand(() => _navigate(SectionId.Engineering));
        OpenLogbookCommand = new RelayCommand(() => _navigate(SectionId.Logbook));
        ShowSessionCommand = new RelayCommand(() => Tabs.First(t => t.Key == SessionTab).SelectCommand.Execute(null));

        // The session clock: the time played moves on while the game runs.
        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _clock.Tick += (_, _) => Queue();
        _clock.Start();

        bridge.Changed += Queue;
        fleet.Changed += Queue;
        factions.Changed += Queue;
        current.Changed += Queue;
        routes.Changed += Queue;
        missions.Changed += Queue;
        carrier.Changed += Queue;
        journal.ShipChanged += Queue;
        journal.HistoryLoaded += _ => Queue();
        journal.LiveEntries += _ => Queue();
        journal.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(JournalService.Commander) or nameof(JournalService.State)) Queue();
        };
        GalaxyRegions.Get().ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            _regions = t.IsCompletedSuccessfully ? t.Result : null;
            Queue();
        }), TaskScheduler.Default);

        Refresh();
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }
    public bool IsOverviewTab => _tab.Key == OverviewTab;
    public bool IsSessionsTab => _tab.Key == SessionsTab;
    public bool IsSessionTab => _tab.Key == SessionTab;
    public RelayCommand ShowSessionCommand { get; }

    /// <summary>The latest session in detail (This session tab); null before the first.</summary>
    public SessionDetailViewModel? Detail { get => _detail; private set { if (Set(ref _detail, value)) { OnPropertyChanged(nameof(HasDetail)); OnPropertyChanged(nameof(HasNoDetail)); } } }
    private SessionDetailViewModel? _detail;
    private string _detailKey = "";
    public bool HasDetail => IsReady && Detail is not null;
    public bool HasNoDetail => IsReady && Detail is null;

    /// <summary>Opens a tab by its key (for the contextual switching that picks a page tab).</summary>
    public void ShowTab(string key)
    {
        if (Tabs.FirstOrDefault(t => t.Key == key) is { } tab) Select(tab);
    }

    public bool IsLoading => !_bridge.IsReady;
    public bool IsReady => _bridge.IsReady;

    public RelayCommand OpenHangarCommand { get; }
    public RelayCommand OpenRouteCommand { get; }
    public RelayCommand OpenExplorationCommand { get; }
    public RelayCommand OpenFactionsCommand { get; }
    public RelayCommand OpenMissionsCommand { get; }
    public RelayCommand OpenCarrierCommand { get; }
    public RelayCommand OpenDiscoveriesCommand { get; }
    public RelayCommand OpenEngineeringCommand { get; }
    public RelayCommand OpenLogbookCommand { get; }

    // ---- Hero strip ---------------------------------------------------------------------------

    private string _commanderName = "", _creditsText = "", _situationText = "", _systemName = "", _modeText = "", _legalText = "";
    private bool _isClean = true, _hasLegal, _isOdyssey, _isLive;

    public string CommanderName { get => _commanderName; private set => Set(ref _commanderName, value); }
    public string CreditsText { get => _creditsText; private set => Set(ref _creditsText, value); }
    public string SituationText { get => _situationText; private set => Set(ref _situationText, value); }
    public string SystemName { get => _systemName; private set { if (Set(ref _systemName, value)) OnPropertyChanged(nameof(HasSystem)); } }
    public bool HasSystem => SystemName.Length > 0;
    public string ModeText { get => _modeText; private set { if (Set(ref _modeText, value)) OnPropertyChanged(nameof(HasMode)); } }
    public bool HasMode => ModeText.Length > 0;
    public string LegalText { get => _legalText; private set => Set(ref _legalText, value); }
    public bool HasLegal { get => _hasLegal; private set => Set(ref _hasLegal, value); }
    public bool IsClean { get => _isClean; private set { if (Set(ref _isClean, value)) OnPropertyChanged(nameof(IsNotClean)); } }
    public bool IsNotClean => !IsClean;
    public bool IsOdyssey { get => _isOdyssey; private set => Set(ref _isOdyssey, value); }
    public bool IsLive { get => _isLive; private set => Set(ref _isLive, value); }
    private bool _isGameClosed;
    /// <summary>The game was closed: the strip shows where you left off.</summary>
    public bool IsGameClosed { get => _isGameClosed; private set => Set(ref _isGameClosed, value); }

    // ---- Commander ----------------------------------------------------------------------------

    private IReadOnlyList<RankRow> _ranks = [];
    private string _engineersText = "", _squadronText = "", _powerText = "";

    public IReadOnlyList<RankRow> Ranks { get => _ranks; private set { if (Set(ref _ranks, value)) OnPropertyChanged(nameof(HasRanks)); } }
    public bool HasRanks => Ranks.Count > 0;
    public bool HasNoRanks => !HasRanks;
    public string EngineersText { get => _engineersText; private set => Set(ref _engineersText, value); }
    public string SquadronText { get => _squadronText; private set { if (Set(ref _squadronText, value)) OnPropertyChanged(nameof(HasSquadron)); } }
    public bool HasSquadron => SquadronText.Length > 0;
    public string PowerText { get => _powerText; private set { if (Set(ref _powerText, value)) OnPropertyChanged(nameof(HasPower)); } }
    public bool HasPower => PowerText.Length > 0;

    // ---- Ship ---------------------------------------------------------------------------------

    private bool _hasShip;
    private string _shipTitle = "", _shipSub = "", _jumpText = "", _rebuyText = "", _shipValueText = "", _engineeredText = "";
    private MeterRow _fuel = MeterRow.Empty, _hull = MeterRow.Empty, _cargo = MeterRow.Empty;

    public bool HasShip { get => _hasShip; private set { if (Set(ref _hasShip, value)) OnPropertyChanged(nameof(HasNoShip)); } }
    public bool HasNoShip => !HasShip;
    public string ShipTitle { get => _shipTitle; private set => Set(ref _shipTitle, value); }
    public string ShipSub { get => _shipSub; private set => Set(ref _shipSub, value); }
    public MeterRow Fuel { get => _fuel; private set => Set(ref _fuel, value); }
    public MeterRow Hull { get => _hull; private set => Set(ref _hull, value); }
    public MeterRow Cargo { get => _cargo; private set => Set(ref _cargo, value); }
    public string JumpText { get => _jumpText; private set => Set(ref _jumpText, value); }
    public string RebuyText { get => _rebuyText; private set => Set(ref _rebuyText, value); }
    public string ShipValueText { get => _shipValueText; private set => Set(ref _shipValueText, value); }
    public string EngineeredText { get => _engineeredText; private set => Set(ref _engineeredText, value); }

    // ---- Location -----------------------------------------------------------------------------

    private string _bodyText = "", _arrivedText = "";
    private IReadOnlyList<FactRow> _politics = [], _galaxy = [];
    private IReadOnlyList<BadgeItem> _stationBadges = [];
    private string _stationText = "";

    public string BodyText { get => _bodyText; private set { if (Set(ref _bodyText, value)) OnPropertyChanged(nameof(HasBody)); } }
    public bool HasBody => BodyText.Length > 0;
    public string ArrivedText { get => _arrivedText; private set => Set(ref _arrivedText, value); }
    public IReadOnlyList<FactRow> Politics { get => _politics; private set => Set(ref _politics, value); }
    public IReadOnlyList<FactRow> GalaxyFacts { get => _galaxy; private set { if (Set(ref _galaxy, value)) OnPropertyChanged(nameof(HasGalaxy)); } }
    public bool HasGalaxy => GalaxyFacts.Count > 0;
    public string StationText { get => _stationText; private set { if (Set(ref _stationText, value)) OnPropertyChanged(nameof(HasStation)); } }
    public bool HasStation => StationText.Length > 0;
    public IReadOnlyList<BadgeItem> StationBadges { get => _stationBadges; private set => Set(ref _stationBadges, value); }

    // ---- Current system -----------------------------------------------------------------------

    private bool _hasScan;
    private string _scannedText = "", _valueNowText = "", _ifMappedText = "", _scanNote = "";
    private double _scanFraction;

    public bool HasScan { get => _hasScan; private set { if (Set(ref _hasScan, value)) OnPropertyChanged(nameof(HasNoScan)); } }
    public bool HasNoScan => !HasScan;
    public string ScannedText { get => _scannedText; private set => Set(ref _scannedText, value); }
    public double ScanFraction { get => _scanFraction; private set => Set(ref _scanFraction, value); }
    public string ValueNowText { get => _valueNowText; private set => Set(ref _valueNowText, value); }
    public string IfMappedText { get => _ifMappedText; private set => Set(ref _ifMappedText, value); }
    public string ScanNote { get => _scanNote; private set { if (Set(ref _scanNote, value)) OnPropertyChanged(nameof(HasScanNote)); } }
    public bool HasScanNote => ScanNote.Length > 0;

    // ---- Holdings and what is under way -------------------------------------------------------

    private string _shipsText = "", _missionsText = "", _routeText = "", _unsoldCartoText = "", _unsoldBioText = "";
    private IReadOnlyList<CarrierLine> _carriers = [];

    public string ShipsText { get => _shipsText; private set => Set(ref _shipsText, value); }
    public string MissionsText { get => _missionsText; private set => Set(ref _missionsText, value); }
    public string RouteText { get => _routeText; private set => Set(ref _routeText, value); }
    public string UnsoldCartoText { get => _unsoldCartoText; private set => Set(ref _unsoldCartoText, value); }
    public string UnsoldBioText { get => _unsoldBioText; private set => Set(ref _unsoldBioText, value); }
    public IReadOnlyList<CarrierLine> Carriers { get => _carriers; private set { if (Set(ref _carriers, value)) OnPropertyChanged(nameof(HasCarriers)); } }
    public bool HasCarriers => Carriers.Count > 0;

    // ---- This session -------------------------------------------------------------------------

    private bool _hasSession;
    private string _sessionTime = "", _sessionJumps = "", _sessionLy = "", _sessionStarted = "", _balanceText = "";
    private bool _balanceUp = true;
    private IReadOnlyList<FactRow> _sessionFacts = [];

    public bool HasSession { get => _hasSession; private set { if (Set(ref _hasSession, value)) OnPropertyChanged(nameof(HasNoSession)); } }
    public bool HasNoSession => !HasSession;
    public string SessionTime { get => _sessionTime; private set => Set(ref _sessionTime, value); }
    public string SessionJumps { get => _sessionJumps; private set => Set(ref _sessionJumps, value); }
    public string SessionLy { get => _sessionLy; private set => Set(ref _sessionLy, value); }
    public string SessionStarted { get => _sessionStarted; private set => Set(ref _sessionStarted, value); }
    public IReadOnlyList<FactRow> SessionFacts { get => _sessionFacts; private set => Set(ref _sessionFacts, value); }
    public string BalanceText { get => _balanceText; private set { if (Set(ref _balanceText, value)) OnPropertyChanged(nameof(HasBalance)); } }
    public bool HasBalance => BalanceText.Length > 0;
    public bool BalanceUp { get => _balanceUp; private set { if (Set(ref _balanceUp, value)) OnPropertyChanged(nameof(BalanceDown)); } }
    public bool BalanceDown => !BalanceUp;

    // ---- Activity -----------------------------------------------------------------------------

    private IReadOnlyList<ActivityRow> _activity = [];
    public IReadOnlyList<ActivityRow> Activity { get => _activity; private set { if (Set(ref _activity, value)) OnPropertyChanged(nameof(HasActivity)); } }
    public bool HasActivity => Activity.Count > 0;

    // ---- Sessions tab -------------------------------------------------------------------------

    private IReadOnlyList<PlaySessionRow> _sessions = [];
    private string _sessionsSummary = "";
    public IReadOnlyList<PlaySessionRow> Sessions { get => _sessions; private set { if (Set(ref _sessions, value)) { OnPropertyChanged(nameof(HasSessions)); OnPropertyChanged(nameof(HasNoSessions)); } } }
    public bool HasSessions => IsReady && Sessions.Count > 0;
    public bool HasNoSessions => IsReady && Sessions.Count == 0;
    public string SessionsSummary { get => _sessionsSummary; private set => Set(ref _sessionsSummary, value); }

    // ---- Building -----------------------------------------------------------------------------

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsOverviewTab));
        OnPropertyChanged(nameof(IsSessionsTab));
        OnPropertyChanged(nameof(IsSessionTab));
        if (_settings is null) return;
        _settings.Current.SectionPages[nameof(SectionId.Dashboard)] = tab.Key;
        _settings.Save();
    }

    /// <summary>Gathers a burst of changes (a jump writes many lines) into one refresh.</summary>
    private void Queue()
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _queued = false;
            Refresh();
        }, DispatcherPriority.Background);
    }

    private void Refresh()
    {
        using var _ = Perf.Activity("Bridge refresh");
        var now = DateTimeOffset.UtcNow;
        var b = _bridge.Tracker;
        var cmdr = _journal.Commander;

        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(HasNoRanks));
        IsLive = _journal.IsLive;
        IsGameClosed = b.GameClosed && !IsLive;

        // Hero
        var name = cmdr.Commander ?? b.Commander;
        CommanderName = name is null ? "Commander" : $"CMDR {name}";
        CreditsText = cmdr.Credits is { } cr ? Format.Credits(cr) : "";
        SystemName = b.System ?? cmdr.StarSystem ?? "";
        SituationText = b.Situation == Situation.Unknown ? "Where you are shows once the game has written to the journal." : b.SituationText;
        ModeText = b.GameMode switch
        {
            null => "",
            "Group" when b.Group is { } g => $"GROUP · {g.ToUpperInvariant()}",
            var m => m.ToUpperInvariant(),
        };
        IsOdyssey = b.Odyssey;
        var legal = _journal.Ship?.LegalState;
        HasLegal = legal is not null;
        IsClean = legal is null or "Clean";
        LegalText = legal is null ? "" : Words(legal).ToUpperInvariant();

        BuildCommander(b);
        BuildShip(b);
        BuildLocation(b, now);
        BuildScan();
        BuildHoldings(cmdr, now);
        BuildSession(b, cmdr, now);
        BuildActivity();
        BuildSessions(b, cmdr);
        BuildDetail(b, cmdr, now);
    }

    private void BuildDetail(BridgeTracker b, CommanderStatus cmdr, DateTimeOffset now)
    {
        var s = b.LastSession;
        var going = s is not null && !s.Closed && _journal.IsLive;
        var key = s?.Details is not { } d ? $"{IsReady}"
            : $"{IsReady}|{s.Start:O}|{(going ? now : s.End):yyyyMMddHHmm}|{s.Closed}|{going}|{s.Jumps}|{s.BodiesScanned}|{s.BodiesMapped}|{d.Organics.Count}|{s.Earned}|{d.CodexNew}|{(int)d.FuelScooped}|{s.Deaths}|{cmdr.Credits}";
        if (key == _detailKey) return;
        _detailKey = key;
        Detail = s?.Details is null ? null : new SessionDetailViewModel(s, going, s.EndCredits ?? (s.Closed ? null : cmdr.Credits), now);
        OnPropertyChanged(nameof(HasDetail));
        OnPropertyChanged(nameof(HasNoDetail));
    }

    private void BuildCommander(BridgeTracker b)
    {
        var key = b.HasRanks ? string.Join(",", Journal.Ranks.All.Select(k => $"{b.Rank(k)}:{b.Progress(k)}")) : "";
        if (key != _ranksKey)
        {
            _ranksKey = key;
            Ranks = b.HasRanks
                ? [.. Journal.Ranks.All.Where(k => k != RankKind.Cqc).Select(k => new RankRow(k, b.Rank(k), b.Progress(k)))]
                : [];
            OnPropertyChanged(nameof(HasNoRanks));
        }
        EngineersText = b.EngineersKnown == 0 ? "" : $"{b.EngineersUnlocked} of {b.EngineersKnown} engineers unlocked";
        SquadronText = b.Squadron is { } sq ? sq + (b.SquadronRank is { } r ? $" · {r}" : "") : "";
        PowerText = _factions.IsReady && _factions.Tracker.Pledge is { Power.Length: > 0 } p
            ? $"{p.Power} · rank {p.Rank} · {p.Merits.ToString("#,0", Inv)} merits"
            : "";
    }

    private void BuildShip(BridgeTracker b)
    {
        var ship = _fleet.IsReady ? _fleet.Tracker.Current : null;
        HasShip = ship is not null;
        if (ship is null) return;
        ShipTitle = ship.Title;
        ShipSub = string.Join(" · ", new[] { ship.Name.Length > 0 ? ship.TypeName : null, ship.Ident.Length > 0 ? ship.Ident : null }
            .Where(s => s is not null));

        var status = _journal.Ship;
        var fuel = status?.FuelMain ?? b.Fuel;
        var tank = ship.FuelMain;
        Fuel = fuel is { } f && tank > 0
            ? MeterRow.Of("Fuel", f / tank, $"{f.ToString("0.0", Inv)} / {tank.ToString("0", Inv)} t", low: 0.25, mid: 0.5)
            : MeterRow.Unknown("Fuel");
        Hull = MeterRow.Of("Hull", ship.HullHealth, $"{(ship.HullHealth * 100).ToString("0", Inv)}%", low: 0.5, mid: 0.8);
        var cargo = status?.Cargo is { } c ? (int)Math.Round(c) : b.Cargo;
        Cargo = ship.CargoCapacity > 0
            ? MeterRow.Plain("Cargo", (cargo ?? 0) / (double)ship.CargoCapacity, $"{cargo ?? 0} / {ship.CargoCapacity} t")
            : MeterRow.Plain("Cargo", 0, "no cargo racks");
        JumpText = ship.MaxJumpRange > 0 ? $"{ship.MaxJumpRange.ToString("0.0", Inv)} ly" : "–";
        RebuyText = ship.Rebuy > 0 ? Format.CreditsShort(ship.Rebuy) : "–";
        ShipValueText = ship.TotalValue > 0 ? Format.CreditsShort(ship.TotalValue) : "–";
        EngineeredText = ship.EngineeredModules == 0 ? "No engineered modules"
            : ship.EngineeredModules == 1 ? "1 engineered module" : $"{ship.EngineeredModules} engineered modules";
    }

    private void BuildLocation(BridgeTracker b, DateTimeOffset now)
    {
        // The body, when the line above does not name it already.
        BodyText = b.Body is { } body && b.Station?.Name != body && !SituationText.Contains(body, StringComparison.Ordinal) ? body : "";
        ArrivedText = b.Arrived is { } at ? $"Arrived {Format.Ago(at, now)}" : "";

        // Who runs the system: Commander › Factions follows that already.
        var politics = _factions.IsReady ? _factions.Tracker.Current : null;
        if (politics is not null && politics.SystemAddress != b.SystemAddress && b.SystemAddress is not null) politics = null;
        var pkey = politics is null ? b.System ?? "" : $"{politics.SystemAddress}|{politics.Time:O}|{politics.ControllingFaction}|{politics.PowerplayState}";
        if (pkey != _politicsKey)
        {
            _politicsKey = pkey;
            List<FactRow> rows = [];
            if (politics is not null)
            {
                if (politics.Population > 0)
                {
                    rows.Add(new("Population", Format.Count(politics.Population)));
                    rows.Add(new("Allegiance", Words(politics.Allegiance)));
                    rows.Add(new("Government", Words(politics.Government)));
                    rows.Add(new("Economy", politics.SecondEconomy is { Length: > 0 } second && second != "None"
                        ? $"{Words(politics.Economy)} / {Words(second)}" : Words(politics.Economy)));
                    rows.Add(new("Security", Words(politics.Security)));
                    if (politics.ControllingFaction is { } cf)
                        rows.Add(new("Controlled by", cf + (politics.ControllingFactionState is { Length: > 0 } st && st != "None" ? $" ({Words(st)})" : ""), Copy: true));
                }
                else
                {
                    rows.Add(new("Population", "Unpopulated"));
                }
                if (politics.ControllingPower is { } power)
                    rows.Add(new("Power", power + (politics.PowerplayState is { } ps ? $" ({Words(ps)})" : "")));
            }
            Politics = rows;
        }

        var gkey = b.Position is { } pp ? $"{pp.X:0}|{pp.Z:0}|{_regions is not null}" : "";
        if (gkey != _galaxyKey)
        {
            _galaxyKey = gkey;
            List<FactRow> g = [];
            if (b.Position is { } p)
            {
                if (_regions?.NameAt(p.X, p.Z) is { } region) g.Add(new("Region", region));
                g.Add(new("From Sol", Ly(Galaxy.DistanceFromSol(p.X, p.Y, p.Z))));
                g.Add(new("From Sagittarius A*", Ly(Galaxy.DistanceFromCore(p.X, p.Y, p.Z))));
                g.Add(new("From Colonia", Ly(Distance(p, (Colonia.X, Colonia.Y, Colonia.Z)))));
            }
            GalaxyFacts = g;
        }

        var st2 = b.Situation is Situation.Docked or Situation.OnFoot ? b.Station : null;
        var skey = st2 is null ? "" : $"{st2.Name}|{st2.Type}|{st2.Services.Count}";
        if (skey == _stationKey) return;
        _stationKey = skey;
        if (st2 is null)
        {
            StationText = "";
            StationBadges = [];
            return;
        }
        StationText = st2.Name + (st2.DistanceLs is { } ls ? $" · {ls.ToString("#,0", Inv)} ls" : "");
        List<BadgeItem> badges = [new(StationType(st2.Type), "")];
        if (st2.PadsLarge is { } l && st2.PadsMedium is { } m && st2.PadsSmall is { } s)
            badges.Add(new($"PADS L{l} M{m} S{s}", l > 0 ? "" : "warn"));
        foreach (var (key, label) in Services)
            if (st2.Has(key)) badges.Add(new(label, "good"));
        StationBadges = badges;
    }

    private void BuildScan()
    {
        var sys = _current.IsReady ? _current.Current : null;
        HasScan = sys is not null && sys.Name == SystemName;
        if (!HasScan || sys is null) return;
        var scanned = sys.ScannedCount;
        var total = sys.BodyCount ?? 0;
        ScannedText = total > 0 ? $"{scanned} / {total}" : scanned.ToString(Inv);
        ScanFraction = total > 0 ? Math.Min(1, scanned / (double)total) : 0;
        ValueNowText = Format.CreditsShort(sys.Value);
        IfMappedText = Format.CreditsShort(sys.ValueIfMapped);
        var bio = sys.Bodies.Values.Sum(x => x.BioSignals);
        var firsts = sys.Bodies.Values.Count(x => x.FirstDiscovery);
        List<string> notes = [];
        if (firsts > 0) notes.Add(firsts == 1 ? "1 first discovery" : $"{firsts} first discoveries");
        if (bio > 0) notes.Add(bio == 1 ? "1 biological signal" : $"{bio} biological signals");
        if (sys.AllBodiesFound) notes.Add("every body found");
        ScanNote = string.Join(" · ", notes);
    }

    private void BuildHoldings(CommanderStatus cmdr, DateTimeOffset now)
    {
        var fleet = _fleet.IsReady ? _fleet.Tracker : null;
        ShipsText = fleet is null || fleet.Ships.Count == 0 ? "–"
            : $"{fleet.Ships.Count} · {Format.CreditsShort(fleet.TotalValue)}";
        var active = _missions.IsReady ? _missions.Tracker.Active.Count : 0;
        MissionsText = active.ToString(Inv);
        var remaining = _routes.IsReady ? _routes.Remaining : [];
        RouteText = remaining.Count == 0 ? "No route plotted"
            : $"{(remaining.Count == 1 ? "1 jump" : $"{remaining.Count} jumps")} to {remaining[^1].Name}";
        UnsoldCartoText = cmdr.CartographicBodies == 0 ? "None"
            : $"≈ {Format.CreditsShort(cmdr.CartographicValue)} · {cmdr.CartographicBodies} bodies";
        UnsoldBioText = cmdr.ExobiologySamples == 0 ? "None"
            : $"≈ {Format.CreditsShort(cmdr.ExobiologyValue)} · {cmdr.ExobiologySamples} samples";

        Carriers = _carrier.IsReady
            ? [.. _carrier.Tracker.Active(now).Select(c => new CarrierLine(
                c.Title,
                string.Join(" · ", new[]
                {
                    c.Kind == CarrierKind.Squadron ? "Squadron carrier" : null,
                    c.Callsign.Length > 0 ? c.Callsign : null,
                    c.System,
                    $"{c.Fuel} t tritium",
                    c.Bank.Balance > 0 ? Format.CreditsShort(c.Bank.Balance) : null,
                }.Where(s => s is not null))))]
            : [];
    }

    private void BuildSession(BridgeTracker b, CommanderStatus cmdr, DateTimeOffset now)
    {
        var s = b.LastSession;
        HasSession = s is not null;
        if (s is null) return;
        var going = !s.Closed && _journal.IsLive;
        var end = going ? now : s.End;
        SessionTime = Duration(end - s.Start);
        SessionJumps = s.Jumps.ToString("#,0", Inv);
        SessionLy = s.DistanceLy.ToString("#,0", Inv);
        SessionStarted = (going ? "Started " : "Last session, ") + s.Start.ToLocalTime().ToString("d MMM HH:mm", Inv)
            + (s.Ship is { } ship ? $" · {ship}" : "");
        SessionFacts =
        [
            new("Bodies scanned", s.FirstDiscoveries > 0 ? $"{s.BodiesScanned} ({s.FirstDiscoveries} first)" : s.BodiesScanned.ToString(Inv)),
            new("Bodies mapped", s.BodiesMapped.ToString(Inv)),
            new("Organics analysed", s.OrganicsAnalysed.ToString(Inv)),
            new("Missions completed", s.MissionsCompleted.ToString(Inv)),
            new("Earned", s.Earned == 0 ? "0 CR" : Format.CreditsShort(s.Earned)),
        ];
        var endCredits = s.EndCredits ?? (s.Closed ? null : cmdr.Credits);
        if (s.StartCredits is { } start && endCredits is { } finish)
        {
            var delta = finish - start;
            BalanceUp = delta >= 0;
            BalanceText = (delta >= 0 ? "+" : "−") + Format.CreditsShort(Math.Abs(delta));
        }
        else
        {
            BalanceText = "";
        }
    }

    private void BuildActivity()
    {
        var entries = _journal.Entries;
        List<JournalEntry> picked = [];
        for (var i = entries.Count - 1; i >= 0 && picked.Count < ActivityRows; i--)
            if (entries[i].Activity is not null) picked.Add(entries[i]);
        var key = picked.Count == 0 ? "" : $"{picked[0].File}|{picked[0].Offset}|{picked.Count}";
        if (key == _activityKey) return;
        _activityKey = key;
        Activity = [.. picked.Select(e => new ActivityRow(e.Timestamp.ToLocalTime().ToString("d MMM HH:mm", Inv), e.Event, e.Activity!))];
    }

    private void BuildSessions(BridgeTracker b, CommanderStatus cmdr)
    {
        var list = b.Sessions;
        var last = list.Count > 0 ? list[^1] : null;
        // Not on every journal line: the newest row's time moves on at most once a minute.
        var key = last is null ? $"{IsReady}"
            : $"{IsReady}|{list.Count}|{last.End:yyyyMMddHHmm}|{last.Closed}|{last.Jumps}|{last.BodiesScanned}|{last.BodiesMapped}|{last.OrganicsAnalysed}|{last.Earned}|{last.Deaths}|{cmdr.Credits}";
        if (key == _sessionsKey) return;
        _sessionsKey = key;
        var rows = new List<PlaySessionRow>(list.Count);
        for (var i = list.Count - 1; i >= 0; i--)
        {
            var s = list[i];
            var endCredits = s.EndCredits ?? (s.Closed ? null : cmdr.Credits);
            rows.Add(new PlaySessionRow(s, i == list.Count - 1 && !s.Closed, endCredits));
        }
        Sessions = rows;
        var played = list.Aggregate(TimeSpan.Zero, (t, s) => t + s.Duration);
        SessionsSummary = list.Count == 0 ? "" :
            $"{list.Count.ToString("#,0", Inv)} sessions · {Math.Round(played.TotalHours).ToString("#,0", Inv)} h played · "
            + $"{list.Sum(s => s.Jumps).ToString("#,0", Inv)} jumps · {list.Sum(s => s.DistanceLy).ToString("#,0", Inv)} ly · "
            + $"{Format.CreditsShort(list.Sum(s => s.Earned))} earned";
    }

    // ---- Helpers ------------------------------------------------------------------------------

    private static readonly (string Key, string Label)[] Services =
    [
        ("commodities", "MARKET"), ("shipyard", "SHIPYARD"), ("outfitting", "OUTFITTING"), ("exploration", "CARTOGRAPHICS"),
        ("vistagenomics", "VISTA GENOMICS"), ("engineer", "ENGINEER"), ("refuel", "REFUEL"), ("repair", "REPAIR"),
        ("rearm", "REARM"), ("materialtrader", "MATERIAL TRADER"), ("techBroker", "TECH BROKER"),
        ("facilitator", "INTERSTELLAR FACTORS"), ("bartender", "BAR"),
    ];

    private static string StationType(string type) => type switch
    {
        "" => "STATION",
        "FleetCarrier" => "FLEET CARRIER",
        "CraterOutpost" or "CraterPort" => "PLANETARY PORT",
        "OnFootSettlement" => "SETTLEMENT",
        "SurfaceStation" => "SURFACE STATION",
        "MegaShip" => "MEGASHIP",
        "AsteroidBase" => "ASTEROID BASE",
        _ => Words(type).ToUpperInvariant(),
    };

    /// <summary>"HighTech" → "High Tech", "$economy_Extraction;" → "Extraction", "PrisonColony" → "Prison Colony".</summary>
    internal static string Words(string s)
    {
        if (s.StartsWith('$') && s.EndsWith(';'))
        {
            var u = s.LastIndexOf('_');
            s = u > 0 ? s[(u + 1)..^1] : s[1..^1];
        }
        var sb = new System.Text.StringBuilder(s.Length + 4);
        for (var i = 0; i < s.Length; i++)
        {
            if (i > 0 && char.IsUpper(s[i]) && char.IsLower(s[i - 1])) sb.Append(' ');
            sb.Append(s[i]);
        }
        return sb.ToString();
    }

    private static string Ly(double ly) => ly < 100 ? $"{ly.ToString("0.0", Inv)} ly" : $"{ly.ToString("#,0", Inv)} ly";

    private static double Distance((double X, double Y, double Z) a, (double X, double Y, double Z) b) =>
        Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z));

    /// <summary>"42 min", "3 h 05 min".</summary>
    internal static string Duration(TimeSpan d)
    {
        if (d < TimeSpan.Zero) d = TimeSpan.Zero;
        return d.TotalHours >= 1 ? $"{(int)d.TotalHours} h {d.Minutes:00} min" : $"{(int)d.TotalMinutes} min";
    }
}

/// <summary>One of the commander's ranks with the way to the next.</summary>
public sealed class RankRow(RankKind kind, int rank, int progress)
{
    public string Label { get; } = kind.Label();
    public string Name { get; } = Journal.Ranks.Name(kind, rank);
    public bool IsMax { get; } = rank >= Journal.Ranks.Max(kind);
    public double Fraction => IsMax ? 1 : progress / 100.0;
    public string ProgressText => IsMax ? "MAX" : $"{progress}%";
    public string Tip => IsMax ? "The highest rank there is" : $"{progress}% of the way to {Journal.Ranks.Name(kind, rank + 1)}";
}

/// <summary>A labelled meter: fuel, hull or cargo.</summary>
public sealed record MeterRow(string Label, double Fraction, string Text, bool IsLow, bool IsMid)
{
    public static readonly MeterRow Empty = new("", 0, "", false, false);
    public bool IsOk => !IsLow && !IsMid;

    public static MeterRow Of(string label, double fraction, string text, double low, double mid)
    {
        var f = Math.Clamp(fraction, 0, 1);
        return new(label, f, text, f < low, f >= low && f < mid);
    }

    public static MeterRow Plain(string label, double fraction, string text) => new(label, Math.Clamp(fraction, 0, 1), text, false, false);
    public static MeterRow Unknown(string label) => new(label, 0, "not known yet", false, false);
}

/// <summary>"Population  12.4M".</summary>
public sealed record FactRow(string Key, string Value, bool Copy = false);

/// <summary>A small label; <paramref name="Kind"/> is a style class ("", "good", "warn", "bad").</summary>
public sealed record BadgeItem(string Text, string Kind)
{
    public bool IsGood => Kind == "good";
    public bool IsWarn => Kind == "warn";
}

public sealed record CarrierLine(string Title, string Details);

public sealed record ActivityRow(string Time, string Event, string Text);

/// <summary>One row of the Sessions tab.</summary>
public sealed class PlaySessionRow
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public PlaySessionRow(PlaySession s, bool isCurrent, long? endCredits)
    {
        IsCurrent = isCurrent;
        var start = s.Start.ToLocalTime();
        DateText = start.ToString("yyyy-MM-dd", Inv);
        TimeText = start.ToString("HH:mm", Inv);
        DurationText = BridgeViewModel.Duration(s.Duration);
        ShipText = s.Ship ?? "";
        ModeText = s.Mode ?? "";
        StartSystem = s.StartSystem ?? "";
        EndSystem = s.EndSystem ?? "";
        Moved = StartSystem.Length > 0 && EndSystem.Length > 0 && StartSystem != EndSystem;
        JumpsText = s.Jumps == 0 ? "–" : s.Jumps.ToString("#,0", Inv);
        LyText = s.DistanceLy < 1 ? "–" : s.DistanceLy.ToString("#,0", Inv);
        ScannedText = s.BodiesScanned == 0 ? "–" : s.FirstDiscoveries > 0 ? $"{s.BodiesScanned} ({s.FirstDiscoveries})" : s.BodiesScanned.ToString(Inv);
        MappedText = s.BodiesMapped == 0 ? "–" : s.BodiesMapped.ToString(Inv);
        BioText = s.OrganicsAnalysed == 0 ? "–" : s.OrganicsAnalysed.ToString(Inv);
        EarnedText = s.Earned == 0 ? "–" : Format.CreditsShort(s.Earned);
        if (s.StartCredits is { } a && endCredits is { } b && b != a)
        {
            BalanceUp = b > a;
            BalanceText = (b > a ? "+" : "−") + Format.CreditsShort(Math.Abs(b - a));
        }
        else
        {
            BalanceText = "–";
            BalanceUp = true;
        }
        Deaths = s.Deaths;
    }

    public bool IsCurrent { get; }
    public string DateText { get; }
    public string TimeText { get; }
    public string DurationText { get; }
    public string ShipText { get; }
    public string ModeText { get; }
    public string StartSystem { get; }
    public string EndSystem { get; }
    public bool Moved { get; }
    public string JumpsText { get; }
    public string LyText { get; }
    public string ScannedText { get; }
    public string MappedText { get; }
    public string BioText { get; }
    public string EarnedText { get; }
    public string BalanceText { get; }
    public bool BalanceUp { get; }
    public bool BalanceDown => !BalanceUp && BalanceText != "–";
    public int Deaths { get; }
    public bool HasDeaths => Deaths > 0;
    public string DeathsText => Deaths == 1 ? "1 death" : $"{Deaths} deaths";
}

/// <summary>A big number with its label.</summary>
public sealed record StatTile(string Value, string Key, string Kind = "")
{
    public bool IsAccent => Kind == "accent";
    public bool IsGold => Kind == "gold";
    public bool IsGood => Kind == "good";
    public bool IsBad => Kind == "bad";
}

public sealed record SessionFindRow(string Body, string Type, bool First, bool Terraformable, string Value, string Time);
public sealed record OrganicRow(string Species, string Body, string Value, string Time);
public sealed record VisitRow(string Time, string System, string StarClass, string Jump, string Scanned, bool HasFirsts);

/// <summary>Bridge › This session: one session (the latest) in detail.</summary>
public sealed class SessionDetailViewModel
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public SessionDetailViewModel(PlaySession s, bool going, long? endCredits, DateTimeOffset now)
    {
        var d = s.Details!;
        IsGoing = going;
        IsClosed = s.Closed;
        var end = going ? now : s.End;
        var start = s.Start.ToLocalTime();
        Title = going ? "This session" : start.Date == now.ToLocalTime().Date ? "Today's session" : $"Session of {start.ToString("d MMMM", Inv)}";
        When = $"{start.ToString("ddd d MMM HH:mm", Inv)} – {(going ? "now" : end.ToLocalTime().ToString("HH:mm", Inv))} · {BridgeViewModel.Duration(end - s.Start)}";
        Ship = string.Join(" · ", new[] { s.Ship, s.Mode }.Where(x => !string.IsNullOrEmpty(x)));
        StartSystem = s.StartSystem ?? "";
        EndSystem = s.EndSystem ?? "";
        Moved = StartSystem.Length > 0 && EndSystem.Length > 0 && StartSystem != EndSystem;
        HasDied = d.Died is not null;
        DiedText = d.Died is { } k ? (s.Deaths == 1 ? $"Died once (killed by {k})" : $"Died {s.Deaths} times (last: {k})") : "";

        string? balance = null;
        var up = true;
        if (s.StartCredits is { } a && endCredits is { } b)
        {
            up = b >= a;
            balance = (up ? "+" : "−") + Format.CreditsShort(Math.Abs(b - a));
        }

        Tiles =
        [
            new(BridgeViewModel.Duration(end - s.Start), "TIME"),
            new(s.Jumps.ToString("#,0", Inv), "JUMPS"),
            new(s.DistanceLy.ToString("#,0", Inv), "LIGHT YEARS", "accent"),
            new(s.BodiesScanned.ToString("#,0", Inv), "BODIES SCANNED"),
            new(s.FirstDiscoveries.ToString("#,0", Inv), "FIRST DISCOVERIES", s.FirstDiscoveries > 0 ? "gold" : ""),
            new(s.BodiesMapped.ToString("#,0", Inv), "MAPPED"),
            new(s.OrganicsAnalysed.ToString("#,0", Inv), "ORGANICS", s.OrganicsAnalysed > 0 ? "good" : ""),
            new(d.CodexNew.ToString("#,0", Inv), "NEW CODEX ENTRIES"),
            new(d.FuelScooped < 1 ? "0 t" : $"{d.FuelScooped.ToString("#,0", Inv)} t", "FUEL SCOOPED"),
            new(s.Earned == 0 ? "0 CR" : Format.CreditsShort(s.Earned), "EARNED", s.Earned > 0 ? "gold" : ""),
            new(balance ?? "–", "BALANCE CHANGE", balance is null ? "" : up ? "good" : "bad"),
            new(d.FarthestFromSol is { } far ? $"{far.ToString("#,0", Inv)} ly" : "–", "FARTHEST FROM SOL"),
        ];

        Earnings =
        [
            new("Cartographics sold", Format.CreditsShort(s.ExplorationEarned)),
            new("Exobiology sold", Format.CreditsShort(s.ExobiologyEarned)),
            new("Missions and vouchers", Format.CreditsShort(s.MissionsEarned)),
            new("Trade profit", Format.CreditsShort(s.TradeProfit)),
        ];
        Scanning =
        [
            new("Stars / planets", $"{d.StarsScanned} / {d.PlanetsScanned}"),
            new("Earth-like, water, ammonia", d.Worlds.ToString(Inv)),
            new("Terraformable", d.Terraformables.ToString(Inv)),
            new("Scanned worth (mapped)", $"≈ {Format.CreditsShort(d.ScanValue)}"),
        ];
        Finds = [.. d.Finds.Select(f => new SessionFindRow(f.Body, f.Type, f.FirstDiscovery, f.Terraformable, Format.CreditsShort(f.Value),
            f.Time.ToLocalTime().ToString("HH:mm", Inv)))];
        Organics = [.. d.Organics.Reverse().Select(o => new OrganicRow(o.Species, o.Body ?? "", o.Value > 0 ? Format.CreditsShort(o.Value) : "–",
            o.Time.ToLocalTime().ToString("HH:mm", Inv)))];
        Visits = [.. d.Visits.Reverse().Select(v => new VisitRow(
            v.Time.ToLocalTime().ToString("HH:mm", Inv), v.System, v.StarClass ?? "", v.JumpLy > 0 ? $"{v.JumpLy.ToString("0.0", Inv)} ly" : "",
            v.Scanned == 0 ? "–" : v.FirstDiscoveries > 0 ? $"{v.Scanned} ({v.FirstDiscoveries})" : v.Scanned.ToString(Inv), v.FirstDiscoveries > 0))];
    }

    public bool IsGoing { get; }
    public bool IsClosed { get; }
    public string Title { get; }
    public string When { get; }
    public string Ship { get; }
    public string StartSystem { get; }
    public string EndSystem { get; }
    public bool Moved { get; }
    public bool HasDied { get; }
    public string DiedText { get; }
    public IReadOnlyList<StatTile> Tiles { get; }
    public IReadOnlyList<FactRow> Earnings { get; }
    public IReadOnlyList<FactRow> Scanning { get; }
    public IReadOnlyList<SessionFindRow> Finds { get; }
    public bool HasFinds => Finds.Count > 0;
    public bool HasNoFinds => Finds.Count == 0;
    public IReadOnlyList<OrganicRow> Organics { get; }
    public bool HasOrganics => Organics.Count > 0;
    public IReadOnlyList<VisitRow> Visits { get; }
    public bool HasVisits => Visits.Count > 0;
    public string VisitsText => Visits.Count == 1 ? "1 system" : $"{Visits.Count.ToString("#,0", Inv)} systems";
}
