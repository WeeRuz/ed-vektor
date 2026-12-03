using System.Text.Json;
using System.Text.Json.Nodes;
using EdVektor.Journal.Engineering;

namespace EdVektor.Services.Inara;

/// <summary>The ship the commander flies, for Inara's travel events (shipType + shipGameID).</summary>
public sealed record InaraShip(string Type, long Id);

/// <summary>
/// One Inara event made from the journal. <see cref="Key"/> is set for "set" events: a later one with the same key
/// replaces it, so only the newest value goes out. "Add" events (jumps, docking, missions) have no key and are all kept.
/// </summary>
public sealed record InaraEvent(string? Key, JsonObject Event);

/// <summary>How Inara answered a batch.</summary>
public enum InaraOutcome
{
    /// <summary>Accepted (single events may still have been turned down).</summary>
    Done,
    /// <summary>The key or the app was refused: the whole batch was cancelled. Sending again fails the same way.</summary>
    Refused,
    /// <summary>No answer, a server error or something unreadable: try again later.</summary>
    Retry,
}

/// <param name="Accepted">Events Inara took (200, 202 and 204).</param>
/// <param name="Rejected">Events Inara turned down (400).</param>
/// <param name="Reason">Inara's words, for the user: the header's text, or the first event error.</param>
/// <param name="UserName">The Inara user the key belongs to, when the header says.</param>
public sealed record InaraAnswer(InaraOutcome Outcome, int Accepted, int Rejected, string Reason, string? UserName = null);

/// <summary>
/// Turns journal events into Inara API events (https://inara.cz/elite/inara-api-docs/) and reads Inara's answers.
/// Pure functions; the client keeps the state.
/// </summary>
public static class InaraRules
{
    /// <summary>The name Inara approved the app under. It must never change: Inara recognises apps by it.</summary>
    public const string AppName = "EDVektorWeeRuz";

    /// <summary>Inara ignores events older than this.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    /// <summary>The journal events <see cref="Map"/> uses, besides the ones the engineering tracker follows.</summary>
    public static readonly IReadOnlySet<string> Events = new HashSet<string>(StringComparer.Ordinal)
    {
        "LoadGame", "Rank", "Progress", "Promotion", "Reputation", "Powerplay", "Statistics", "Cargo", "Loadout",
        "Location", "FSDJump", "CarrierJump", "Docked", "Touchdown", "StoredModules", "StoredShips",
        "ShipyardNew", "ShipyardSell", "SellShipOnRebuy", "SetUserShipName", "ShipyardSwap",
        "MissionAccepted", "MissionCompleted", "MissionAbandoned", "MissionFailed", "CommunityGoal",
    };

    private static readonly string[] RankNames = ["Combat", "Trade", "Explore", "Soldier", "Exobiologist", "Empire", "Federation", "CQC"];
    private static readonly string[] MajorFactions = ["Empire", "Federation", "Alliance", "Independent"];

    /// <summary>The ship after this event (LoadGame, Loadout, a swap or a new ship), else <paramref name="ship"/>.</summary>
    public static InaraShip? ShipAfter(string name, JsonObject e, InaraShip? ship) => name switch
    {
        "LoadGame" or "Loadout" when Str(e, "Ship") is { } t && Long(e, "ShipID") is { } id => new InaraShip(t, id),
        "ShipyardSwap" when Str(e, "ShipType") is { } t && Long(e, "ShipID") is { } id => new InaraShip(t, id),
        "ShipyardNew" when Str(e, "ShipType") is { } t && Long(e, "NewShipID") is { } id => new InaraShip(t, id),
        _ => ship,
    };

