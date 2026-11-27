using System.Text.Json;
using EdVektor.Journal;

namespace EdVektor.Services.Accolades;

/// <summary>Who holds a body record: the value, which body, where and when, and what it beat.</summary>
public sealed record BodyRecord(double Value, string Body, string System, long? Address, int BodyId, DateTimeOffset Time, double? Beat, bool Star);

/// <summary>The first time a rare find was made.</summary>
public sealed record FindRecord(string Body, string System, DateTimeOffset Time);

/// <summary>Who holds a feat: the value, what it was (where, which body, which species), when, and what it beat.</summary>
public sealed record FeatRecord(double Value, string What, DateTimeOffset Time, double? Beat);

/// <summary>
/// Accolades › Personal Records, worked out from the journal: the biggest, smallest, hottest… body of each class you
/// have scanned, the rare finds (an Earth-like world at a neutron star, a moon of a moon), the feats of travel, landing
/// and exobiology (the longest jump, the lowest fuel, the dearest species), the totals and the milestones they reach.
/// Beating a record, making a find or reaching a milestone is an <see cref="Accolade"/>: it goes on the
/// <see cref="Timeline"/> and adds to the <see cref="Score"/>. The first record of a class is set quietly (there is
/// nothing to beat yet). Based on Elite Nexus's Personal Records, made into accolades (WeeRuz 2026-11-27).
/// </summary>
/// <remarks>Not thread-safe. Feed it events oldest first. Accolades while reading history are taken with
/// <see cref="TakeNews"/> and dropped; live ones are the news to celebrate.</remarks>
public sealed class PersonalRecords
{
    /// <summary>Every how many light years from Sol is worth a word: going further each jump is no news, a new thousand is.</summary>
    public const double SolMilestone = 1000;

    /// <summary>At most this many accolades are kept on the timeline (the newest).</summary>
    public const int TimelineSize = 500;

    public static readonly HashSet<string> Events = new(SystemScanTracker.Events.Concat(
    [
        "JetConeBoost", "Synthesis", "FuelScoop", "LoadGame", "Shutdown", "Disembark", "SellOrganicData",
        "SellExplorationData", "MultiSellExplorationData",
    ]), StringComparer.Ordinal);

    private readonly SystemScanTracker _scan = new();
    private readonly HashSet<(long, int)> _scanned = [];
    private readonly HashSet<(long, int)> _mapped = [];
    private readonly HashSet<(long, int)> _footfalls = [];
    private readonly HashSet<string> _species = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(long, int), HashSet<string>> _speciesOnBody = [];
    private readonly List<Accolade> _news = [];
    private readonly LinkedList<Accolade> _timeline = new();
    private double? _boost;
    private bool _injection;
    private double _scoopRun;
    private string _scoopAt = "";
    private DateTimeOffset? _sessionStart;
    private int _sessionJumps;
    private double _sessionLy;

    /// <summary>The best of each stat in each class (planet class or star type).</summary>
    public Dictionary<(string Class, BodyStat Stat), BodyRecord> Best { get; } = [];

    /// <summary>The first time each find was made.</summary>
    public Dictionary<RareFind, FindRecord> Found { get; } = [];

    /// <summary>The best of each feat.</summary>
    public Dictionary<Feat, FeatRecord> Feats { get; } = [];

    public RecordTotals Totals { get; } = new();

    /// <summary>The tier reached of each milestone (by key), and when.</summary>
    public Dictionary<string, (int Tier, DateTimeOffset Time)> Reached { get; } = [];

    /// <summary>Accolades earned, oldest first (at most <see cref="TimelineSize"/>, the newest).</summary>
    public IEnumerable<Accolade> Timeline => _timeline;

    public int TimelineCount => _timeline.Count;

    /// <summary>All points earned (records beaten, finds, milestone tiers), over the whole journal.</summary>
    public long Score { get; private set; }

    /// <summary>How many accolades were earned in all (the timeline keeps only the newest).</summary>
    public int Earned { get; private set; }

    /// <summary>Records beaten in all.</summary>
    public int RecordsBeaten { get; private set; }

    public int Level => AccoladePoints.Level(Score);

    /// <summary>The accolades earned since the last call (the news to celebrate).</summary>
    public List<Accolade> TakeNews()
    {
        var list = _news.ToList();
        _news.Clear();
        return list;
    }

    public bool Wants(string eventName) => Events.Contains(eventName);

