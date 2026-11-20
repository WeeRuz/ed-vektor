using System.Text.Json.Nodes;
using static EdVektor.Services.JsonTools;

namespace EdVektor.Services.Eddn;

/// <summary>An EDDN message ready to send: its schema and the whole envelope.</summary>
public sealed record EddnMessage(string Schema, JsonObject Envelope, DateTimeOffset Created);

/// <summary>
/// Turns live journal events into EDDN messages, following the schema rules (see Elite Nexus'
/// docs/research/eddn.md, §2–§5). Pure: no I/O, no clock, so it is tested on real journal lines.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Envelope = $schemaRef + header + message. Header: commander, software, gameversion/gamebuild exactly as the journal had them.</item>
/// <item>horizons/odyssey only when LoadGame said; every *_Localised key removed.</item>
/// <item>journal/1 is a copy minus personal keys; every other schema is built from a whitelist.</item>
/// <item>StarSystem/StarPos are added only from the last Location/FSDJump/CarrierJump, and only when the event's
/// SystemAddress matches it. Otherwise the message is dropped: no data is better than wrong data.</item>
/// <item>Beta clients and test builds go to the /test schemas.</item>
/// </list>
/// Not built yet: market, outfitting and shipyard (they need Market.json etc.), navroute, fsssignaldiscovered
/// and fcmaterials.
/// </remarks>
public static class EddnMessages
{
    public const string SchemaBase = ServiceEndpoints.Eddn.SchemaBase;

    /// <summary>The journal events journal/1 carries.</summary>
    private static readonly HashSet<string> JournalEvents = ["Docked", "FSDJump", "Scan", "Location", "SAASignalsFound", "CarrierJump"];

    /// <summary>Personal keys journal/1 must not carry (the schema disallows them).</summary>
    private static readonly string[] JournalPersonal =
    [
        "ActiveFine", "CockpitBreach", "BoostUsed", "FuelLevel", "FuelUsed", "JumpDist", "Latitude", "Longitude",
        "Wanted", "IsNewEntry", "NewTraitsDiscovered", "Traits", "VoucherAmount",
    ];

    private static readonly string[] FactionPersonal = ["HappiestSystem", "HomeSystem", "MyReputation", "SquadronFaction"];

    /// <summary>The message for an event, or null if the event is not for EDDN or cannot be sent correctly.</summary>
    public static EddnMessage? Build(LiveEvent ev, SoftwareIdentity software, bool forceTest)
    {
        var ctx = ev.Context;
        if (!ctx.CanShare) return null;

        var (schema, message) = ev.Name switch
        {
            _ when JournalEvents.Contains(ev.Name) => ("journal/1", Journal(ev)),
            "FSSDiscoveryScan" => ("fssdiscoveryscan/1", Located(ev, ["SystemName", "SystemAddress", "BodyCount", "NonBodyCount"], addName: false)),
            "FSSAllBodiesFound" => ("fssallbodiesfound/1", Located(ev, ["SystemName", "SystemAddress", "Count"], addName: false)),
            "FSSBodySignals" => ("fssbodysignals/1", BodySignals(ev)),
            "NavBeaconScan" => ("navbeaconscan/1", Located(ev, ["SystemAddress", "NumBodies"], addName: true)),
            "ScanBaryCentre" => ("scanbarycentre/1", Located(ev,
                ["SystemAddress", "BodyID", "SemiMajorAxis", "Eccentricity", "OrbitalInclination", "Periapsis", "OrbitalPeriod", "AscendingNode", "MeanAnomaly"],
                addName: true)),
            "CodexEntry" => ("codexentry/1", Codex(ev)),
            "ApproachSettlement" => ("approachsettlement/1", Settlement(ev)),
            "ScanOrganic" => ("scanorganic/1", Organic(ev)),
            "DockingGranted" => ("dockinggranted/1", Pick(ev.Data, ["MarketID", "StationName", "StationType", "LandingPad"], required: ["MarketID", "StationName"])),
            "DockingDenied" => ("dockingdenied/1", Pick(ev.Data, ["MarketID", "StationName", "StationType", "Reason"], required: ["MarketID", "StationName", "Reason"])),
            _ => ("", null),
        };
        if (message is null) return null;

        if (ctx.Horizons is { } h) message["horizons"] = h;
        if (ctx.Odyssey is { } o) message["odyssey"] = o;

        var test = forceTest || ctx.IsBeta;
        var envelope = new JsonObject
        {
            ["$schemaRef"] = SchemaBase + schema + (test ? "/test" : ""),
            ["header"] = new JsonObject
            {
                ["uploaderID"] = ctx.Commander,
                ["softwareName"] = software.Name,
                ["softwareVersion"] = software.Version,
                ["gameversion"] = ctx.GameVersion,
                ["gamebuild"] = ctx.GameBuild,
            },
            ["message"] = message,
        };
        return new EddnMessage(schema, envelope, ev.Timestamp);
    }

    // ---- Schemas ------------------------------------------------------------------------------