    /// <summary>
    /// The Inara events for one journal event. <paramref name="ship"/> is the ship flown at that moment;
    /// <paramref name="ctx"/> the game state after the event. Rank events come with only the fields this event knows:
    /// the client merges them with what it has.
    /// </summary>
    public static IEnumerable<InaraEvent> Map(string name, DateTimeOffset at, JsonObject e, GameContext ctx, InaraShip? ship)
    {
        switch (name)
        {
            case "LoadGame":
                if (Long(e, "Credits") is { } credits)
                    yield return Set("credits", "setCommanderCredits", at, new JsonObject
                    {
                        ["commanderCredits"] = credits,
                        ["commanderLoan"] = Long(e, "Loan") ?? 0,
                    });
                if (ShipAfter(name, e, null) is { } current)
                    yield return Set($"ship:{current.Id}", "setCommanderShip", at, Clean(new JsonObject
                    {
                        ["shipType"] = current.Type,
                        ["shipGameID"] = current.Id,
                        ["shipName"] = Str(e, "ShipName"),
                        ["shipIdent"] = Str(e, "ShipIdent"),
                        ["isCurrentShip"] = true,
                    }));
                break;

            case "Rank" or "Progress" or "Promotion":
                foreach (var rank in RankNames)
                {
                    if (Dbl(e, rank) is not { } v) continue;
                    var data = new JsonObject { ["rankName"] = rank.ToLowerInvariant() };
                    if (name == "Progress") data["rankProgress"] = Math.Clamp(v / 100.0, 0, 1);
                    else data["rankValue"] = (int)v;
                    // A promotion starts the next rank from nothing.
                    if (name == "Promotion") data["rankProgress"] = 0.0;
                    yield return Set($"rank:{rank}", "setCommanderRankPilot", at, data);
                }
                break;

            case "Reputation":
            {
                var list = new JsonArray();
                foreach (var f in MajorFactions)
                    if (Dbl(e, f) is { } v)
                        list.Add(new JsonObject { ["majorfactionName"] = f.ToLowerInvariant(), ["majorfactionReputation"] = Math.Clamp(v / 100.0, -1, 1) });
                if (list.Count > 0) yield return Set("reputation", "setCommanderReputationMajorFaction", at, list);
                break;
            }

            case "Powerplay" when Str(e, "Power") is { } power:
                yield return Set("power", "setCommanderRankPower", at, Clean(new JsonObject
                {
                    ["powerName"] = power,
                    ["rankValue"] = Long(e, "Rank"),
                    ["meritsValue"] = Long(e, "Merits"),
                }));
                break;

            case "Statistics":
            {
                var stats = (JsonObject)e.DeepClone();
                stats.Remove("timestamp");
                stats.Remove("event");
                yield return Set("statistics", "setCommanderGameStatistics", at, stats);
                break;
            }

            case "Cargo" when Str(e, "Vessel") is null or "Ship" && e["Inventory"] is JsonArray inventory:
            {
                var list = new JsonArray();
                foreach (var item in inventory.OfType<JsonObject>())
                {
                    if (Str(item, "Name") is not { } itemName) continue;
                    var count = Long(item, "Count") ?? 0;
                    var stolen = Long(item, "Stolen") ?? 0;
                    if (count - stolen > 0)
                        list.Add(Clean(new JsonObject { ["itemName"] = itemName, ["itemCount"] = count - stolen, ["missionGameID"] = Long(item, "MissionID") }));
                    if (stolen > 0)
                        list.Add(new JsonObject { ["itemName"] = itemName, ["itemCount"] = stolen, ["isStolen"] = true });
                }
                yield return Set("cargo", "setCommanderInventoryCargo", at, list);
                break;
            }

            case "Loadout" when ShipAfter(name, e, null) is { } s:
                yield return Set($"ship:{s.Id}", "setCommanderShip", at, Clean(new JsonObject
                {
                    ["shipType"] = s.Type,
                    ["shipGameID"] = s.Id,
                    ["shipName"] = Str(e, "ShipName"),
                    ["shipIdent"] = Str(e, "ShipIdent"),
                    ["isCurrentShip"] = true,
                    ["isHot"] = Bool(e, "Hot"),
                    ["shipHullValue"] = Long(e, "HullValue"),
                    ["shipModulesValue"] = Long(e, "ModulesValue"),
                    ["shipRebuyCost"] = Long(e, "Rebuy"),
                    ["shipMaxJumpRange"] = Dbl(e, "MaxJumpRange"),
                    ["shipCargoCapacity"] = Long(e, "CargoCapacity"),
                }));
                yield return Set($"loadout:{s.Id}", "setCommanderShipLoadout", at, new JsonObject
                {
                    ["shipType"] = s.Type,
                    ["shipGameID"] = s.Id,
                    ["shipLoadout"] = new JsonArray(((e["Modules"] as JsonArray) ?? []).OfType<JsonObject>().Select(Module).ToArray<JsonNode?>()),
                });
                break;

            case "SetUserShipName" when Str(e, "Ship") is { } type && Long(e, "ShipID") is { } id:
                yield return Set($"name:{id}", "setCommanderShip", at, Clean(new JsonObject
                {
                    ["shipType"] = type,
                    ["shipGameID"] = id,
                    ["shipName"] = Str(e, "UserShipName"),
                    ["shipIdent"] = Str(e, "UserShipId"),
                }));
                break;

            case "ShipyardNew" when Str(e, "ShipType") is { } type && Long(e, "NewShipID") is { } id:
                yield return Add("addCommanderShip", at, new JsonObject { ["shipType"] = type, ["shipGameID"] = id });
                break;

            case "ShipyardSell" or "SellShipOnRebuy" when Str(e, "ShipType") is { } type && Long(e, "SellShipID") is { } id:
                yield return Add("delCommanderShip", at, new JsonObject { ["shipType"] = type, ["shipGameID"] = id });
                break;

            case "StoredShips":
            {
                foreach (var s in ((e["ShipsHere"] as JsonArray) ?? []).OfType<JsonObject>())
                    if (StoredShip(s, Str(e, "StarSystem"), Str(e, "StationName"), Long(e, "MarketID"), at) is { } ev) yield return ev;
                foreach (var s in ((e["ShipsRemote"] as JsonArray) ?? []).OfType<JsonObject>())
                    if (Bool(s, "InTransit") != true && StoredShip(s, Str(s, "StarSystem"), null, Long(s, "ShipMarketID"), at) is { } ev) yield return ev;
                break;
            }

            case "StoredModules":
            {
                var list = new JsonArray();
                foreach (var m in ((e["Items"] as JsonArray) ?? []).OfType<JsonObject>())
                {
                    if (Str(m, "Name") is not { } item) continue;
                    var o = new JsonObject { ["itemName"] = item, ["itemValue"] = Long(m, "BuyPrice"), ["isHot"] = Bool(m, "Hot") };
                    if (Bool(m, "InTransit") != true)
                    {
                        o["starsystemName"] = Str(m, "StarSystem");
                        o["marketID"] = Long(m, "MarketID");
                    }
                    if (Str(m, "EngineerModifications") is { } bp)
                        o["engineering"] = Clean(new JsonObject { ["blueprintName"] = bp, ["blueprintLevel"] = Long(m, "Level"), ["blueprintQuality"] = Dbl(m, "Quality") });
                    list.Add(Clean(o));
                }
                yield return Set("storedmodules", "setCommanderStorageModules", at, list);
                break;
            }

            case "Location" or "FSDJump" or "CarrierJump" when Str(e, "StarSystem") is { } system:
            {
                var docked = name != "FSDJump" && Bool(e, "Docked") == true;
                yield return Set("location", "setCommanderTravelLocation", at, Clean(new JsonObject
                {
                    ["starsystemName"] = system,
                    ["starsystemCoords"] = Coords(e),
                    ["stationName"] = docked ? Str(e, "StationName") : null,
                    ["marketID"] = docked ? Long(e, "MarketID") : null,
                    ["starsystemBodyName"] = !docked && Str(e, "BodyType") is "Planet" ? Str(e, "Body") : null,
                }));
                if (name == "FSDJump")
                    yield return Add("addCommanderTravelFSDJump", at, Travel(e, ship, new JsonObject
                    {
                        ["starsystemName"] = system,
                        ["starsystemCoords"] = Coords(e),
                        ["jumpDistance"] = Dbl(e, "JumpDist"),
                    }));
                else if (name == "CarrierJump" && docked)
                    yield return Add("addCommanderTravelCarrierJump", at, Travel(e, ship, new JsonObject
                    {
                        ["starsystemName"] = system,
                        ["starsystemCoords"] = Coords(e),
                        ["stationName"] = Str(e, "StationName"),
                        ["marketID"] = Long(e, "MarketID"),
                    }));
                break;
            }

            case "Docked" when Str(e, "StationName") is { } station:
                yield return Set("location", "setCommanderTravelLocation", at, Clean(new JsonObject
                {
                    ["starsystemName"] = Str(e, "StarSystem") ?? ctx.SystemName,
                    ["stationName"] = station,
                    ["marketID"] = Long(e, "MarketID"),
                }));
                yield return Add("addCommanderTravelDock", at, Travel(e, ship, new JsonObject
                {
                    ["starsystemName"] = Str(e, "StarSystem") ?? ctx.SystemName,
                    ["stationName"] = station,
                    ["marketID"] = Long(e, "MarketID"),
                }));
                break;

            case "Touchdown" when Bool(e, "PlayerControlled") != false && Str(e, "Body") is { } body:
                yield return Add("addCommanderTravelLand", at, Travel(e, ship, new JsonObject
                {
                    ["starsystemName"] = Str(e, "StarSystem") ?? ctx.SystemName,
                    ["starsystemBodyName"] = body,
                    ["starsystemBodyCoords"] = Dbl(e, "Latitude") is { } lat && Dbl(e, "Longitude") is { } lon ? new JsonArray(lat, lon) : null,
                }));
                break;

            case "MissionAccepted" when Long(e, "MissionID") is { } id:
                yield return Add("addCommanderMission", at, Clean(new JsonObject
                {
                    ["missionName"] = Str(e, "Name"),
                    ["missionGameID"] = id,
                    ["missionExpiry"] = Str(e, "Expiry"),
                    ["influenceGain"] = Str(e, "Influence"),
                    ["reputationGain"] = Str(e, "Reputation"),
                    ["starsystemNameOrigin"] = ctx.SystemName,
                    ["stationNameOrigin"] = ctx.StationName,
                    ["minorfactionNameOrigin"] = Str(e, "Faction"),
                    ["starsystemNameTarget"] = Str(e, "DestinationSystem"),
                    ["stationNameTarget"] = Str(e, "DestinationStation"),
                    ["minorfactionNameTarget"] = Str(e, "TargetFaction"),
                    ["commodityName"] = Str(e, "Commodity"),
                    ["commodityCount"] = Long(e, "Count"),
                    ["targetName"] = Str(e, "Target"),
                    ["targetType"] = Str(e, "TargetType"),
                    ["killCount"] = Long(e, "KillCount"),
                    ["passengerType"] = Str(e, "PassengerType"),
                    ["passengerCount"] = Long(e, "PassengerCount"),
                    ["passengerIsVIP"] = Bool(e, "PassengerVIPs"),
                    ["passengerIsWanted"] = Bool(e, "PassengerWanted"),
                }));
                break;

            case "MissionCompleted" when Long(e, "MissionID") is { } id:
            {
                var data = Clean(new JsonObject
                {
                    ["missionGameID"] = id,
                    ["donationCredits"] = Long(e, "Donated"),
                    ["rewardCredits"] = Long(e, "Reward"),
                });
                if (Items(e, "CommodityReward") is { Count: > 0 } commodities) data["rewardCommodities"] = commodities;
                if (Items(e, "MaterialsReward") is { Count: > 0 } materials) data["rewardMaterials"] = materials;
                var effects = new JsonArray();
                foreach (var f in ((e["FactionEffects"] as JsonArray) ?? []).OfType<JsonObject>())
                {
                    if (Str(f, "Faction") is not { Length: > 0 } faction) continue;
                    var influence = (f["Influence"] as JsonArray)?.OfType<JsonObject>().Select(i => Str(i, "Influence")).FirstOrDefault(i => i is not null);
                    effects.Add(Clean(new JsonObject { ["minorfactionName"] = faction, ["influenceGain"] = influence, ["reputationGain"] = Str(f, "Reputation") }));
                }
                if (effects.Count > 0) data["minorfactionEffects"] = effects;
                yield return Add("setCommanderMissionCompleted", at, data);
                break;
            }

            case "MissionAbandoned" when Long(e, "MissionID") is { } id:
                yield return Add("setCommanderMissionAbandoned", at, new JsonObject { ["missionGameID"] = id });
                break;

            case "MissionFailed" when Long(e, "MissionID") is { } id:
                yield return Add("setCommanderMissionFailed", at, new JsonObject { ["missionGameID"] = id });
                break;

            case "CommunityGoal":
                foreach (var g in ((e["CurrentGoals"] as JsonArray) ?? []).OfType<JsonObject>())
                {
                    if (Long(g, "CGID") is not { } cg) continue;
                    yield return Set($"cg:{cg}", "setCommanderCommunityGoalProgress", at, Clean(new JsonObject
                    {
                        ["communitygoalGameID"] = cg,
                        ["contribution"] = Long(g, "PlayerContribution"),
                        ["percentileBand"] = Long(g, "PlayerPercentileBand"),
                        ["percentileBandReward"] = Long(g, "Bonus"),
                        ["isTopRank"] = Bool(g, "PlayerInTopRank"),
                    }));
                }
                break;
        }
    }

