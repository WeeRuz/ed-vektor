using System.Text.Json;

namespace EdVektor.Journal;

/// <summary>What a station offers (the journal's StationServices, Spansh's services).</summary>
[Flags]
public enum StationServices : uint
{
    None = 0,
    Commodities = 1 << 0,
    BlackMarket = 1 << 1,
    Shipyard = 1 << 2,
    Outfitting = 1 << 3,
    Refuel = 1 << 4,
    Repair = 1 << 5,
    Rearm = 1 << 6,
    UniversalCartographics = 1 << 7,
    VistaGenomics = 1 << 8,
    InterstellarFactors = 1 << 9,
    MaterialTrader = 1 << 10,
    TechBroker = 1 << 11,
    Missions = 1 << 12,
    CrewLounge = 1 << 13,
    PioneerSupplies = 1 << 14,
    Bartender = 1 << 15,
    ApexInterstellar = 1 << 16,
    FrontlineSolutions = 1 << 17,
    SearchAndRescue = 1 << 18,
    Powerplay = 1 << 19,
}

/// <summary>Which materials a material trader swaps.</summary>
public enum TraderKind : byte { None, Raw, Manufactured, Encoded }

/// <summary>Which technology a technology broker unlocks.</summary>
public enum BrokerKind : byte { None, Human, Guardian }

/// <summary>A station as a Docked (or docked Location / CarrierJump) event describes it.</summary>
/// <param name="Pad">Largest landing pad: 'L', 'M', 'S', or null when not said.</param>
/// <param name="Economy">The station's main economy, as the game shows it ("High Tech"); null when not said.</param>
public sealed record StationSighting(
    long MarketId, string Name, string System, string? Type, char? Pad, double? DistanceLs,
    StationServices Services, string? Economy, DateTimeOffset Time)
{
    /// <summary>The material trader's kind, from the economy (None without a trader).</summary>
    public TraderKind Trader => StationFacts.TraderOf(Services, Economy);

    /// <summary>The technology broker's kind, from the economy (None without a broker).</summary>
    public BrokerKind Broker => StationFacts.BrokerOf(Services, Economy);
}

/// <summary>Reads station services and economies, from the journal and from Spansh.</summary>
public static class StationFacts
{
    private static readonly Dictionary<string, StationServices> Names = new(StringComparer.Ordinal)
    {
        // The journal's names.
        ["commodities"] = StationServices.Commodities,
        ["blackmarket"] = StationServices.BlackMarket,
        ["shipyard"] = StationServices.Shipyard,
        ["outfitting"] = StationServices.Outfitting,
        ["refuel"] = StationServices.Refuel,
        ["repair"] = StationServices.Repair,
        ["rearm"] = StationServices.Rearm,
        ["exploration"] = StationServices.UniversalCartographics,
        ["vistagenomics"] = StationServices.VistaGenomics,
        ["facilitator"] = StationServices.InterstellarFactors,
        ["materialtrader"] = StationServices.MaterialTrader,
        ["techbroker"] = StationServices.TechBroker,
        ["missions"] = StationServices.Missions,
        ["crewlounge"] = StationServices.CrewLounge,
        ["pioneersupplies"] = StationServices.PioneerSupplies,
        ["bartender"] = StationServices.Bartender,
        ["apexinterstellar"] = StationServices.ApexInterstellar,
        ["frontlinesolutions"] = StationServices.FrontlineSolutions,
        ["searchrescue"] = StationServices.SearchAndRescue,
        ["powerplay"] = StationServices.Powerplay,
        // Spansh's names (lower case, letters only).
        ["market"] = StationServices.Commodities,
        ["restock"] = StationServices.Rearm,
        ["universalcartographics"] = StationServices.UniversalCartographics,
        ["interstellarfactorscontact"] = StationServices.InterstellarFactors,
        ["interstellarfactors"] = StationServices.InterstellarFactors,
        ["technologybroker"] = StationServices.TechBroker,
        ["searchandrescue"] = StationServices.SearchAndRescue,
    };

    /// <summary>One service by its journal or Spansh name; None when it is not one the app follows.</summary>
    public static StationServices Service(string name) => Names.GetValueOrDefault(Key(name));

