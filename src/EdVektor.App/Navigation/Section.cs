namespace EdVektor.App.Navigation;

/// <summary>Every section (page) of the main window. The menu order is the order of <see cref="Sections.All"/>.</summary>
public enum SectionId
{
    Dashboard,
    Navigation,
    Exploration,
    Boxel,
    Body,
    Exobiology,
    GalaxyMap,
    Market,
    Mining,
    Colonisation,
    Carrier,
    Engineering,
    Fleet,
    Missions,
    Bgs,
    Crime,
    Discoveries,
    Logbook,
    AccoladesOverview,
    PersonalRecords,
    AppMissions,
    MissionBoard,
    Overlays,
    Contextuals,
    Accounts,
    MarketData,
    Alerts,
    Storage,
    Settings,
    MenuEditor,
}

/// <param name="Id">Stable identifier, also used to remember the last section.</param>
/// <param name="Title">Name shown in the menu and as the page heading.</param>
/// <param name="Group">Menu group the section belongs to.</param>
/// <param name="IconKey">Resource key of the icon geometry (Assets/Icons.axaml).</param>
/// <param name="Summary">One line on what the section is for.</param>
/// <param name="Keywords">Extra words the quick switcher matches on.</param>
public sealed record Section(SectionId Id, string Title, string Group, string IconKey, string Summary, string Keywords = "");

public static class Sections
{
    /// <summary>All sections, grouped and ordered as in the menu.</summary>
    public static readonly IReadOnlyList<Section> All =
    [
        new(SectionId.Dashboard, "Bridge", "Cockpit", "Icon.Dashboard",
            "Commander, ship and location at a glance.", "dashboard overview home status cmdr"),

        new(SectionId.Navigation, "Route", "Helm", "Icon.Navigation",
            "Plotted route, jumps left, fuel and scoopable stars.", "navigation route jump plotter neutron fuel"),
        new(SectionId.Exploration, "Exploration", "Helm", "Icon.Exploration",
            "Systems scanned, bodies found and what the data is worth.", "scan fss dss cartographics value"),
        new(SectionId.Body, "Body", "Helm", "Icon.Body",
            "The body you are at: atmosphere, gravity, rings and signals.", "planet moon star landable gravity"),
        new(SectionId.GalaxyMap, "Galaxy map", "Helm", "Icon.GalaxyMap",
            "The whole galaxy: your path through it, the current route, landmarks and your pins.", "map travel history path route pin landmark poi sector"),

        new(SectionId.Boxel, "Boxel", "Sensors", "Icon.Boxel",
            "Fly a boxel's systems by number, find its end, and find boxels near you.", "boxel cube sector procedural mass code finder find end"),
        new(SectionId.Exobiology, "Exobiology", "Sensors", "Icon.Exobiology",
            "Species on nearby bodies, samples taken and payouts.", "bio organics genus species sample vista"),
        new(SectionId.Discoveries, "Discoveries", "Sensors", "Icon.Cartographic",
            "Your unsold data, every first discovery, mapping and footfall, what you sold and lost, and the codex.",
            "unsold data sell sales sold earnings cartographics universal vista genomics firsts first discovered mapped footfall lost died death rebuy codex voucher"),

        new(SectionId.Market, "Market", "Economy", "Icon.Market",
            "Prices at the current station, your cargo and trades, and good trades nearby.", "trade market commodities buy sell cargo profit eddn"),
        new(SectionId.Mining, "Mining", "Economy", "Icon.Mining",
            "Your mining sessions and prospector results, ring hotspots, Rhino surface mining and where to sell what you mined.",
            "asteroid prospector laser core motherlode ltd platinum painite opal hotspot ring rhino srv surface deposit limpet collector refinery tonnes"),
        new(SectionId.Colonisation, "Colonisation", "Economy", "Icon.Colonisation",
            "Construction sites and the commodities they still need.", "construction depot system colony"),
        new(SectionId.Carrier, "Fleet carrier", "Economy", "Icon.Carrier",
            "Your carrier's location, tritium, finances and jumps.", "fc tritium jump upkeep"),

        new(SectionId.Engineering, "Engineering", "Commander", "Icon.Engineering",
            "Blueprints, materials, engineers, on-foot gear and synthesis.",
            "engineers engineering materials blueprint planner wishlist shopping list trader modules experimental gear suit weapon synthesis"),
        new(SectionId.Fleet, "Hangar", "Commander", "Icon.Fleet",
            "Your ships, where they are stored and how they are fitted.", "fleet ships shipyard loadout outfitting"),
        new(SectionId.Missions, "Missions", "Commander", "Icon.Missions",
            "Your missions: where to go, what is left and when they expire, massacre stacks and every mission you have done.",
            "mission missions cargo passengers massacre stack kills bounty wing hand in expire history completed failed abandoned"),
        new(SectionId.Bgs, "Factions", "Commander", "Icon.Bgs",
            "The factions where you are, the BGS work you do for them, your reputation and Powerplay.",
            "bgs powerplay background simulation faction influence power merits tick reputation superpower war election conflict state"),
        new(SectionId.Crime, "Crime", "Commander", "Icon.Crime",
            "Your legal state, the fines and bounties on you per system, faction and power, every crime, payment and prison stay, and your crime and smuggling statistics.",
            "crime crimes bounty bounties fine fines wanted clean notoriety legal law disorder smuggling smuggled stolen illegal piracy pirate black market record cleaner prison omnipol pfb"),

        new(SectionId.AccoladesOverview, "Overview", "Accolades", "Icon.Accolades",
            "All your accolades at a glance: level and score, everything you have earned and what is next.",
            "accolades overview achievements rewards level score points earned recent new next up"),
        new(SectionId.PersonalRecords, "Personal Records", "Accolades", "Icon.Records",
            "Your milestones, rare finds and the records of bodies, travel, landings and exobiology.",
            "accolades achievements rewards records personal best largest smallest hottest coldest finds milestones tiers score level career statistics stats feats longest jump"),
        new(SectionId.AppMissions, "Active Vektor Missions", "Accolades", "Icon.AppMissions",
            "The Vektor Missions you took: progress, time left, your points and daily streak, and every mission done.",
            "vektor missions app missions active taken progress streak daily weekly timed contract completed history points accolades"),
        new(SectionId.MissionBoard, "Vektor Mission Board", "Accolades", "Icon.MissionBoard",
            "Made-up missions for points: daily, weekly, time-limited and contracts, to fit where you are. Take them or turn them down.",
            "vektor missions app missions board offers accept decline daily weekly timed time-limited contract procedural random challenge bounty points accolades"),

        new(SectionId.Overlays, "HUD overlays", "Systems", "Icon.Overlays",
            "In-game overlays and how they look.", "overlays hud overlay in-game"),
        new(SectionId.Contextuals, "App Contextuals", "Systems", "Icon.Contextuals",
            "What the app does by itself as you move about the game: the page it opens in the FSS, docked, on the galaxy map and more.",
            "contextual contextuals context automatic auto switch page menu game view state fss dss docked supercruise galaxy map system map planet"),
        new(SectionId.Accounts, "Connections", "Systems", "Icon.Accounts",
            "EDSM, Inara, EDDN and Spansh connections.", "accounts sync edsm inara eddn spansh upload api key"),
        new(SectionId.MarketData, "Market data", "Systems", "Icon.MarketData",
            "The price book behind Market: what it holds, how old it is, the live feed, and tidying it.", "database feed eddn prices price book market data storage cache"),
        new(SectionId.Alerts, "Alerts", "Systems", "Icon.Alerts",
            "How the app tells you things: toasts at the edge of the screen and a voice that speaks.", "alerts toasts notifications spoken valuable bio scoopable voice speech tts kitten kittentts speak windows natural sapi mix own voices"),
        new(SectionId.Storage, "Storage", "Systems", "Icon.Storage",
            "What ED Vektor keeps on disk, how big it is, and removing what can be fetched again.", "disk space size cache delete remove clean files data folder kitten kittentts voice download"),
        new(SectionId.MenuEditor, "Menu editor", "Systems", "Icon.Sidebar",
            "Lay out the menu yourself: move pages between groups, change their order, rename groups and make new ones.",
            "menu order layout groups rearrange move reorder sort rename new group custom json"),
        new(SectionId.Settings, "Settings", "Systems", "Icon.Settings",
            "Journal folder, appearance and behaviour.", "preferences options journal folder path menu status bar"),
        new(SectionId.Logbook, "Logbook", "Systems", "Icon.Logbook",
            "Everything the game has written to its journal.", "journal events history log activity"),
    ];