    /// <summary>All materials, from the engineering tracker's count (one set-all event).</summary>
    public static InaraEvent Materials(IReadOnlyDictionary<string, int> materials, DateTimeOffset at) =>
        Set("materials", "setCommanderInventoryMaterials", at,
            new JsonArray(materials.Where(m => m.Value > 0).OrderBy(m => m.Key, StringComparer.Ordinal)
                .Select(m => (JsonNode?)new JsonObject { ["itemName"] = m.Key, ["itemCount"] = m.Value }).ToArray()));

    /// <summary>One engineer's standing.</summary>
    public static InaraEvent Engineer(EngineerStanding engineer, DateTimeOffset at) =>
        Set($"engineer:{engineer.Id}", "setCommanderRankEngineer", at, Clean(new JsonObject
        {
            ["engineerName"] = engineer.Name,
            ["rankStage"] = engineer.Progress,
            ["rankValue"] = engineer.Rank,
        }));

    /// <summary>The request body. <paramref name="apiKey"/> null leaves the key out (for showing the request to the user).</summary>
    public static string Request(string? apiKey, string commander, string? fid, bool developing, string appVersion, IEnumerable<JsonObject> events)
    {
        var header = new JsonObject
        {
            ["appName"] = AppName,
            ["appVersion"] = appVersion,
            ["isBeingDeveloped"] = developing,
            ["APIkey"] = apiKey ?? "(hidden)",
            ["commanderName"] = commander,
        };
        if (fid is { Length: > 0 }) header["commanderFrontierID"] = fid;
        return new JsonObject
        {
            ["header"] = header,
            ["events"] = new JsonArray(events.Select(e => (JsonNode?)e.DeepClone()).ToArray()),
        }.ToJsonString();
    }