    private static JsonObject? Journal(LiveEvent ev)
    {
        if (!Matches(ev, out var ctx)) return null;
        var m = Copy(ev.Data);
        StripLocalised(m);
        foreach (var key in JournalPersonal) m.Remove(key);
        if (m["Factions"] is JsonArray factions)
            foreach (var f in factions.OfType<JsonObject>())
                foreach (var key in FactionPersonal) f.Remove(key);
        if (m["StarSystem"] is null) m["StarSystem"] = ctx.SystemName;
        if (m["StarPos"] is null) m["StarPos"] = Pos(ctx.StarPos!);
        return m;
    }

    /// <summary>A strict schema: the whitelisted keys, plus StarPos (and StarSystem) from the tracked location.</summary>
    private static JsonObject? Located(LiveEvent ev, string[] keys, bool addName)
    {
        if (!Matches(ev, out var ctx)) return null;
        var m = Pick(ev.Data, keys, required: keys.Take(1).ToArray());
        if (m is null) return null;
        if (addName) m["StarSystem"] = ctx.SystemName;
        m["StarPos"] = Pos(ctx.StarPos!);
        return m;
    }

    private static JsonObject? BodySignals(LiveEvent ev)
    {
        var m = Located(ev, ["SystemAddress", "BodyID", "BodyName"], addName: true);
        if (m is null || ev.Data["Signals"] is not JsonArray signals) return null;
        m["Signals"] = new JsonArray(signals.OfType<JsonObject>()
            .Select(s => (JsonNode)new JsonObject { ["Type"] = s["Type"]?.DeepClone(), ["Count"] = s["Count"]?.DeepClone() })
            .ToArray());
        return m;
    }

    private static JsonObject? Codex(LiveEvent ev)
    {
        if (!Matches(ev, out var ctx)) return null;
        string[] names = ["System", "Name", "Region", "Category", "SubCategory"];
        if (names.Any(k => Str(ev.Data, k) is "")) return null;
        var m = Pick(ev.Data,
            ["System", "SystemAddress", "EntryID", "Name", "Region", "Category", "SubCategory", "Latitude", "Longitude",
             "NearestDestination", "VoucherAmount", "Traits", "BodyID", "BodyName"],
            required: ["System", "SystemAddress", "EntryID"]);
        if (m is null) return null;
        if (m["Traits"] is JsonArray traits && traits.Any(t => t?.GetValue<string>() is null or "")) m.Remove("Traits");
        m["StarPos"] = Pos(ctx.StarPos!);
        return m;
    }

    private static JsonObject? Settlement(LiveEvent ev)
    {
        // Missing at login at a planetary port (a game bug): the schema requires them.
        if (ev.Data["Latitude"] is null || ev.Data["Longitude"] is null) return null;
        var m = Located(ev,
            ["SystemAddress", "Name", "BodyID", "BodyName", "Latitude", "Longitude", "MarketID", "StationGovernment",
             "StationAllegiance", "StationEconomy", "StationServices"],
            addName: true);
        if (m is null) return null;
        if (ev.Data["StationEconomies"] is JsonArray economies)
            m["StationEconomies"] = new JsonArray(economies.OfType<JsonObject>()
                .Select(e => (JsonNode)new JsonObject { ["Name"] = e["Name"]?.DeepClone(), ["Proportion"] = e["Proportion"]?.DeepClone() })
                .ToArray());
        if (ev.Data["StationFaction"] is JsonObject faction)
        {
            var f = new JsonObject { ["Name"] = faction["Name"]?.DeepClone() };
            if (faction["FactionState"] is { } state) f["FactionState"] = state.DeepClone();
            m["StationFaction"] = f;
        }
        return m;
    }

    private static JsonObject? Organic(LiveEvent ev)
    {
        // "Analyse" can come later, even in another system.
        if (Str(ev.Data, "ScanType") is not ("Log" or "Sample")) return null;
        if (!Matches(ev, out var ctx)) return null;
        var m = Pick(ev.Data, ["ScanType", "Genus", "Species", "Variant", "SystemAddress"], required: ["Genus", "Species", "SystemAddress"]);
        if (m is null || ev.Data["Body"] is not { } body) return null;
        m["BodyID"] = body.DeepClone();
        m["StarSystem"] = ctx.SystemName;
        m["StarPos"] = Pos(ctx.StarPos!);
        return m;
    }

    // ---- Helpers ------------------------------------------------------------------------------

    /// <summary>The event's SystemAddress is the tracked system, and that system's name and position are known.</summary>
    private static bool Matches(LiveEvent ev, out GameContext ctx)
    {
        ctx = ev.Context;
        var address = Long(ev.Data, "SystemAddress");
        return address is > 1 && address == ctx.SystemAddress && ctx.SystemName is { Length: > 0 } && ctx.StarPos is not null;
    }

    /// <summary>timestamp, event and the listed keys that the event has; null if a required one is missing.</summary>
    private static JsonObject? Pick(JsonObject data, string[] keys, string[] required)
    {
        if (required.Any(k => data[k] is null)) return null;
        var m = new JsonObject { ["timestamp"] = data["timestamp"]?.DeepClone(), ["event"] = data["event"]?.DeepClone() };
        foreach (var key in keys)
            if (data[key] is { } value) m[key] = value.DeepClone();
        return m;
    }
}
