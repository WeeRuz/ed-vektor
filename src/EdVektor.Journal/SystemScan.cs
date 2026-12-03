using System.Text.Json;

namespace EdVektor.Journal;

/// <summary>A ring or belt of a body, from its Scan.</summary>
/// <param name="Class">"Icy", "Rocky", "Metal rich" or "Metallic".</param>
/// <param name="InnerKm">Inner radius, km.</param>
/// <param name="OuterKm">Outer radius, km.</param>
public sealed record BodyRing(string Name, string Class, double InnerKm, double OuterKm)
{
    /// <summary>A belt (around a star) rather than a ring (around a planet).</summary>
    public bool IsBelt => Name.EndsWith(" Belt", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A signal on a body (biological, geological, …), from FSSBodySignals or SAASignalsFound.</summary>
/// <param name="Type">Short name: "Biological", "Geological", "Human", "Thargoid", "Guardian", "Other" or the game's own.</param>
public sealed record BodySignal(string Type, int Count);

/// <summary>Where you are with one species on a body: logged (1 of 3), sampled (2 of 3) or analysed (done).</summary>
public sealed record OrganicProgress(string Genus, string Species, int Stage);

/// <summary>A signal in the system that is not a body: a station, a carrier, a USS, a megaship…</summary>
/// <param name="Name">The name as the game shows it ("Unidentified signal source", "Hamilton Gateway").</param>
/// <param name="Type">The game's signal type: "USS", "FleetCarrier", "StationCoriolis", "Codex", "Megaship"…</param>
public sealed record SystemSignal(string Name, string Type)
{
    /// <summary>The game's own name for it ("$USS_HighGradeEmissions;"), or the name when it has none.</summary>
    public string RawName { get; init; } = Name;

    /// <summary>What kind it is beyond its name: the USS type ("Encoded emissions") or the phenomenon ("Life cloud").</summary>
    public string? Detail { get; init; }

    /// <summary>A USS's threat level (0 is none).</summary>
    public int? ThreatLevel { get; init; }

    /// <summary>The faction or power the USS belongs to.</summary>
    public string? Faction { get; init; }

    /// <summary>The faction's state the USS spawned for ("Boom"), when there is one.</summary>
    public string? State { get; init; }

    /// <summary>When the signal goes away (USS and other short lived signals).</summary>
    public DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>When the FSS found it.</summary>
    public DateTimeOffset SeenAt { get; init; }

    /// <summary>The group it is filed under (filters, notable signals).</summary>
    public SignalCategory Category => SignalCategories.Of(Type);

    /// <summary>Gone by <paramref name="now"/>: its time ran out.</summary>
    public bool IsExpired(DateTimeOffset now) => ExpiresAt is { } end && end <= now;
}

/// <summary>One body of the current system as the journal tells it. Filled in by Scan, signals and mapping.</summary>
public sealed class ScannedBody
{
    public ScannedBody(int bodyId, string name)
    {
        BodyId = bodyId;
        Name = name;
    }

    public int BodyId { get; }
    public string Name { get; internal set; }

    /// <summary>True once a Scan for the body has been seen (signals alone come in before it).</summary>
    public bool IsScanned { get; internal set; }

    /// <summary>When you first scanned the body.</summary>
    public DateTimeOffset? ScannedAt { get; internal set; }

    /// <summary>When you mapped the body with probes.</summary>
    public DateTimeOffset? MappedAt { get; internal set; }

    /// <summary>
    /// What the body orbits, nearest first, as (kind, body id) where kind is "Star", "Planet", "Ring" or "Null"
    /// (a barycentre). Empty for the main star.
    /// </summary>
    public IReadOnlyList<(string Kind, int Id)> Parents { get; internal set; } = [];

    public string? StarType { get; internal set; }
    public int? Subclass { get; internal set; }
    public string? Luminosity { get; internal set; }
    public string? PlanetClass { get; internal set; }
    public bool IsStar => StarType is not null;

    /// <summary>A star you can fuel scoop: the main sequence classes K, G, B, F, O, A, M and their giants.</summary>
    public bool IsScoopable => StarType is { Length: > 0 } t && "KGBFOAM".Contains(t[0]) && (t.Length == 1 || t[1] == '_');
    public bool IsPlanet => PlanetClass is not null;

    /// <summary>Solar masses for a star, Earth masses for a planet.</summary>
    public double Mass { get; internal set; }
    public double RadiusKm { get; internal set; }
    /// <summary>Surface gravity in g.</summary>
    public double? Gravity { get; internal set; }
    public double? TemperatureK { get; internal set; }
    /// <summary>Surface pressure in atmospheres.</summary>
    public double? PressureAtm { get; internal set; }
    public double DistanceLs { get; internal set; }
    /// <summary>Size of the orbit (semi-major axis) in light seconds, around what it orbits.</summary>
    public double? SemiMajorAxisLs { get; internal set; }
    public double? OrbitalPeriodDays { get; internal set; }
    /// <summary>Where it was on its orbit when scanned; null when the scan gave no orbit (a lone main star).</summary>
    public Orbit? Orbit { get; internal set; }
    public double? RotationDays { get; internal set; }
    public bool TidalLock { get; internal set; }
    public bool Landable { get; internal set; }
    /// <summary>e.g. "thin sulphur dioxide atmosphere"; empty when there is none.</summary>
    public string Atmosphere { get; internal set; } = "";
    public IReadOnlyList<(string Name, double Percent)> AtmosphereComposition { get; internal set; } = [];
    public string Volcanism { get; internal set; } = "";
    public string TerraformState { get; internal set; } = "";
    public bool Terraformable => TerraformState is "Terraformable" or "Terraforming" or "Terraformed";
    public IReadOnlyList<BodyRing> Rings { get; internal set; } = [];
    public IReadOnlyList<(string Name, double Percent)> Materials { get; internal set; } = [];
    /// <summary>Ice, rock and metal, in percent.</summary>
    public IReadOnlyList<(string Name, double Percent)> Composition { get; internal set; } = [];
    public double? AgeMillionYears { get; internal set; }
    public double? AbsoluteMagnitude { get; internal set; }

    /// <summary>The scan as the journal writes it, for the exobiology prediction (units as the journal has them).</summary>
    public RawScan Raw { get; } = new();

    /// <summary>The signal type symbols on the body, lower case ("$saa_signaltype_biological;").</summary>
    public IReadOnlyList<string> SignalSymbols { get; internal set; } = [];

    /// <summary>The system the body is in (set when the tracker adds it).</summary>
    public SystemScan? System { get; internal set; }

    /// <summary>Somebody had scanned it before (at your first scan of it).</summary>
    public bool WasDiscovered { get; internal set; } = true;
    /// <summary>Somebody had mapped it before (at your first scan of it).</summary>
    public bool WasMapped { get; internal set; } = true;
    /// <summary>Somebody has set foot on it; null when the game did not say.</summary>
    public bool? WasFootfalled { get; internal set; }

    /// <summary>You mapped it with probes (SAAScanComplete).</summary>
    public bool Mapped { get; internal set; }
    public int? ProbesUsed { get; internal set; }
    public int? EfficiencyTarget { get; internal set; }
    public bool MappedEfficiently => Mapped && ProbesUsed <= EfficiencyTarget;

    public IReadOnlyList<BodySignal> Signals { get; internal set; } = [];
    /// <summary>Genera on the body, known after mapping it (SAASignalsFound).</summary>
    public IReadOnlyList<string> Genuses { get; internal set; } = [];
    /// <summary>Species you have scanned with the genetic sampler, by species.</summary>
    public Dictionary<string, OrganicProgress> Organics { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int BioSignals => Signals.FirstOrDefault(s => s.Type == "Biological")?.Count ?? 0;
    public int GeoSignals => Signals.FirstOrDefault(s => s.Type == "Geological")?.Count ?? 0;

    /// <summary>You are the first to scan it.</summary>
    public bool FirstDiscovery => IsScanned && !WasDiscovered;

    /// <summary>
    /// A mapping counts as first when nobody had mapped it before. A Scan written after your own mapping already
    /// says WasMapped, so the first scan's answer is kept; nobody maps an undiscovered body first.
    /// </summary>
    public bool FirstMapping => !WasMapped || !WasDiscovered;

    /// <summary>Estimated value of the data as it is now (scanned, and mapped if you did).</summary>
    public long Value => !IsScanned ? 0
        : IsStar ? ExplorationValue.Star(StarType!, Mass, FirstDiscovery)
        : IsPlanet ? ExplorationValue.Planet(PlanetClass!, Terraformable, Mass, FirstDiscovery, Mapped, FirstMapping, MappedEfficiently)
        : 0;

    /// <summary>Estimated value once mapped efficiently (what it is worth going to); null for stars and belts.</summary>
    public long? MappedValue => IsScanned && IsPlanet
        ? ExplorationValue.Planet(PlanetClass!, Terraformable, Mass, FirstDiscovery, true, FirstMapping, Mapped ? MappedEfficiently : true)
        : null;

    /// <summary>
    /// Exobiology on the body: the species you have sampled, at Vista Genomics prices, five times over where nobody
    /// had set foot before you (the first footfall bonus). Species not sampled yet count through <see cref="BioEstimate"/>.
    /// </summary>
    public long BioValue => Organics.Values.Sum(o => ExobiologyValue.Of(o.Species) ?? 0) * (WasFootfalled == false ? 5 : 1);

    /// <summary>
    /// What the biological signals not sampled yet are likely worth, from the species prediction (0 without
    /// biological signals). Part of <see cref="TotalValue"/>.
    /// </summary>
    public long BioEstimate
    {
        get => _bioEstimate ?? Prediction?.Estimate ?? 0;
        set => _bioEstimate = value;
    }

    private long? _bioEstimate;

    /// <summary>Which species the body probably carries; null without biological signals. Worked out when asked.</summary>
    public BioPrediction? Prediction => System?.PredictionFor(this);

    /// <summary>
    /// Everything the body is worth to an explorer: the scan, mapping it (whether done or not), and its exobiology.
    /// </summary>
    public long TotalValue => Math.Max(Value, MappedValue ?? 0) + BioValue + BioEstimate;

    /// <summary>The body this one orbits directly, if that is a star or planet.</summary>
    public int? ParentBodyId => Parents.Count > 0 && Parents[0].Kind is "Star" or "Planet" ? Parents[0].Id : null;

    /// <summary>A moon: it orbits a planet.</summary>
    public bool IsMoon => Parents.Count > 0 && Parents[0].Kind == "Planet";
}

/// <summary>Scan values exactly as the journal writes them (SI units), for the exobiology prediction.</summary>
public sealed class RawScan
{
    public string? AtmosphereType { get; internal set; }
    public double? SurfaceGravityMs2 { get; internal set; }
    public double? SurfacePressurePa { get; internal set; }
    public double? RadiusM { get; internal set; }
    public double? SemiMajorAxisM { get; internal set; }
    public double? Eccentricity { get; internal set; }
    public double? InclinationDeg { get; internal set; }
    public double? OrbitalPeriodS { get; internal set; }
    public double? RotationPeriodS { get; internal set; }
    public double? MassEm { get; internal set; }
    public double? StellarMass { get; internal set; }
    /// <summary>Ice, rock and metal as fractions 0–1.</summary>
    public double[]? Composition { get; internal set; }
}

/// <summary>
/// Where a body (or barycentre) is on its orbit: the angles the journal gives, at the time of the scan. Angles in
/// degrees; the period in days.
/// </summary>
public sealed record Orbit(double SemiMajorAxisLs, double PeriodDays, double Eccentricity, double Periapsis,
    double AscendingNode, double MeanAnomaly, DateTimeOffset Epoch)
{
    /// <summary>
    /// The angle round the parent, seen from above, at the given time: the angles at the scan, moved on by the time
    /// since. Circular (the mean anomaly), which is close enough for a picture.
    /// </summary>
    public double AngleAt(DateTimeOffset now)
    {
        var turns = PeriodDays > 0 ? (now - Epoch).TotalDays / PeriodDays : 0;
        var a = AscendingNode + Periapsis + MeanAnomaly + 360 * (turns - Math.Floor(turns));
        return (a % 360 + 360) % 360;
    }

    internal static Orbit? Read(JsonElement e, DateTimeOffset at)
    {
        if (Num(e, "SemiMajorAxis") is not { } sma) return null;
        return new Orbit(sma / 299_792_458, (Num(e, "OrbitalPeriod") ?? 0) / 86400, Num(e, "Eccentricity") ?? 0,
            Num(e, "Periapsis") ?? 0, Num(e, "AscendingNode") ?? 0, Num(e, "MeanAnomaly") ?? 0, at);
    }

    private static double? Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}

/// <summary>The system you are in, with every body and signal the journal has told about since you arrived.</summary>
/// <summary>What became of a system's exploration data.</summary>
public enum DataStatus { None, Unsold, Sold, Lost }

public sealed class SystemScan
{
    public SystemScan(string name, long? address, DateTimeOffset arrived)
    {
        Name = name;
        Address = address;
        Arrived = arrived;
    }

    public string Name { get; }
    public long? Address { get; }
    public DateTimeOffset Arrived { get; }

    /// <summary>The last time you arrived here (the history keeps one entry per system).</summary>
    public DateTimeOffset LastVisit { get; internal set; }

    /// <summary>Scans or mapping here that you have not sold yet.</summary>
    public bool HasUnsoldData { get; internal set; }

    /// <summary>When Universal Cartographics last bought data from here.</summary>
    public DateTimeOffset? SoldAt { get; internal set; }

    /// <summary>When data from here was lost (you died before selling it).</summary>
    public DateTimeOffset? LostAt { get; internal set; }

    /// <summary>What became of the data: unsold, sold or lost (the latest of the two), or nothing scanned.</summary>
    public DataStatus Status => HasUnsoldData ? DataStatus.Unsold
        : LostAt is { } lost && (SoldAt is not { } sold || lost > sold) ? DataStatus.Lost
        : SoldAt is not null ? DataStatus.Sold
        : DataStatus.None;
    public (double X, double Y, double Z)? Position { get; internal set; }

    /// <summary>Bodies in the system, from the discovery scan (honk); null until then.</summary>
    public int? BodyCount { get; internal set; }
    /// <summary>Signals that are not bodies, from the discovery scan.</summary>
    public int? NonBodyCount { get; internal set; }
    /// <summary>How much of the system the honk revealed, 0 to 1.</summary>
    public double? HonkProgress { get; internal set; }
    /// <summary>Every body has been found (FSSAllBodiesFound).</summary>
    public bool AllBodiesFound { get; internal set; }

    public Dictionary<int, ScannedBody> Bodies { get; } = [];
    public List<SystemSignal> Signals { get; } = [];

    /// <summary>
    /// The star or planet your ship is at: where you arrived, dropped out of supercruise, came close or landed. The
    /// journal gives no position in between, so it stays at the last body until you reach another.
    /// </summary>
    public int? ShipBodyId { get; internal set; }

    /// <summary>Orbits of barycentres (ScanBaryCentre), by barycentre id.</summary>
    public Dictionary<int, Orbit> Barycentres { get; } = [];

    public IEnumerable<ScannedBody> Scanned => Bodies.Values.Where(b => b.IsScanned);

    /// <summary>Goes up every time something here changes, so worked-out predictions know when to redo.</summary>
    public int Version { get; internal set; }

    private readonly Dictionary<int, (int Version, BioPrediction? Prediction)> _predictions = [];

    /// <summary>The species prediction for a body, worked out once per change of the system.</summary>
    internal BioPrediction? PredictionFor(ScannedBody b)
    {
        lock (_predictions)
        {
            if (_predictions.TryGetValue(b.BodyId, out var c) && c.Version == Version) return c.Prediction;
        }
        BioPrediction? p;
        try { p = BioPredictor.Predict(this, b); }
        catch (Exception) { p = null; }  // A body the model cannot read gets no prediction rather than an error.
        lock (_predictions) _predictions[b.BodyId] = (Version, p);
        return p;
    }

    /// <summary>Bodies scanned that count towards the FSS total (stars and planets, not belt clusters).</summary>
    public int ScannedCount => Scanned.Count(b => b.IsStar || b.IsPlanet);

    /// <summary>The system's data as it is now, plus the bonus for finding every body.</summary>
    public long Value => Scanned.Sum(b => b.Value) + (AllBodiesFound && BodyCount is { } n ? 1000L * n : 0);

    /// <summary>What it would be worth with every scanned planet mapped.</summary>
    public long ValueIfMapped => Scanned.Sum(b => b.MappedValue ?? b.Value) + (AllBodiesFound && BodyCount is { } n ? 1000L * n : 0);
}

/// <summary>
/// Follows the system you are in through the journal: arrival, the discovery scan, body scans, signals, mapping and
/// organic samples. Arriving in another system starts a fresh <see cref="SystemScan"/>.
/// </summary>
/// <remarks>Not thread-safe. Feed it events oldest first.</remarks>
public sealed class SystemScanTracker : IJournalObserver
{
    /// <summary>The events it reads.</summary>
    public static readonly HashSet<string> Events = new(StringComparer.Ordinal)
    {
        "Location", "FSDJump", "CarrierJump", "FSSDiscoveryScan", "FSSAllBodiesFound", "Scan", "FSSBodySignals",
        "SAASignalsFound", "SAAScanComplete", "FSSSignalDiscovered", "ScanOrganic", "ScanBaryCentre",
        "SupercruiseExit", "ApproachBody", "ApproachSettlement", "Touchdown", "Liftoff",
    };

    /// <summary>The events the history reads as well: selling the data, and dying with it unsold.</summary>
    public static readonly HashSet<string> HistoryEvents = new(Events.Concat(["SellExplorationData", "MultiSellExplorationData", "Died"]),
        StringComparer.Ordinal);

    /// <summary>
    /// Every system seen, by address, when the tracker keeps history (null: only the current system is kept).
    /// Arriving again carries on with what was scanned there before.
    /// </summary>
    public Dictionary<long, SystemScan>? Known { get; init; }

    /// <summary>Events that move you to another system: reading history can start at the last of these.</summary>
    public static readonly HashSet<string> ArrivalEvents = new(StringComparer.Ordinal) { "Location", "FSDJump", "CarrierJump" };

    public SystemScan? Current { get; private set; }

    public bool Wants(string eventName) => Events.Contains(eventName);

    void IJournalObserver.Observe(string eventName, DateTimeOffset timestamp, JsonElement data) => Observe(eventName, timestamp, data);

    /// <summary>Applies one event; true when the current system changed.</summary>
    public bool Observe(string eventName, DateTimeOffset timestamp, JsonElement e)
    {
        var changed = ObserveCore(eventName, timestamp, e);
        if (changed && Current is { } c) c.Version++;
        return changed;
    }

    private bool ObserveCore(string eventName, DateTimeOffset timestamp, JsonElement e)
    {
        switch (eventName)
        {
            case "SellExplorationData" or "MultiSellExplorationData":
                return Sold(e, timestamp);

            case "Died":
            {
                if (Known is null) return false;
                foreach (var s in Known.Values.Where(s => s.HasUnsoldData))
                {
                    s.HasUnsoldData = false;
                    s.LostAt = timestamp;
                }
                return true;
            }

            case "Location" or "FSDJump" or "CarrierJump":
            {
                var arrived = Arrive(e, timestamp);
                return ShipAt(e) || arrived;
            }
        }

        var sys = Current;
        if (sys is null) return false;
        // Events of another system (a scan of somewhere else, late lines) are left out.
        if (Long(e, "SystemAddress") is { } address && sys.Address is { } here && address != here) return false;

        switch (eventName)
        {
            case "FSSDiscoveryScan":
                sys.BodyCount = Int(e, "BodyCount") ?? sys.BodyCount;
                sys.NonBodyCount = Int(e, "NonBodyCount") ?? sys.NonBodyCount;
                sys.HonkProgress = Double(e, "Progress") ?? sys.HonkProgress;
                return true;

            case "FSSAllBodiesFound":
                sys.AllBodiesFound = true;
                if (Int(e, "Count") is { } count) sys.BodyCount = count;
                return true;

            case "Scan":
            {
                var scanned = OnScan(sys, e, timestamp);
                if (scanned) sys.HasUnsoldData = true;
                return scanned;
            }

            case "ScanBaryCentre":
            {
                if (Int(e, "BodyID") is not { } id || Orbit.Read(e, timestamp) is not { } orbit) return false;
                sys.Barycentres[id] = orbit;
                return true;
            }

            case "FSSBodySignals" or "SAASignalsFound":
            {
                if (BodyOf(sys, e) is not { } body) return false;
                if (e.TryGetProperty("Signals", out var signals) && signals.ValueKind == JsonValueKind.Array)
                    body.Signals = signals.EnumerateArray()
                        .Select(s => new BodySignal(SignalType(Str(s, "Type"), Str(s, "Type_Localised")), Int(s, "Count") ?? 0))
                        .ToList();
                if (e.TryGetProperty("Signals", out var symbols) && symbols.ValueKind == JsonValueKind.Array)
                    body.SignalSymbols = [.. symbols.EnumerateArray().Select(s => Str(s, "Type")?.ToLowerInvariant()).OfType<string>()];
                if (e.TryGetProperty("Genuses", out var genuses) && genuses.ValueKind == JsonValueKind.Array)
                {
                    var names = genuses.EnumerateArray()
                        .Select(g => Str(g, "Genus_Localised") ?? Str(g, "Genus") ?? "")
                        .Where(n => n.Length > 0)
                        .ToList();
                    if (names.Count > 0) body.Genuses = names;
                }
                return true;
            }

            case "SAAScanComplete":
            {
                if (BodyOf(sys, e) is not { } body) return false;
                body.Mapped = true;
                body.MappedAt ??= timestamp;
                sys.HasUnsoldData = true;
                body.ProbesUsed = Int(e, "ProbesUsed");
                body.EfficiencyTarget = Int(e, "EfficiencyTarget");
                return true;
            }

            case "FSSSignalDiscovered":
            {
                var name = Str(e, "SignalName_Localised") ?? Str(e, "SignalName");
                if (name is null) return false;
                var type = Str(e, "SignalType") ?? (Bool(e, "IsStation") == true ? "Station" : Str(e, "USSType") is not null ? "USS" : "Other");
                var raw = Str(e, "SignalName") ?? name;
                var signal = new SystemSignal(name, type)
                {
                    RawName = raw,
                    Detail = NonEmpty(Str(e, "USSType_Localised")) ?? SignalCategories.Phenomenon(raw),
                    ThreatLevel = Int(e, "ThreatLevel"),
                    Faction = NonEmpty(Str(e, "SpawningFaction_Localised") ?? Str(e, "SpawningFaction")) ?? NonEmpty(Str(e, "SpawningPower")),
                    State = NonEmpty(Str(e, "SpawningState_Localised") ?? Str(e, "SpawningState")),
                    ExpiresAt = Double(e, "TimeRemaining") is { } left and > 0 ? timestamp.AddSeconds(left) : null,
                    SeenAt = timestamp,
                };
                // The same signal can be written again (re-scans, after loading the game). Signals that run out (a USS)
                // share their name with many others: the same one runs out at the same time.
                var same = sys.Signals.FindIndex(s => s.Type == type && s.RawName == raw && s.Name == name
                    && (s.ExpiresAt is null || signal.ExpiresAt is null
                        ? s.ExpiresAt is null && signal.ExpiresAt is null
                        : s.Faction == signal.Faction && Math.Abs((s.ExpiresAt.Value - signal.ExpiresAt.Value).TotalSeconds) < 15));
                if (same >= 0) return false;
                sys.Signals.Add(signal);
                return true;
            }

            case "SupercruiseExit" or "ApproachBody" or "ApproachSettlement" or "Touchdown" or "Liftoff":
                return ShipAt(e);

            case "ScanOrganic":
            {
                if (Int(e, "Body") is not { } id || !sys.Bodies.TryGetValue(id, out var body)) return false;
                var species = Str(e, "Species_Localised") ?? Str(e, "Species");
                if (species is null) return false;
                var stage = Str(e, "ScanType") switch { "Log" => 1, "Sample" => 2, "Analyse" => 3, _ => 0 };
                var genus = Str(e, "Genus_Localised") ?? Str(e, "Genus") ?? "";
                body.Organics[species] = new OrganicProgress(genus, species, stage);
                return true;
            }
        }
        return false;
    }

    /// <summary>Moves the ship to the body the event names, if it is a star or planet (not a station or a ring).</summary>
    private bool ShipAt(JsonElement e)
    {
        if (Current is not { } sys || Int(e, "BodyID") is not { } id) return false;
        if (Str(e, "BodyType") is { } type && type is not ("Star" or "Planet")) return false;
        if (sys.ShipBodyId == id) return false;
        sys.ShipBodyId = id;
        return true;
    }

    private bool Arrive(JsonElement e, DateTimeOffset timestamp)
    {
        var name = Str(e, "StarSystem");
        if (name is null) return false;
        var address = Long(e, "SystemAddress");
        // Location after loading the game, or a carrier jump with you not aboard: same system, keep what is known.
        if (Current is { } now && (address is not null && now.Address == address || address is null && now.Name == name))
            return false;
        if (Known is not null && address is { } a && Known.TryGetValue(a, out var again))
            Current = again;
        else
        {
            Current = new SystemScan(name, address, timestamp) { Position = Position(e) };
            if (Known is not null && address is { } key) Known[key] = Current;
        }
        Current.LastVisit = timestamp;
        return true;
    }

    /// <summary>Universal Cartographics bought the data of the systems the event names.</summary>
    private bool Sold(JsonElement e, DateTimeOffset timestamp)
    {
        if (Known is null) return false;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (e.TryGetProperty("Systems", out var systems) && systems.ValueKind == JsonValueKind.Array)
            foreach (var s in systems.EnumerateArray())
                if (s.ValueKind == JsonValueKind.String && s.GetString() is { } n) names.Add(n);
        if (e.TryGetProperty("Discovered", out var discovered) && discovered.ValueKind == JsonValueKind.Array)
            foreach (var d in discovered.EnumerateArray())
                if (d.ValueKind == JsonValueKind.Object && Str(d, "SystemName") is { } n) names.Add(n);
        var any = false;
        foreach (var s in Known.Values.Where(s => names.Contains(s.Name)))
        {
            s.HasUnsoldData = false;
            s.SoldAt = timestamp;
            any = true;
        }
        return any;
    }

    private static bool OnScan(SystemScan sys, JsonElement e, DateTimeOffset timestamp)
    {
        if (Int(e, "BodyID") is not { } id || Str(e, "BodyName") is not { } name) return false;
        if (!sys.Bodies.TryGetValue(id, out var b)) sys.Bodies[id] = b = new ScannedBody(id, name) { System = sys };
        var first = !b.IsScanned;
        b.Name = name;
        b.IsScanned = true;
        b.ScannedAt ??= timestamp;

        if (e.TryGetProperty("Parents", out var parents) && parents.ValueKind == JsonValueKind.Array)
        {
            var list = new List<(string, int)>();
            foreach (var p in parents.EnumerateArray())
                if (p.ValueKind == JsonValueKind.Object)
                    foreach (var prop in p.EnumerateObject())
                        if (prop.Value.ValueKind == JsonValueKind.Number) list.Add((prop.Name, prop.Value.GetInt32()));
            b.Parents = list;
        }

        b.StarType = Str(e, "StarType") ?? b.StarType;
        b.Subclass = Int(e, "Subclass") ?? b.Subclass;
        b.Luminosity = Str(e, "Luminosity") ?? b.Luminosity;
        b.PlanetClass = Str(e, "PlanetClass") ?? b.PlanetClass;
        b.Mass = Double(e, b.IsStar ? "StellarMass" : "MassEM") ?? b.Mass;
        if (Double(e, "Radius") is { } r) b.RadiusKm = r / 1000;
        if (Double(e, "SurfaceGravity") is { } g) b.Gravity = g / 9.80665;
        b.TemperatureK = Double(e, "SurfaceTemperature") ?? b.TemperatureK;
        if (Double(e, "SurfacePressure") is { } pa) b.PressureAtm = pa / 101325;
        b.DistanceLs = Double(e, "DistanceFromArrivalLS") ?? b.DistanceLs;
        if (Double(e, "SemiMajorAxis") is { } sma) b.SemiMajorAxisLs = sma / 299_792_458;
        if (Double(e, "OrbitalPeriod") is { } op) b.OrbitalPeriodDays = op / 86400;
        b.Orbit = Orbit.Read(e, timestamp) ?? b.Orbit;
        if (Double(e, "RotationPeriod") is { } rp) b.RotationDays = rp / 86400;
        b.TidalLock = Bool(e, "TidalLock") ?? b.TidalLock;
        b.Landable = Bool(e, "Landable") ?? b.Landable;
        b.Atmosphere = Str(e, "Atmosphere") ?? b.Atmosphere;
        b.Volcanism = Str(e, "Volcanism") ?? b.Volcanism;
        b.TerraformState = Str(e, "TerraformState") ?? b.TerraformState;
        b.AgeMillionYears = Double(e, "Age_MY") ?? b.AgeMillionYears;
        b.AbsoluteMagnitude = Double(e, "AbsoluteMagnitude") ?? b.AbsoluteMagnitude;
        var raw = b.Raw;
        raw.AtmosphereType = Str(e, "AtmosphereType") ?? raw.AtmosphereType;
        raw.SurfaceGravityMs2 = Double(e, "SurfaceGravity") ?? raw.SurfaceGravityMs2;
        raw.SurfacePressurePa = Double(e, "SurfacePressure") ?? raw.SurfacePressurePa;
        raw.RadiusM = Double(e, "Radius") ?? raw.RadiusM;
        raw.SemiMajorAxisM = Double(e, "SemiMajorAxis") ?? raw.SemiMajorAxisM;
        raw.Eccentricity = Double(e, "Eccentricity") ?? raw.Eccentricity;
        raw.InclinationDeg = Double(e, "OrbitalInclination") ?? raw.InclinationDeg;
        raw.OrbitalPeriodS = Double(e, "OrbitalPeriod") ?? raw.OrbitalPeriodS;
        raw.RotationPeriodS = Double(e, "RotationPeriod") ?? raw.RotationPeriodS;
        raw.MassEm = Double(e, "MassEM") ?? raw.MassEm;
        raw.StellarMass = Double(e, "StellarMass") ?? raw.StellarMass;
        if (e.TryGetProperty("Composition", out var rc) && rc.ValueKind == JsonValueKind.Object)
            raw.Composition = [Double(rc, "Ice") ?? 0, Double(rc, "Rock") ?? 0, Double(rc, "Metal") ?? 0];
        if (Shares(e, "AtmosphereComposition", "Name", "Percent") is { Count: > 0 } atmo) b.AtmosphereComposition = atmo;
        if (Shares(e, "Materials", "Name", "Percent") is { Count: > 0 } mats) b.Materials = mats;
        if (e.TryGetProperty("Composition", out var comp) && comp.ValueKind == JsonValueKind.Object)
            b.Composition = comp.EnumerateObject()
                .Where(p => p.Value.ValueKind == JsonValueKind.Number)
                .Select(p => (p.Name, p.Value.GetDouble() * 100))
                .ToList();
        if (e.TryGetProperty("Rings", out var rings) && rings.ValueKind == JsonValueKind.Array)
            b.Rings = rings.EnumerateArray()
                .Select(x => new BodyRing(Str(x, "Name") ?? "", RingClass(Str(x, "RingClass")),
                    (Double(x, "InnerRad") ?? 0) / 1000, (Double(x, "OuterRad") ?? 0) / 1000))
                .ToList();

        // WasDiscovered and WasMapped as they were at your first scan (a later scan can already count yours).
        if (first)
        {
            b.WasDiscovered = Bool(e, "WasDiscovered") ?? true;
            b.WasMapped = Bool(e, "WasMapped") ?? true;
        }
        b.WasFootfalled = Bool(e, "WasFootfalled") ?? b.WasFootfalled;
        return true;
    }

    /// <summary>The body an event is about; a stub when it has not been scanned yet (signals come first).</summary>
    private static ScannedBody? BodyOf(SystemScan sys, JsonElement e)
    {
        if (Int(e, "BodyID") is not { } id) return null;
        if (sys.Bodies.TryGetValue(id, out var body)) return body;
        var name = Str(e, "BodyName");
        if (name is null) return null;
        return sys.Bodies[id] = new ScannedBody(id, name) { System = sys };
    }

    internal static string SignalType(string? type, string? localised) => type switch
    {
        "$SAA_SignalType_Biological;" => "Biological",
        "$SAA_SignalType_Geological;" => "Geological",
        "$SAA_SignalType_Human;" => "Human",
        "$SAA_SignalType_Thargoid;" => "Thargoid",
        "$SAA_SignalType_Guardian;" => "Guardian",
        "$SAA_SignalType_Other;" => "Other",
        _ => localised ?? type ?? "Other",
    };

    private static string RingClass(string? c) => c switch
    {
        "eRingClass_Icy" => "Icy",
        "eRingClass_Rocky" => "Rocky",
        "eRingClass_MetalRich" => "Metal rich",
        "eRingClass_Metalic" => "Metallic",
        _ => c ?? "",
    };

    private static List<(string, double)>? Shares(JsonElement e, string key, string nameKey, string valueKey)
    {
        if (!e.TryGetProperty(key, out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        return arr.EnumerateArray()
            .Select(x => (Str(x, nameKey + "_Localised") ?? Str(x, nameKey) ?? "", Double(x, valueKey) ?? 0))
            .Where(x => x.Item1.Length > 0)
            .ToList();
    }

    private static (double, double, double)? Position(JsonElement e)
    {
        if (!e.TryGetProperty("StarPos", out var p) || p.ValueKind != JsonValueKind.Array || p.GetArrayLength() != 3) return null;
        return (p[0].GetDouble(), p[1].GetDouble(), p[2].GetDouble());
    }

    private static string? Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? Long(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.TryGetInt64(out var l) ? l : (long)v.GetDouble()
            : null;

    private static int? Int(JsonElement e, string key) => Long(e, key) is { } l ? (int)l : null;

    private static double? Double(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static string? NonEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    private static bool? Bool(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
}