    /// <summary>Reads Inara's answer to a batch of <paramref name="sent"/> events.</summary>
    public static InaraAnswer Classify(int status, string body, int sent)
    {
        if (status is < 200 or >= 300)
            return new InaraAnswer(InaraOutcome.Retry, 0, 0, status == 0 ? "Inara could not be reached." : $"Inara answered HTTP {status}. Trying again later.");
        JsonObject? root;
        try { root = JsonNode.Parse(body) as JsonObject; }
        catch (JsonException) { root = null; }
        if (root?["header"] is not JsonObject header || Long(header, "eventStatus") is not { } headerStatus)
            return new InaraAnswer(InaraOutcome.Retry, 0, 0, "Inara sent no readable answer. Trying again later.");

        var headerText = Str(header, "eventStatusText");
        var user = header["eventData"] is JsonObject who ? Str(who, "userName") : null;
        if (headerStatus == 400)
            return new InaraAnswer(InaraOutcome.Refused, 0, sent, headerText ?? "Inara refused the API key.", user);
        if (headerStatus >= 500)
            return new InaraAnswer(InaraOutcome.Retry, 0, 0, headerText ?? "Inara had a problem. Trying again later.");

        int accepted = 0, rejected = 0;
        string? firstError = null;
        var answers = (root["events"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        foreach (var a in answers)
        {
            if (Long(a, "eventStatus") == 400)
            {
                rejected++;
                firstError ??= Str(a, "eventStatusText");
            }
            else accepted++;
        }
        // Answers missing for some events: count them as taken (Inara answers in order, one per event).
        accepted += Math.Max(0, sent - answers.Count);
        var reason = rejected > 0 ? firstError ?? "Inara turned some events down." : headerText ?? "OK";
        return new InaraAnswer(InaraOutcome.Done, accepted, rejected, reason, user);
    }

    // ---- Helpers ------------------------------------------------------------------------------

    private static InaraEvent Set(string key, string name, DateTimeOffset at, JsonNode data) => new(key, Event(name, at, data));
    private static InaraEvent Add(string name, DateTimeOffset at, JsonNode data) => new(null, Event(name, at, data));

    private static JsonObject Event(string name, DateTimeOffset at, JsonNode data) => new()
    {
        ["eventName"] = name,
        ["eventTimestamp"] = at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
        ["eventData"] = data,
    };

    private static InaraEvent? StoredShip(JsonObject s, string? system, string? station, long? market, DateTimeOffset at)
    {
        if (Str(s, "ShipType") is not { } type || Long(s, "ShipID") is not { } id) return null;
        return Set($"stored:{id}", "setCommanderShip", at, Clean(new JsonObject
        {
            ["shipType"] = type,
            ["shipGameID"] = id,
            ["shipName"] = Str(s, "Name"),
            ["isHot"] = Bool(s, "Hot"),
            ["shipHullValue"] = Long(s, "Value"),
            ["starsystemName"] = system,
            ["stationName"] = station,
            ["marketID"] = market,
        }));
    }

    private static JsonObject Travel(JsonObject e, InaraShip? ship, JsonObject data)
    {
        if (Bool(e, "Taxi") == true)
        {
            data[Bool(e, "Multicrew") == true ? "isTaxiDropship" : "isTaxiShuttle"] = true;
        }
        else if (ship is not null)
        {
            data["shipType"] = ship.Type;
            data["shipGameID"] = ship.Id;
        }
        return Clean(data);
    }

    private static JsonObject Module(JsonObject m)
    {
        var o = new JsonObject
        {
            ["slotName"] = Str(m, "Slot"),
            ["itemName"] = Str(m, "Item"),
            ["itemValue"] = Long(m, "Value"),
            ["itemHealth"] = Dbl(m, "Health"),
            ["isOn"] = Bool(m, "On"),
            ["itemPriority"] = Long(m, "Priority"),
            ["itemAmmoClip"] = Long(m, "AmmoInClip"),
            ["itemAmmoHopper"] = Long(m, "AmmoInHopper"),
        };
        if (m["Engineering"] is JsonObject eng)
        {
            var mods = new JsonArray();
            foreach (var mod in ((eng["Modifiers"] as JsonArray) ?? []).OfType<JsonObject>())
                mods.Add(Clean(new JsonObject
                {
                    ["name"] = Str(mod, "Label"),
                    ["value"] = Dbl(mod, "Value"),
                    ["originalValue"] = Dbl(mod, "OriginalValue"),
                    ["lessIsGood"] = Long(mod, "LessIsGood") is { } less ? less != 0 : null,
                }));
            o["engineering"] = Clean(new JsonObject
            {
                ["blueprintName"] = Str(eng, "BlueprintName"),
                ["blueprintLevel"] = Long(eng, "Level"),
                ["blueprintQuality"] = Dbl(eng, "Quality"),
                ["experimentalEffect"] = Str(eng, "ExperimentalEffect"),
                ["modifiers"] = mods,
            });
        }
        return Clean(o);
    }

    private static JsonArray? Items(JsonObject e, string key)
    {
        if (e[key] is not JsonArray list) return null;
        var result = new JsonArray();
        foreach (var i in list.OfType<JsonObject>())
            if (Str(i, "Name") is { } n && Long(i, "Count") is { } c)
                result.Add(new JsonObject { ["itemName"] = n, ["itemCount"] = c });
        return result;
    }

    private static JsonArray? Coords(JsonObject e) =>
        e["StarPos"] is JsonArray { Count: 3 } p && p.All(v => v is JsonValue) ? (JsonArray)p.DeepClone() : null;

    /// <summary>Leaves out the fields that are null, as Inara wants unknown values unset.</summary>
    private static JsonObject Clean(JsonObject o)
    {
        foreach (var key in o.Where(kv => kv.Value is null).Select(kv => kv.Key).ToList()) o.Remove(key);
        return o;
    }

    private static string? Str(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    private static long? Long(JsonObject o, string key)
    {
        if (o[key] is not JsonValue v) return null;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<double>(out var d)) return (long)d;
        return null;
    }

    private static double? Dbl(JsonObject o, string key)
    {
        if (o[key] is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }

    private static bool? Bool(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
}
