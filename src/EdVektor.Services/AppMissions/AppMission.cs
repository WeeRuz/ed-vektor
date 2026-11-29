namespace EdVektor.Services.AppMissions;

/// <summary>What a Vektor Mission is about. Each has its own colour and glyph on the pages.</summary>
public enum MissionCategory
{
    /// <summary>Finding bodies: water worlds, first discoveries, big systems.</summary>
    Exploration,
    /// <summary>Mapping with probes: efficiency, first mapped, planet classes.</summary>
    Cartography,
    /// <summary>Life: biological signals, species analysed, genera.</summary>
    Exobiology,
    /// <summary>Strange stars: neutron stars, black holes, Wolf-Rayets, carbon stars.</summary>
    Stellar,
    /// <summary>Getting about: jumps, light years, neutron boosts, fuel scooped, farther from Sol.</summary>
    Travel,
    /// <summary>Boots and skids: landings, footfall, high gravity, postcards.</summary>
    Surface,
    /// <summary>Selling what you found: cartographic and organic data.</summary>
    DataSales,
    /// <summary>The populated worlds: trade, missions, bounties, stations.</summary>
    Commerce,
}

/// <summary>How hard a Vektor Mission is; it decides the size of the goal and the points.</summary>
public enum MissionDifficulty { Easy, Medium, Hard, Elite }

/// <summary>How long a Vektor Mission lives.</summary>
public enum MissionTempo
{
    /// <summary>On the board for the day (UTC); done by the end of the day.</summary>
    Daily,
    /// <summary>On the board for the week (from Thursday 07:00 UTC, the game's weekly tick); done by its end.</summary>
    Weekly,
    /// <summary>Turns up now and then, leaves the board after a few hours; once taken, a short clock runs.</summary>
    Timed,
    /// <summary>A standing contract: no clock at all, a new one takes its place on the board a while after.</summary>
    Contract,
}

public enum MissionState { Offered, Active, Completed, Failed, Abandoned }

/// <summary>What a mission needs from where you are and what you play.</summary>
public enum MissionNeeds
{
    Anywhere,
    /// <summary>On foot: Odyssey.</summary>
    Odyssey,
    /// <summary>Somewhere to sell data: populated space, or docked lately (a carrier out in the black counts).</summary>
    SellPoint,
    /// <summary>Stations, markets and mission boards: the Bubble or Colonia.</summary>
    Populated,
}

/// <summary>What one objective counts. <see cref="MissionObjective.Param"/> and <see cref="MissionObjective.Threshold"/> narrow it.</summary>
public enum ObjectiveKind
{
    /// <summary>Scan bodies of a planet class (Param), or any body.</summary>
    ScanClass,
    /// <summary>Scan bodies of a planet class (Param, or any) that nobody had discovered.</summary>
    DiscoverClass,
    /// <summary>Scan terraformable bodies.</summary>
    ScanTerraformable,
    /// <summary>Scan landable bodies with an atmosphere.</summary>
    ScanLandableAtmosphere,
    /// <summary>Scan ringed bodies.</summary>
    ScanRinged,
    /// <summary>Scan stars of a group (Param: see <see cref="MissionText.StarGroups"/>).</summary>
    ScanStar,
    /// <summary>Find every body in systems (FSSAllBodiesFound).</summary>
    FullScan,
    /// <summary>Honk a system with at least Threshold bodies.</summary>
    BigSystem,
    /// <summary>Map bodies with probes (any, or of a planet class in Param).</summary>
    Map,
    /// <summary>Map bodies within the efficiency target.</summary>
    MapEfficient,
    /// <summary>Map bodies nobody had mapped.</summary>
    MapFirst,
    /// <summary>Find bodies with at least Threshold biological signals.</summary>
    BioPlanet,
    /// <summary>Analyse species (the third sample).</summary>
    Analyse,
    /// <summary>Analyse species of a genus (Param).</summary>
    AnalyseGenus,
    /// <summary>Analyse species of different genera.</summary>
    Genera,
    /// <summary>New codex entries.</summary>
    Codex,
    Jumps,
    /// <summary>Light years jumped.</summary>
    Distance,
    /// <summary>Jumps of at least Threshold ly.</summary>
    LongJump,
    NeutronBoost,
    /// <summary>Tonnes of fuel scooped.</summary>
    FuelScooped,
    /// <summary>Light years farther from Sol than when taken (a goal, not a sum).</summary>
    Outward,
    /// <summary>Light years nearer Sol than when taken.</summary>
    Homeward,
    /// <summary>Touchdowns on bodies (Threshold: at least that gravity in g, 0 for any).</summary>
    Landing,
    /// <summary>Touchdowns on bodies with an atmosphere.</summary>
    LandAtmosphere,
    /// <summary>On foot on different bodies.</summary>
    Footfall,
    /// <summary>Screenshots in a system with a star of a group (Param), or anywhere.</summary>
    Postcard,
    /// <summary>Credits of cartographic data sold.</summary>
    SellCartographic,
    /// <summary>Credits of organic data sold.</summary>
    SellOrganic,
    /// <summary>Game missions completed.</summary>
    GameMissions,
    /// <summary>Credits of trade profit.</summary>
    TradeProfit,
    /// <summary>Credits of bounties collected (killed for).</summary>
    Bounties,
    /// <summary>Docked at different stations.</summary>
    Stations,
    /// <summary>FSD injections synthesised.</summary>
    JumponiumSynthesis,
}

