namespace EdVektor.Services.Alerts;

/// <summary>How an alert looks: the colour of its edge and value.</summary>
public enum AlertTone
{
    /// <summary>Ice cyan: something to know.</summary>
    Info,
    /// <summary>Gold: worth money (a valuable body, a payout).</summary>
    Gold,
    /// <summary>Green: good news (biology, a deal).</summary>
    Good,
    /// <summary>Yellow: take care.</summary>
    Warn,
    /// <summary>Red: danger.</summary>
    Bad,
}

/// <summary>
/// One kind of alert the app can give. Each has a switch for its toast and one for its voice on System › Alerts,
/// saved by <see cref="Key"/> (never change a key: the saved switches would be lost).
/// </summary>
/// <param name="Key">Stable id, the key of its settings.</param>
/// <param name="Group">"Exploration", "Exobiology", "Navigation", "Trade"...</param>
/// <param name="Title">Name on System › Alerts.</param>
/// <param name="Example">What the voice says, as an example.</param>
/// <param name="ToastByDefault">The toast is on until switched off.</param>
/// <param name="VoiceByDefault">The voice is on until switched off.</param>
public sealed record AlertKind(string Key, string Group, string Title, string Example, bool ToastByDefault, bool VoiceByDefault)
{
    public static readonly AlertKind ValuableBody = new("valuable_body", "Exploration", "Valuable body",
        "\"Earth-like world, A 3. Worth about 2.4 million when mapped.\"", true, true);

    public static readonly AlertKind BioSignals = new("bio_signals", "Exobiology", "Biological signals",
        "\"3 biological signals on A 2 a. Likely worth 4 million.\"", true, true);

    public static readonly AlertKind SpeciesAnalysed = new("species_analysed", "Exobiology", "Species analysed",
        "\"Stratum Tectonicas analysed. Worth 97 million with first footfall.\"", true, true);

    public static readonly AlertKind AllBodiesFound = new("all_bodies", "Exploration", "System fully scanned",
        "\"All 14 bodies found. The system is worth about 12 million.\"", false, false);

    public static readonly AlertKind NotScoopable = new("not_scoopable", "Navigation", "Next star can't be scooped",
        "\"Next star is not scoopable. T Tauri star.\"", true, true);

    public static readonly AlertKind SpecialStar = new("special_star", "Navigation", "Neutron, white dwarf or black hole next",
        "\"Neutron star next. Not scoopable.\"", false, false);

    public static readonly AlertKind RefuelHere = new("refuel_here", "Navigation", "Refuel stop reached (planned route)",
        "\"Refuel stop. Scoop the star here.\"", true, true);

    public static readonly AlertKind SpanshKnowsMore = new("spansh_more_bodies", "Exploration", "Spansh knows more bodies than EDSM",
        "\"Spansh knows 3 bodies here, EDSM only 1. Consider scanning the system.\"", true, false);

    public static readonly AlertKind SpanshLacksBodies = new("spansh_lacks_bodies", "Exploration", "EDSM knows more bodies than Spansh",
        "\"EDSM knows 4 bodies here, Spansh none. Consider scanning the system.\"", true, false);

    public static readonly AlertKind HighGravity = new("high_gravity", "Navigation", "High-gravity planet ahead (2 g and up)",
        "\"Careful. A 2 a has 2.4 g.\"", true, true);

    public static readonly AlertKind MissionDone = new("mission_done", "Missions", "Mission ready to hand in",
        "\"Mission complete. Hand it in at Jameson Memorial.\"", true, true);

    public static readonly AlertKind MassacreDone = new("massacre_done", "Missions", "Massacre kills done",
        "\"Massacre stack complete. All 60 kills against the Pirates done.\"", true, true);

    public static readonly AlertKind MissionExpiring = new("mission_expiring", "Missions", "Mission expires within an hour",
        "\"Mission expires in 45 minutes. Deliver 20 units of Gold.\"", true, false);

    public static readonly AlertKind MiningMotherlode = new("mining_motherlode", "Mining", "Motherlode asteroid",
        "\"Motherlode. Void Opals. Crack it.\"", true, true);

    public static readonly AlertKind MiningProspect = new("mining_prospect", "Mining", "Asteroid worth mining (your targets)",
        "\"Good asteroid. Platinum, 32 percent.\"", true, true);

    public static readonly AlertKind MiningHoldFull = new("mining_hold_full", "Mining", "Cargo hold full while mining",
        "\"Cargo hold full. 256 tonnes.\"", true, true);

    public static readonly AlertKind CarrierJumpSoon = new("carrier_jump_soon", "Fleet carrier", "Carrier jumps in 5 minutes",
        "\"Carrier jumps to Colonia in 5 minutes. Lockdown soon.\"", true, true);

    public static readonly AlertKind CarrierArrived = new("carrier_arrived", "Fleet carrier", "Carrier arrived",
        "\"Carrier arrived in Colonia.\"", true, false);

    public static readonly AlertKind CarrierReady = new("carrier_ready", "Fleet carrier", "Carrier ready to jump again",
        "\"Carrier ready to jump again.\"", true, false);

    public static readonly AlertKind AppMissionOffered = new("app_mission_offered", "Accolades", "New time-limited Vektor Mission",
        "\"New time-limited Vektor Mission. Probe precision, 40 points.\"", true, false);

    public static readonly AlertKind WantedHere = new("wanted_here", "Crime", "Arriving where you are wanted",
        "\"Warning. Wanted in Santy by The Dark Wheel.\"", true, true);

    public static readonly AlertKind IllegalCargo = new("illegal_cargo", "Market", "Cargo illegal in this system",
        "\"Warning. Narcotics is illegal in Lave.\"", true, true);

    /// <summary>Every kind, in the order System › Alerts lists them.</summary>
    public static readonly IReadOnlyList<AlertKind> All =
        [ValuableBody, BioSignals, SpeciesAnalysed, AllBodiesFound, NotScoopable, SpecialStar, RefuelHere, SpanshKnowsMore, SpanshLacksBodies, HighGravity,
         MissionDone, MassacreDone, MissionExpiring, MiningMotherlode, MiningProspect, MiningHoldFull,
         CarrierJumpSoon, CarrierArrived, CarrierReady, AppMissionOffered, WantedHere, IllegalCargo];

    /// <summary>A kind by its key; null when there is no such kind.</summary>
    public static AlertKind? Find(string key) => All.FirstOrDefault(k => k.Key == key);
}

/// <summary>
/// One alert: what the toast shows and what the voice says. Made by the watchers (or any page, e.g. Market's deals)
/// and handed to the app's alert service, which shows, speaks and logs it as its kind's switches say.
/// </summary>
/// <param name="Kind">What kind it is (its switches).</param>
/// <param name="Title">The toast's big line: "Earth-like world · A 3".</param>
/// <param name="Text">The toast's small line: "Terraformable · not mapped by anyone".</param>
/// <param name="Speech">What the voice says; empty for nothing.</param>
/// <param name="Tone">Its colour.</param>
/// <param name="Value">A value shown big on the toast ("2.4M CR"), or null.</param>
/// <param name="Time">When it happened.</param>
public sealed record Alert(AlertKind Kind, string Title, string Text, string Speech, AlertTone Tone, string? Value, DateTimeOffset Time)
{
    /// <summary>Said again within this time, the same alert is left out (the journal can write things twice).</summary>
    public static readonly TimeSpan Repeat = TimeSpan.FromSeconds(20);
}
