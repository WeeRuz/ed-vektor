using System.Globalization;

namespace EdVektor.Services.AppMissions;

/// <summary>The words of Vektor Missions: planet classes, star groups, objective lines and amounts.</summary>
public static class MissionText
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>A group of stars a mission can ask for: its name and which journal star types belong.</summary>
    public sealed record StarGroup(string Key, string Singular, string Plural, Func<string, string?, bool> Matches);

    public static readonly IReadOnlyDictionary<string, StarGroup> StarGroups = new[]
    {
        new StarGroup("neutron", "neutron star", "neutron stars", (t, _) => t == "N"),
        new StarGroup("whitedwarf", "white dwarf", "white dwarfs", (t, _) => t.StartsWith('D')),
        new StarGroup("blackhole", "black hole", "black holes", (t, _) => t is "H" or "SupermassiveBlackHole"),
        new StarGroup("wolfrayet", "Wolf-Rayet star", "Wolf-Rayet stars", (t, _) => t.StartsWith('W')),
        new StarGroup("carbon", "carbon star", "carbon stars", (t, _) => t is "C" or "CN" or "CJ" or "CH" or "CHd" or "CS" or "MS" or "S"),
        new StarGroup("browndwarf", "brown dwarf", "brown dwarfs", (t, _) => t is "L" or "T" or "Y"),
        new StarGroup("protostar", "young protostar", "young protostars", (t, _) => t is "TTS" or "AeBe"),
        new StarGroup("hot", "O-class giant", "O-class stars", (t, _) => t == "O"),
        new StarGroup("giant", "giant star", "giant stars",
            (t, lum) => lum is { Length: > 0 } l && l.StartsWith('I') && !l.StartsWith("IV", StringComparison.Ordinal)
                        && t is not ("N" or "H" or "SupermassiveBlackHole") && !t.StartsWith('D')),
    }.ToDictionary(g => g.Key);

    /// <summary>The star groups a star belongs to.</summary>
    public static IEnumerable<string> GroupsOf(string starType, string? luminosity) =>
        StarGroups.Values.Where(g => g.Matches(starType, luminosity)).Select(g => g.Key);

    private static readonly Dictionary<string, (string One, string Many)> Classes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Earthlike body"] = ("Earth-like world", "Earth-like worlds"),
        ["Water world"] = ("water world", "water worlds"),
        ["Ammonia world"] = ("ammonia world", "ammonia worlds"),
        ["Water giant"] = ("water giant", "water giants"),
        ["Gas giant with water based life"] = ("gas giant with water-based life", "gas giants with water-based life"),
        ["Gas giant with ammonia based life"] = ("gas giant with ammonia-based life", "gas giants with ammonia-based life"),
        ["Metal rich body"] = ("metal-rich body", "metal-rich bodies"),
        ["High metal content body"] = ("high metal content body", "high metal content bodies"),
        ["Rocky body"] = ("rocky body", "rocky bodies"),
        ["Rocky ice body"] = ("rocky ice body", "rocky ice bodies"),
        ["Icy body"] = ("icy body", "icy bodies"),
        ["Helium rich gas giant"] = ("helium-rich gas giant", "helium-rich gas giants"),
    };

    public static string ClassName(string? cls, bool many)
    {
        if (cls is null) return many ? "bodies" : "body";
        return Classes.TryGetValue(cls, out var n) ? many ? n.Many : n.One : many ? cls.ToLowerInvariant() + "s" : cls.ToLowerInvariant();
    }

    private static string Star(string? key, bool many) =>
        key is not null && StarGroups.TryGetValue(key, out var g) ? many ? g.Plural : g.Singular : many ? "stars" : "star";

    private static string A(string word) => ("aeiouAEIOU".Contains(word[0]) ? "an " : "a ") + word;

    private static string Count(double n, string one, string many) => n == 1 ? A(one) : Group(n) + " " + many;

    /// <summary>The objective's line: "Scan 3 water worlds", "Map 4 bodies within the efficiency target".</summary>
    public static string Line(ObjectiveKind kind, string? param, double threshold, double n) => kind switch
    {
        ObjectiveKind.ScanClass => "Scan " + Count(n, ClassName(param, false), ClassName(param, true)),
        ObjectiveKind.DiscoverClass => param is null
            ? $"Be first to discover {Group(n)} {(n == 1 ? "body" : "bodies")}"
            : "Be first to discover " + Count(n, ClassName(param, false), ClassName(param, true)),
        ObjectiveKind.ScanTerraformable => "Scan " + Count(n, "terraformable body", "terraformable bodies"),
        ObjectiveKind.ScanLandableAtmosphere => "Scan " + Count(n, "landable body with an atmosphere", "landable bodies with an atmosphere"),
        ObjectiveKind.ScanRinged => "Scan " + Count(n, "ringed body", "ringed bodies"),
        ObjectiveKind.ScanStar => "Scan " + Count(n, Star(param, false), Star(param, true)),
        ObjectiveKind.FullScan => n == 1 ? "Find every body in a system" : $"Find every body in {Group(n)} systems",
        ObjectiveKind.BigSystem => (n == 1 ? "Honk a system" : $"Honk {Group(n)} systems") + $" with {Group(threshold)} bodies or more",
        ObjectiveKind.Map => "Map " + Count(n, ClassName(param, false), ClassName(param, true)),
        ObjectiveKind.MapEfficient => "Map " + Count(n, "body", "bodies") + " within the efficiency target",
        ObjectiveKind.MapFirst => "Be first to map " + Count(n, "body", "bodies"),
        ObjectiveKind.BioPlanet => "Find " + Count(n, "planet", "planets") + $" with {Group(threshold)} or more biological signals",
        ObjectiveKind.Analyse => "Analyse " + Count(n, "species", "species"),
        ObjectiveKind.AnalyseGenus => $"Analyse {(n == 1 ? "a" : Group(n))} {param} species",
        ObjectiveKind.Genera => $"Analyse species of {Group(n)} different genera",
        ObjectiveKind.Codex => n == 1 ? "Log a new codex entry" : $"Log {Group(n)} new codex entries",
        ObjectiveKind.Jumps => $"Make {Group(n)} jumps",
        ObjectiveKind.Distance => $"Jump {Group(n)} ly",
        ObjectiveKind.LongJump => (n == 1 ? "Make a jump" : $"Make {Group(n)} jumps") + $" of {Group(threshold)} ly or more",
        ObjectiveKind.NeutronBoost => n == 1 ? "Take a jet cone boost" : $"Take {Group(n)} jet cone boosts",
        ObjectiveKind.FuelScooped => $"Scoop {Group(n)} t of fuel",
        ObjectiveKind.Outward => $"Get {Group(n)} ly farther from Sol",
        ObjectiveKind.Homeward => $"Get {Group(n)} ly nearer Sol",
        ObjectiveKind.Landing => threshold > 0
            ? "Touch down on " + Count(n, "body", "bodies") + $" of {threshold.ToString("0.#", Inv)} g or more"
            : "Touch down on " + Count(n, "body", "different bodies"),
        ObjectiveKind.LandAtmosphere => "Touch down on " + Count(n, "body with an atmosphere", "bodies with an atmosphere"),
        ObjectiveKind.Footfall => n == 1 ? "Set foot on a body" : $"Set foot on {Group(n)} different bodies",
        ObjectiveKind.Postcard => param is null
            ? (n == 1 ? "Take a screenshot out there" : $"Take screenshots in {Group(n)} different systems")
            : (n == 1 ? "Take a screenshot" : $"Take screenshots in {Group(n)} systems") + " with " + A(Star(param, false)),
        ObjectiveKind.SellCartographic => $"Sell {Credits(n)} of cartographic data",
        ObjectiveKind.SellOrganic => $"Sell {Credits(n)} of organic data",
        ObjectiveKind.GameMissions => n == 1 ? "Complete a mission for a faction" : $"Complete {Group(n)} missions for the factions",
        ObjectiveKind.TradeProfit => $"Make {Credits(n)} trade profit",
        ObjectiveKind.Bounties => $"Earn {Credits(n)} in bounties",
        ObjectiveKind.Stations => $"Dock at {Group(n)} different stations",
        ObjectiveKind.JumponiumSynthesis => n == 1 ? "Synthesise an FSD injection" : $"Synthesise {Group(n)} FSD injections",
        _ => kind.ToString(),
    };

    /// <summary>"3 / 5", "4.2M / 10M CR", "812 / 1,500 ly".</summary>
    public static string Progress(MissionObjective o)
    {
        var p = Math.Min(o.Progress, o.Target);
        return o.Kind switch
        {
            ObjectiveKind.SellCartographic or ObjectiveKind.SellOrganic or ObjectiveKind.TradeProfit or ObjectiveKind.Bounties =>
                $"{Short(p)} / {Short(o.Target)} CR",
            ObjectiveKind.Distance or ObjectiveKind.Outward or ObjectiveKind.Homeward => $"{Group(Math.Floor(p))} / {Group(o.Target)} ly",
            ObjectiveKind.FuelScooped => $"{Group(Math.Floor(p))} / {Group(o.Target)} t",
            _ => $"{Group(Math.Floor(p))} / {Group(o.Target)}",
        };
    }

    public static string Group(double v) => v.ToString("#,0", Inv);

    /// <summary>"4.2M", "250k", "1.5B".</summary>
    public static string Short(double v) => Math.Abs(v) switch
    {
        >= 1e9 => (v / 1e9).ToString("0.##", Inv) + "B",
        >= 1e6 => (v / 1e6).ToString("0.#", Inv) + "M",
        >= 1e3 => (v / 1e3).ToString("0", Inv) + "k",
        _ => v.ToString("0", Inv),
    };

    public static string Credits(double v) => Short(v) + " CR";

    public static string Name(MissionCategory c) => c switch
    {
        MissionCategory.DataSales => "Data sales",
        _ => c.ToString(),
    };

    public static string Name(MissionTempo t) => t switch
    {
        MissionTempo.Timed => "Time-limited",
        _ => t.ToString(),
    };

    /// <summary>"2h 14m", "3d 4h", "12m", "under a minute".</summary>
    public static string Span(TimeSpan t)
    {
        if (t <= TimeSpan.Zero) return "0m";
        if (t.TotalMinutes < 1) return "under a minute";
        if (t.TotalHours < 1) return $"{(int)t.TotalMinutes}m";
        if (t.TotalDays < 1) return $"{(int)t.TotalHours}h {t.Minutes}m";
        return $"{(int)t.TotalDays}d {t.Hours}h";
    }
}