    public static StationServices Services(IEnumerable<string> names)
    {
        var s = StationServices.None;
        foreach (var n in names) s |= Service(n);
        return s;
    }

    /// <summary>The economy as the game shows it: "$economy_HighTech;" and "High Tech" both give "High Tech".</summary>
    public static string? Economy(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim();
        if (s.StartsWith("$economy_", StringComparison.OrdinalIgnoreCase)) s = s["$economy_".Length..].TrimEnd(';');
        return Key(s) switch
        {
            "" or "none" or "undefined" => null,
            "hightech" => "High Tech",
            "agri" or "agriculture" => "Agriculture",
            "extraction" => "Extraction",
            "refinery" => "Refinery",
            "industrial" => "Industrial",
            "military" => "Military",
            "tourism" => "Tourism",
            "service" => "Service",
            "terraforming" => "Terraforming",
            "colony" => "Colony",
            "carrier" => "Private Enterprise",
            "privateenterprise" => "Private Enterprise",
            _ => s,
        };
    }

    /// <summary>Raw at Extraction and Refinery, Manufactured at Industrial, Encoded at High Tech and Military.</summary>
    public static TraderKind TraderOf(StationServices services, string? economy) =>
        !services.HasFlag(StationServices.MaterialTrader) ? TraderKind.None : Key(economy ?? "") switch
        {
            "extraction" or "refinery" => TraderKind.Raw,
            "industrial" => TraderKind.Manufactured,
            "hightech" or "military" => TraderKind.Encoded,
            _ => TraderKind.None,
        };

    /// <summary>Guardian at High Tech, Human at Industrial.</summary>
    public static BrokerKind BrokerOf(StationServices services, string? economy) =>
        !services.HasFlag(StationServices.TechBroker) ? BrokerKind.None : Key(economy ?? "") switch
        {
            "hightech" => BrokerKind.Guardian,
            "industrial" => BrokerKind.Human,
            _ => BrokerKind.None,
        };

    public static TraderKind Trader(string? name) => Key(name ?? "") switch
    {
        "raw" => TraderKind.Raw,
        "manufactured" => TraderKind.Manufactured,
        "encoded" => TraderKind.Encoded,
        _ => TraderKind.None,
    };

    public static BrokerKind Broker(string? name) => Key(name ?? "") switch
    {
        "human" => BrokerKind.Human,
        "guardian" => BrokerKind.Guardian,
        _ => BrokerKind.None,
    };

    /// <summary>
    /// The station a Docked event, or a Location or CarrierJump event while docked, describes; null for other events
    /// or without a market id, a name or a system.
    /// </summary>
    public static StationSighting? FromEvent(JsonElement e, DateTimeOffset time)
    {
        var ev = J.Str(e, "event");
        if (ev is not ("Docked" or "Location" or "CarrierJump")) return null;
        if (ev != "Docked" && !J.Bool(e, "Docked")) return null;
        if (J.Long(e, "MarketID") is not { } id || J.Str(e, "StationName") is not { Length: > 0 } name || J.Str(e, "StarSystem") is not { Length: > 0 } system) return null;
        char? pad = null;
        if (e.TryGetProperty("LandingPads", out var pads) && pads.ValueKind == JsonValueKind.Object)
            pad = J.Long(pads, "Large") > 0 ? 'L' : J.Long(pads, "Medium") > 0 ? 'M' : J.Long(pads, "Small") > 0 ? 'S' : null;
        var services = StationServices.None;
        if (e.TryGetProperty("StationServices", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var s in list.EnumerateArray())
                if (s.ValueKind == JsonValueKind.String) services |= Service(s.GetString()!);
        double? ls = e.TryGetProperty("DistFromStarLS", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : null;
        var type = J.Str(e, "StationType");
        return new StationSighting(id, name, system, type is { Length: > 0 } ? type : null, pad, ls, services, Economy(J.Str(e, "StationEconomy")), time);
    }

    /// <summary>"Vista Genomics" → "vistagenomics".</summary>
    private static string Key(string s)
    {
        Span<char> buf = stackalloc char[Math.Min(s.Length, 64)];
        var n = 0;
        foreach (var c in s)
        {
            if (n == buf.Length) break;
            if (char.IsLetter(c)) buf[n++] = char.ToLowerInvariant(c);
        }
        return new string(buf[..n]);
    }
}