    /// <summary>Applies one event; true when anything on the page changed.</summary>
    public bool Observe(string eventName, DateTimeOffset ts, JsonElement e)
    {
        var scanChanged = Events.Contains(eventName) && SystemScanTracker.Events.Contains(eventName) && _scan.Observe(eventName, ts, e);
        var changed = eventName switch
        {
            "Scan" => scanChanged && OnScan(e, ts),
            "FSSBodySignals" or "SAASignalsFound" => scanChanged && OnSignals(e, ts),
            "SAAScanComplete" => scanChanged && OnMapped(e),
            "FSDJump" => OnJump(e, ts),
            "Touchdown" => OnTouchdown(e, ts),
            "Disembark" => OnDisembark(e, ts),
            "ScanOrganic" => OnOrganic(e, ts),
            "JetConeBoost" => OnBoost(e),
            "Synthesis" => OnSynthesis(e),
            "FuelScoop" => OnScoop(e),
            "LoadGame" => OnSessionStart(ts),
            "Shutdown" => EndSession(ts),
            "SellOrganicData" => OnBioSale(e, ts),
            "SellExplorationData" or "MultiSellExplorationData" => OnDataSale(e, ts),
            _ => false,
        };
        if (changed) CheckMilestones(ts);
        return changed;
    }

    // ---- Bodies ---------------------------------------------------------------------------------

    private bool OnScan(JsonElement e, DateTimeOffset ts)
    {
        // A nav beacon's data is not your scan.
        if (Str(e, "ScanType") == "NavBeaconDetail") return false;
        if (_scan.Current is not { } sys || Int(e, "BodyID") is not { } id || !sys.Bodies.TryGetValue(id, out var b)) return false;
        if (!b.IsStar && !b.IsPlanet) return false;
        var key = (sys.Address ?? 0, id);
        if (_scanned.Add(key))
        {
            var t = Totals;
            t.BodiesScanned++;
            if (b.FirstDiscovery) t.FirstDiscoveries++;
            switch (b.PlanetClass)
            {
                case "Earthlike body": t.EarthLikes++; break;
                case "Water world": t.WaterWorlds++; break;
                case "Ammonia world": t.AmmoniaWorlds++; break;
            }
            if (b.StarType is { } st)
            {
                if (st == "N") t.NeutronStars++;
                else if (st is "H" or "SupermassiveBlackHole") t.BlackHoles++;
                else if (st.StartsWith('D')) t.WhiteDwarfs++;
            }
        }
        CheckBody(sys, b, ts);
        foreach (var f in RecordKinds.FindsOf(sys, b)) Find(f, sys, b, ts);
        // A moon makes its planet's count grow.
        if (b.IsMoon && sys.Bodies.TryGetValue(b.Parents[0].Id, out var p) && p.IsScanned)
            CheckStat(sys, p, BodyStat.MostMoons, ts);
        return true;
    }

    private bool OnSignals(JsonElement e, DateTimeOffset ts)
    {
        if (_scan.Current is not { } sys || Int(e, "BodyID") is not { } id || !sys.Bodies.TryGetValue(id, out var b) || !b.IsScanned) return false;
        CheckStat(sys, b, BodyStat.MostBio, ts);
        return true;
    }

    private bool OnMapped(JsonElement e)
    {
        if (_scan.Current is not { } sys || Int(e, "BodyID") is not { } id || !sys.Bodies.TryGetValue(id, out var b)) return false;
        if (!_mapped.Add((sys.Address ?? 0, id))) return false;
        Totals.PlanetsMapped++;
        if (b.MappedEfficiently) Totals.EfficientMaps++;
        return true;
    }

    private void CheckBody(SystemScan sys, ScannedBody b, DateTimeOffset ts)
    {
        foreach (var s in RecordKinds.Stats) CheckStat(sys, b, s, ts);
    }

    /// <summary>Sets the record if the body beats it; an accolade only when an earlier record (of another body) was beaten.</summary>
    private void CheckStat(SystemScan sys, ScannedBody b, BodyStat stat, DateTimeOffset ts)
    {
        if (RecordKinds.ClassOf(b) is not var (cls, star)) return;
        if (RecordKinds.Measure(stat, sys, b) is not { } v) return;
        var key = (cls, stat);
        var holder = new BodyRecord(v, b.Name, sys.Name, sys.Address, b.BodyId, ts, null, star);
        if (!Best.TryGetValue(key, out var r))
        {
            Best[key] = holder;
            return;
        }
        // The same body again (a rescan, a moon more): kept up to date without a fuss.
        if (r.Address == sys.Address && r.BodyId == b.BodyId && r.System == sys.Name)
        {
            if (r.Value != v) Best[key] = r with { Value = v };
            return;
        }
        var better = RecordKinds.HigherWins(stat) ? v > r.Value : v < r.Value;
        if (!better) return;
        Best[key] = holder with { Beat = r.Value };
        RecordsBeaten++;
        Earn(new Accolade(AccoladeKind.Record, $"record:{cls}:{stat}", RecordKinds.RecordTitle(stat, cls, star), b.Name,
            RecordKinds.Show(stat, v, star), "was " + RecordKinds.Show(stat, r.Value, star), 0, AccoladePoints.Record, ts));
    }