/// <summary>One thing to do in a mission: what is counted, how far, and how far you are.</summary>
public sealed class MissionObjective
{
    public ObjectiveKind Kind { get; set; }

    /// <summary>A planet class, star group or genus, when the kind is narrowed by one.</summary>
    public string? Param { get; set; }

    /// <summary>A least amount: ly for a long jump, g for a landing, signals for a bio planet, bodies for a big system.</summary>
    public double Threshold { get; set; }

    public double Target { get; set; }
    public double Progress { get; set; }

    /// <summary>Where you started, for Outward and Homeward (ly from Sol when taken); null until known.</summary>
    public double? Base { get; set; }

    /// <summary>What was already counted (bodies, genera, stations), so a rescan is not counted twice.</summary>
    public List<string> Seen { get; set; } = [];

    /// <summary>"Scan 3 water worlds".</summary>
    public string Text { get; set; } = "";

    public bool IsDone => Progress >= Target;

    /// <summary>0 to 1.</summary>
    public double Fraction => Target <= 0 ? 1 : Math.Clamp(Progress / Target, 0, 1);

    public MissionObjective Copy() => new()
    {
        Kind = Kind, Param = Param, Threshold = Threshold, Target = Target, Progress = Progress, Base = Base, Seen = [.. Seen], Text = Text,
    };
}

/// <summary>
/// One Vektor Mission: made up by the <see cref="MissionGenerator"/>, offered on the Vektor Mission Board, taken (or turned
/// down), counted from the journal and, done, worth accolade points. Plain properties so it saves as JSON.
/// </summary>
public sealed class AppMission
{
    /// <summary>"VK-0412": unique, shown on the card.</summary>
    public string Id { get; set; } = "";
    /// <summary>Which template made it.</summary>
    public string Template { get; set; } = "";
    public MissionCategory Category { get; set; }
    public MissionDifficulty Difficulty { get; set; }
    public MissionTempo Tempo { get; set; }
    public MissionNeeds Needs { get; set; }

    /// <summary>"Operation Silent Tide" or "Ocean census".</summary>
    public string Title { get; set; } = "";
    /// <summary>Who asks: "Outer Rim Cartographic Society".</summary>
    public string Issuer { get; set; } = "";
    /// <summary>A line or two of story.</summary>
    public string Briefing { get; set; } = "";

    public List<MissionObjective> Objectives { get; set; } = [];

    /// <summary>The reward in accolade points (before any streak bonus).</summary>
    public int Points { get; set; }
    /// <summary>Daily streak points added when it was done.</summary>
    public int Bonus { get; set; }

    public DateTimeOffset OfferedAt { get; set; }
    /// <summary>When it leaves the board if not taken; null for a contract.</summary>
    public DateTimeOffset? OfferEnds { get; set; }
    /// <summary>A timed mission's clock once taken.</summary>
    public TimeSpan? Window { get; set; }

    public DateTimeOffset? AcceptedAt { get; set; }
    /// <summary>Done by then, or failed; null for a contract.</summary>
    public DateTimeOffset? Deadline { get; set; }
    /// <summary>When it was completed, failed or abandoned.</summary>
    public DateTimeOffset? EndedAt { get; set; }

    public MissionState State { get; set; }

    public bool IsDone => Objectives.Count > 0 && Objectives.All(o => o.IsDone);

    /// <summary>All objectives together, 0 to 1.</summary>
    public double Fraction => Objectives.Count == 0 ? 0 : Objectives.Average(o => o.Fraction);

    public int TotalPoints => Points + Bonus;

    public AppMission Copy()
    {
        var m = (AppMission)MemberwiseClone();
        m.Objectives = [.. Objectives.Select(o => o.Copy())];
        return m;
    }
}
