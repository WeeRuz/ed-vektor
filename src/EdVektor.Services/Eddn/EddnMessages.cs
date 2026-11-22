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
/// navroute/1, commodity/3, outfitting/2 and shipyard/2 need the companion file (NavRoute.json, Market.json,
/// Outfitting.json, Shipyard.json) put in the event's data first
/// (<see cref="EddnClient"/> does that); fsssignaldiscovered/1 is built from a batch of events (<see cref="Signals"/>).
/// Not built: fcmaterials (carrier bartender), not wanted for now.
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
            "NavRoute" => ("navroute/1", Route(ev)),
            "Market" => ("commodity/3", Commodity(ev)),
            "Outfitting" => ("outfitting/2", Outfitting(ev)),
            "Shipyard" => ("shipyard/2", Shipyard(ev)),
            "ApproachSettlement" => ("approachsettlement/1", Settlement(ev)),
            "ScanOrganic" => ("scanorganic/1", Organic(ev)),
            "DockingGranted" => ("dockinggranted/1", Pick(ev.Data, ["MarketID", "StationName", "StationType", "LandingPad"], required: ["MarketID", "StationName"])),
            "DockingDenied" => ("dockingdenied/1", Pick(ev.Data, ["MarketID", "StationName", "StationType", "Reason"], required: ["MarketID", "StationName", "Reason"])),
            _ => ("", null),
        };
        return message is null ? null : Envelope(schema, message, ev, software, forceTest);
    }

    private static EddnMessage Envelope(string schema, JsonObject message, LiveEvent ev, SoftwareIdentity software, bool forceTest)
    {
        var ctx = ev.Context;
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

    /// <summary>
    /// fsssignaldiscovered/1: the signals the FSS found in one system, as one message. Signals in another system than
    /// the tracked one, mission targets and anything without a name are left out; null when nothing is left.
    /// </summary>
    public static EddnMessage? Signals(IReadOnlyList<LiveEvent> batch, SoftwareIdentity software, bool forceTest)
    {
        if (batch.Count == 0) return null;
        var last = batch[^1];
        var ctx = last.Context;
        if (!ctx.CanShare || ctx.SystemAddress is not { } address || ctx.SystemName is not { Length: > 0 } || ctx.StarPos is null) return null;
        var signals = new JsonArray();
        foreach (var ev in batch)
        {
            if (Long(ev.Data, "SystemAddress") != address || Str(ev.Data, "SignalName") is not { Length: > 0 }) continue;
            if (Str(ev.Data, "USSType") == "$USS_Type_MissionTarget;") continue;
            var s = Pick(ev.Data, ["SignalName", "SignalType", "IsStation", "USSType", "SpawningState", "SpawningFaction", "ThreatLevel"], required: ["SignalName"])!;
            s.Remove("event");
            signals.Add(s);
        }
        if (signals.Count == 0) return null;
        var m = new JsonObject
        {
            ["event"] = "FSSSignalDiscovered",
            ["timestamp"] = batch[0].Data["timestamp"]?.DeepClone(),
            ["SystemAddress"] = address,
            ["StarSystem"] = ctx.SystemName,
            ["StarPos"] = Pos(ctx.StarPos),
            ["signals"] = signals,
        };
        return Envelope("fsssignaldiscovered/1", m, last, software, forceTest);
    }

    // ---- Schemas ------------------------------------------------------------------------------

    /// <summary>navroute/1: the plotted route (from NavRoute.json). An empty route (cleared) is not sent.</summary>
    private static JsonObject? Route(LiveEvent ev)
    {
        if (ev.Data["Route"] is not JsonArray route || route.Count == 0) return null;
        var stops = new JsonArray();
        foreach (var r in route.OfType<JsonObject>())
        {
            if (Str(r, "StarSystem") is not { Length: > 0 } || Long(r, "SystemAddress") is null || r["StarPos"] is not JsonArray { Count: 3 } || Str(r, "StarClass") is null)
                return null;
            stops.Add(new JsonObject
            {
                ["StarSystem"] = r["StarSystem"]!.DeepClone(), ["SystemAddress"] = r["SystemAddress"]!.DeepClone(),
                ["StarPos"] = r["StarPos"]!.DeepClone(), ["StarClass"] = r["StarClass"]!.DeepClone(),
            });
        }
        return new JsonObject { ["timestamp"] = ev.Data["timestamp"]?.DeepClone(), ["event"] = "NavRoute", ["Route"] = stops };
    }

    /// <summary>outfitting/2: the modules for sale (Outfitting.json): weapons, internals and armour only, as EDDN asks.</summary>
    private static JsonObject? Outfitting(LiveEvent ev)
    {
        var d = ev.Data;
        if (Station(d) is not { } m || d["Items"] is not JsonArray items) return null;
        var modules = items.OfType<JsonObject>().Select(i => Str(i, "Name")).OfType<string>()
            .Where(n => (n.StartsWith("hpt_", StringComparison.OrdinalIgnoreCase) || n.StartsWith("int_", StringComparison.OrdinalIgnoreCase)
                         || n.Contains("_armour_", StringComparison.OrdinalIgnoreCase))
                        && !n.Equals("int_planetapproachsuite", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();
        if (modules.Count == 0) return null;
        m["modules"] = new JsonArray([.. modules.Select(n => (JsonNode)n)]);
        return m;
    }

    /// <summary>shipyard/2: the ships for sale (Shipyard.json).</summary>
    private static JsonObject? Shipyard(LiveEvent ev)
    {
        var d = ev.Data;
        if (Station(d) is not { } m || d["PriceList"] is not JsonArray list) return null;
        var ships = list.OfType<JsonObject>().Select(i => Str(i, "ShipType")).OfType<string>().Where(n => n.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();
        if (ships.Count == 0) return null;
        m["ships"] = new JsonArray([.. ships.Select(n => (JsonNode)n)]);
        if (d["AllowCobraMkIV"] is { } cobra) m["allowCobraMkIV"] = cobra.DeepClone();
        return m;
    }

    /// <summary>The station part shared by outfitting/2 and shipyard/2.</summary>
    private static JsonObject? Station(JsonObject d) =>
        Long(d, "MarketID") is null || Str(d, "StationName") is not { Length: > 0 } || Str(d, "StarSystem") is not { Length: > 0 }
            ? null
            : new JsonObject
            {
                ["timestamp"] = d["timestamp"]?.DeepClone(),
                ["systemName"] = d["StarSystem"]!.DeepClone(),
                ["stationName"] = d["StationName"]!.DeepClone(),
                ["marketId"] = d["MarketID"]!.DeepClone(),
            };

    /// <summary>commodity/3: the market from Market.json. Limpets and other non-market goods are left out.</summary>
    private static JsonObject? Commodity(LiveEvent ev)
    {
        var d = ev.Data;
        if (Long(d, "MarketID") is null || Str(d, "StationName") is not { Length: > 0 } || Str(d, "StarSystem") is not { Length: > 0 }) return null;
        if (d["Items"] is not JsonArray items) return null;
        var list = new JsonArray();
        foreach (var i in items.OfType<JsonObject>())
        {
            if (Str(i, "Category") is { } cat && cat.Contains("nonmarketable", StringComparison.OrdinalIgnoreCase)) continue;
            if (Str(i, "Name") is not { Length: > 0 } raw) continue;
            var name = raw.Trim();
            if (name.StartsWith('$')) name = name[1..];
            if (name.EndsWith(';')) name = name[..^1];
            if (name.EndsWith("_name", StringComparison.OrdinalIgnoreCase)) name = name[..^5];
            list.Add(new JsonObject
            {
                ["name"] = name,
                ["meanPrice"] = Long(i, "MeanPrice") ?? 0,
                ["buyPrice"] = Long(i, "BuyPrice") ?? 0,
                ["stock"] = Long(i, "Stock") ?? 0,
                ["stockBracket"] = Long(i, "StockBracket") ?? 0,
                ["sellPrice"] = Long(i, "SellPrice") ?? 0,
                ["demand"] = Long(i, "Demand") ?? 0,
                ["demandBracket"] = Long(i, "DemandBracket") ?? 0,
            });
        }
        if (list.Count == 0) return null;
        var m = new JsonObject
        {
            ["timestamp"] = d["timestamp"]?.DeepClone(),
            ["systemName"] = d["StarSystem"]!.DeepClone(),
            ["stationName"] = d["StationName"]!.DeepClone(),
            ["marketId"] = d["MarketID"]!.DeepClone(),
            ["commodities"] = list,
        };
        if (Str(d, "StationType") is { Length: > 0 } type) m["stationType"] = type;
        if (Str(d, "CarrierDockingAccess") is { Length: > 0 } access) m["carrierDockingAccess"] = access;
        return m;
    }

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