    private void Find(RareFind f, SystemScan sys, ScannedBody b, DateTimeOffset ts)
    {
        if (Found.ContainsKey(f)) return;
        Found[f] = new FindRecord(b.Name, sys.Name, ts);
        Earn(new Accolade(AccoladeKind.Find, "find:" + f, RecordKinds.Label(f), b.Name, null, null, 0, AccoladePoints.Find, ts));
    }

    // ---- Travel ---------------------------------------------------------------------------------

    private bool OnBoost(JsonElement e)
    {
        if (Double(e, "BoostValue") is not { } factor) return false;
        _boost = factor;
        return false;
    }

    private bool OnSynthesis(JsonElement e)
    {
        if (Str(e, "Name") is not { } name || !name.StartsWith("fsd", StringComparison.OrdinalIgnoreCase)) return false;
        _injection = true;
        Totals.Injections++;
        return true;
    }

    private bool OnScoop(JsonElement e)
    {
        if (Double(e, "Scooped") is not { } t || t <= 0) return false;
        if (_scoopRun == 0) _scoopAt = _scan.Current?.Name ?? "";
        _scoopRun += t;
        Totals.FuelScooped += t;
        return true;
    }

    private bool OnJump(JsonElement e, DateTimeOffset ts)
    {
        var system = Str(e, "StarSystem") ?? "";
        // The scooping at the star left behind is over now.
        if (_scoopRun > 0)
        {
            SetFeat(Feat.BiggestScoop, _scoopRun, _scoopAt, ts);
            _scoopRun = 0;
            _scoopAt = "";
        }
        var dist = Double(e, "JumpDist") ?? 0;
        if (dist > 0)
        {
            Totals.Jumps++;
            Totals.LightYears += dist;
            _sessionJumps++;
            _sessionLy += dist;
            var kind = Feat.LongestJump;
            if (_boost is { } f)
            {
                if (f >= 3) { Totals.NeutronBoosts++; kind = Feat.LongestNeutronJump; }
                else { Totals.WhiteDwarfBoosts++; kind = Feat.LongestWhiteDwarfJump; }
            }
            else if (_injection) kind = Feat.LongestInjectedJump;
            _boost = null;
            _injection = false;
            SetFeat(kind, dist, "to " + system, ts);
        }
        if (Double(e, "FuelLevel") is { } fuel && fuel >= 0) SetFeat(Feat.LowestFuel, fuel, "arriving in " + system, ts);
        if (e.TryGetProperty("StarPos", out var pos) && pos.ValueKind == JsonValueKind.Array && pos.GetArrayLength() == 3)
        {
            var x = pos[0].GetDouble();
            var y = pos[1].GetDouble();
            var z = pos[2].GetDouble();
            SetFeat(Feat.FarthestFromSol, Math.Sqrt(x * x + y * y + z * z), system, ts);
        }
        return true;
    }

    private bool OnSessionStart(DateTimeOffset ts)
    {
        var changed = EndSession(ts);
        _sessionStart = ts;
        return changed;
    }

    /// <summary>A session ended (the game closed, or a new one began without it): its jumps and light years, once.</summary>
    private bool EndSession(DateTimeOffset ts)
    {
        if (_sessionStart is not { } start) return false;
        _sessionStart = null;
        var jumps = _sessionJumps;
        var ly = _sessionLy;
        _sessionJumps = 0;
        _sessionLy = 0;
        if (jumps == 0) return false;
        var what = "session of " + start.ToLocalTime().ToString("yyyy-MM-dd");
        SetFeat(Feat.MostJumpsInSession, jumps, what, ts);
        SetFeat(Feat.FarthestInSession, ly, what, ts);
        return true;
    }

    // ---- Landings -------------------------------------------------------------------------------

    private bool OnTouchdown(JsonElement e, DateTimeOffset ts)
    {
        // Only landings you flew yourself (not the ship sent down to pick you up).
        if (Bool(e, "PlayerControlled") == false) return false;
        Totals.Landings++;
        var name = Str(e, "Body") ?? "";
        if (_scan.Current is { } sys && Int(e, "BodyID") is { } id && sys.Bodies.TryGetValue(id, out var b) && b.IsScanned)
        {
            if (b.Gravity is { } g && g > 0)
            {
                SetFeat(Feat.HighestGravityLanding, g, name, ts);
                SetFeat(Feat.LowestGravityLanding, g, name, ts);
            }
            if (b.TemperatureK is { } k && k > 0)
            {
                SetFeat(Feat.HottestLanding, k, name, ts);
                SetFeat(Feat.ColdestLanding, k, name, ts);
            }
        }
        return true;
    }