    /// <summary>The menu as the app ships it: the groups of <see cref="All"/> in order, with their icons.</summary>
    public static IReadOnlyList<EdVektor.Services.Ui.MenuGroupEntry> DefaultMenu() =>
        [.. All.GroupBy(s => s.Group).Select(g => new EdVektor.Services.Ui.MenuGroupEntry
        {
            Name = g.Key,
            Icon = GroupIconKey(g.Key),
            Pages = [.. g.Select(s => s.Id.ToString())],
        })];

    /// <summary>Icons a group can have (System › Menu editor): every section icon, and a few more.</summary>
    public static IReadOnlyList<string> GroupIcons { get; } =
        [.. All.Select(s => s.IconKey).Concat(["Icon.Statistics", "Icon.Credits", "Icon.Pin", "Icon.Scoop", "Icon.Voice", "Icon.Logo"]).Distinct()];

    public static Section Get(SectionId id) => All.First(s => s.Id == id);

    /// <summary>Icon that stands for a whole menu group.</summary>
    public static string GroupIconKey(string group) => group switch
    {
        "Cockpit" => "Icon.Dashboard",
        "Helm" => "Icon.Exploration",
        "Sensors" => "Icon.Cartographic",
        "Economy" => "Icon.Market",
        "Commander" => "Icon.Fleet",
        "Accolades" => "Icon.Accolades",
        _ => "Icon.Settings",
    };
}
