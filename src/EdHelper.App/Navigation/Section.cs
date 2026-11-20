namespace EdHelper.App.Navigation;

/// <summary>Every section (page) of the main window. The order here is the order in the menu.</summary>
public enum SectionId
{
    Dashboard,
    Navigation,
    Exploration,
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
    Logbook,
    Statistics,
    Overlays,
    Accounts,
    Settings,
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
        new(SectionId.Dashboard, "Dashboard", "Cockpit", "Icon.Dashboard",
            "Commander, ship and location at a glance.", "overview home status cmdr"),
        new(SectionId.Navigation, "Navigation", "Cockpit", "Icon.Navigation",
            "Plotted route, jumps left, fuel and scoopable stars.", "route jump plotter neutron fuel"),

        new(SectionId.Exploration, "Exploration", "Exploration", "Icon.Exploration",
            "Systems scanned, bodies found and what the data is worth.", "scan fss dss cartographics value"),
        new(SectionId.Body, "Body", "Exploration", "Icon.Body",
            "The body you are at: atmosphere, gravity, rings and signals.", "planet moon star landable gravity"),
        new(SectionId.Exobiology, "Exobiology", "Exploration", "Icon.Exobiology",
            "Species on nearby bodies, samples taken and payouts.", "bio organics genus species sample vista"),
        new(SectionId.GalaxyMap, "Galaxy map", "Exploration", "Icon.GalaxyMap",
            "Where you have been, drawn on the galaxy.", "map travel history"),

        new(SectionId.Market, "Market", "Economy", "Icon.Market",
            "Prices at the current station and good trades nearby.", "trade commodities buy sell eddn"),
        new(SectionId.Mining, "Mining", "Economy", "Icon.Mining",
            "Prospector results, refined cargo and where to sell.", "asteroid prospector laser core ltd platinum"),
        new(SectionId.Colonisation, "Colonisation", "Economy", "Icon.Colonisation",
            "Construction sites and the commodities they still need.", "construction depot system colony"),
        new(SectionId.Carrier, "Fleet carrier", "Economy", "Icon.Carrier",
            "Your carrier's location, tritium, finances and jumps.", "fc tritium jump upkeep"),

        new(SectionId.Engineering, "Engineering", "Commander", "Icon.Engineering",
            "Materials, blueprints and which engineers are unlocked.", "materials blueprint engineer modules"),
        new(SectionId.Fleet, "Fleet", "Commander", "Icon.Fleet",
            "Your ships, where they are stored and how they are fitted.", "ships shipyard loadout outfitting"),
        new(SectionId.Missions, "Missions", "Commander", "Icon.Missions",
            "Active missions, destinations and rewards.", "mission cargo passengers massacre"),
        new(SectionId.Bgs, "BGS & Powerplay", "Commander", "Icon.Bgs",
            "Factions, influence and Powerplay merits.", "background simulation faction influence power merits"),

        new(SectionId.Logbook, "Logbook", "Records", "Icon.Logbook",
            "Everything the game has written to its journal.", "journal events history log activity"),
        new(SectionId.Statistics, "Statistics", "Records", "Icon.Statistics",
            "Totals and records over your career.", "stats records career"),

        new(SectionId.Overlays, "Overlays", "System", "Icon.Overlays",
            "In-game overlays and how they look.", "hud overlay in-game"),
        new(SectionId.Accounts, "Accounts & sync", "System", "Icon.Accounts",
            "EDSM, Inara, EDDN and Spansh connections.", "edsm inara eddn spansh capi upload api key"),
        new(SectionId.Settings, "Settings", "System", "Icon.Settings",
            "Journal folder, appearance and behaviour.", "preferences options journal folder path"),
    ];

    public static Section Get(SectionId id) => All.First(s => s.Id == id);

    /// <summary>Icon that stands for a whole menu group.</summary>
    public static string GroupIconKey(string group) => group switch
    {
        "Cockpit" => "Icon.Dashboard",
        "Exploration" => "Icon.Exploration",
        "Economy" => "Icon.Market",
        "Commander" => "Icon.Fleet",
        "Records" => "Icon.Logbook",
        _ => "Icon.Settings",
    };
}