    private bool OnDisembark(JsonElement e, DateTimeOffset ts)
    {
        if (Bool(e, "OnPlanet") != true || _scan.Current is not { } sys || Int(e, "BodyID") is not { } id
            || !sys.Bodies.TryGetValue(id, out var b) || b.WasFootfalled != false) return false;
        if (!_footfalls.Add((sys.Address ?? 0, id))) return false;
        Totals.FirstFootfalls++;
        Find(RareFind.FirstFootfall, sys, b, ts);
        return true;
    }

    // ---- Exobiology and sales -------------------------------------------------------------------

    private bool OnOrganic(JsonElement e, DateTimeOffset ts)
    {
        if (Str(e, "ScanType") != "Analyse") return false;
        var species = Str(e, "Species_Localised") ?? Str(e, "Species");
        if (species is null) return false;
        Totals.SpeciesAnalysed++;
        if (_species.Add(species)) Totals.DistinctSpecies = _species.Count;
        var address = Long(e, "SystemAddress") ?? 0;
        var bodyId = Int(e, "Body") ?? -1;
        var bodyName = _scan.Current is { } sys && sys.Bodies.TryGetValue(bodyId, out var b) ? b.Name : _scan.Current?.Name ?? "";
        if (ExobiologyValue.Of(species) is { } value)
            SetFeat(Feat.DearestSpecies, value, species + (bodyName.Length > 0 ? " on " + bodyName : ""), ts);
        if (!_speciesOnBody.TryGetValue((address, bodyId), out var here)) _speciesOnBody[(address, bodyId)] = here = new(StringComparer.OrdinalIgnoreCase);
        here.Add(species);
        SetFeat(Feat.MostSpeciesOnPlanet, here.Count, bodyName, ts);
        return true;
    }

    private bool OnBioSale(JsonElement e, DateTimeOffset ts)
    {
        if (!e.TryGetProperty("BioData", out var data) || data.ValueKind != JsonValueKind.Array) return false;
        double total = 0;
        foreach (var d in data.EnumerateArray()) total += (Double(d, "Value") ?? 0) + (Double(d, "Bonus") ?? 0);
        if (total <= 0) return false;
        Totals.BioSold += total;
        SetFeat(Feat.BiggestBioSale, total, _scan.Current?.Name ?? "", ts);
        return true;
    }

    private bool OnDataSale(JsonElement e, DateTimeOffset ts)
    {
        var total = Double(e, "TotalEarnings") ?? (Double(e, "BaseValue") ?? 0) + (Double(e, "Bonus") ?? 0);
        if (total <= 0) return false;
        Totals.DataSold += total;
        SetFeat(Feat.BiggestDataSale, total, _scan.Current?.Name ?? "", ts);
        return true;
    }

    // ---- Feats, milestones, accolades -----------------------------------------------------------

    /// <summary>Sets a feat if <paramref name="value"/> beats it; an accolade when an earlier one was beaten.</summary>
    private void SetFeat(Feat feat, double value, string what, DateTimeOffset ts)
    {
        if (!double.IsFinite(value)) return;
        if (!Feats.TryGetValue(feat, out var r))
        {
            Feats[feat] = new FeatRecord(value, what, ts, null);
            return;
        }
        var better = RecordKinds.HigherWins(feat) ? value > r.Value : value < r.Value;
        if (!better) return;
        Feats[feat] = new FeatRecord(value, what, ts, r.Value);
        // Farther from Sol every jump outwards: only each new thousand light years is news.
        if (feat == Feat.FarthestFromSol && Math.Floor(value / SolMilestone) <= Math.Floor(r.Value / SolMilestone)) return;
        RecordsBeaten++;
        Earn(new Accolade(AccoladeKind.Record, "feat:" + feat, RecordKinds.Label(feat), what, RecordKinds.Show(feat, value),
            "was " + RecordKinds.Show(feat, r.Value), 0, AccoladePoints.Record, ts));
    }

    private void CheckMilestones(DateTimeOffset ts)
    {
        foreach (var m in Milestones.All)
        {
            var tier = m.TierOf(Totals);
            var had = Reached.TryGetValue(m.Key, out var r) ? r.Tier : 0;
            if (tier <= had) continue;
            Reached[m.Key] = (tier, ts);
            for (var t = had + 1; t <= tier; t++)
                Earn(new Accolade(AccoladeKind.Milestone, $"milestone:{m.Key}:{t}", m.TierTitle(t),
                    $"{m.Title} · tier {Milestones.Roman(t)} of {Milestones.Roman(Milestones.TierCount)}", null, null, t,
                    AccoladePoints.Milestone(t), ts));
        }
    }

    private void Earn(Accolade a)
    {
        Score += a.Points;
        Earned++;
        _timeline.AddLast(a);
        while (_timeline.Count > TimelineSize) _timeline.RemoveFirst();
        _news.Add(a);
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

    private static bool? Bool(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
}
