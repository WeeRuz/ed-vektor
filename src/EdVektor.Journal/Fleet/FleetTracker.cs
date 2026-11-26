using System.Text.Json;

namespace EdVektor.Journal.Fleet;

/// <summary>One engineered value on a module, as the Loadout event gives it.</summary>
public sealed record ModuleModifier(string Label, double Value, double Original, bool LessIsGood)
{
    /// <summary>How much better (positive) or worse (negative) than the module's base value, in percent; null when the base is 0.</summary>
    public double? ImprovementPercent
    {
        get
        {
            if (Original == 0) return null;
            var pct = (Value - Original) / Math.Abs(Original) * 100;
            return LessIsGood ? -pct : pct;
        }
    }
}

/// <summary>How a fitted module is engineered.</summary>
/// <param name="Blueprint">The journal's BlueprintName, e.g. "FSD_LongRange".</param>
/// <param name="Experimental">The journal's ExperimentalEffect symbol, e.g. "special_fsd_heavy".</param>
/// <param name="ExperimentalName">The game's name for it, e.g. "Mass Manager", when the journal gave one.</param>
public sealed record ModuleEngineering(string? Engineer, string Blueprint, int Level, double Quality, string? Experimental,
    string? ExperimentalName, IReadOnlyList<ModuleModifier> Modifiers);

/// <summary>A module fitted to a ship.</summary>
/// <param name="Slot">The journal's slot, e.g. "Slot03_Size6", "MediumHardpoint1".</param>
/// <param name="Item">Lower-case journal item, e.g. "int_fuelscoop_size6_class5".</param>
/// <param name="Health">0 to 1.</param>
public sealed record FittedModule(string Slot, string Item, bool On, int Priority, double Health, long? Value, ModuleEngineering? Engineering)
{
    public string Name => Outfitting.NameOf(Item);
    public string SlotName => Outfitting.SlotName(Slot);
    public SlotKind Kind => Outfitting.KindOf(Slot);
}

/// <summary>Where a ship (or a stored module) is.</summary>
/// <param name="Arrives">For one in transit: when it gets there, if the journal said.</param>
/// <param name="Updated">When the journal last said where it is.</param>
public sealed record FleetPlace(string? System, string? Station, long? MarketId, bool InTransit, DateTimeOffset? Arrives, DateTimeOffset Updated)
{
    public static readonly FleetPlace Unknown = new(null, null, null, false, null, default);
}

/// <summary>One ship you own, as far as the journal has told.</summary>
public sealed class OwnedShip(long id, string type)
{
    public long Id { get; } = id;

    /// <summary>Lower-case journal symbol, e.g. "explorer_nx".</summary>
    public string Type { get; internal set; } = type.Trim().ToLowerInvariant();
    public string TypeName => ShipCatalog.NameOf(Type);

    /// <summary>The name you gave it ("" when none).</summary>
    public string Name { get; internal set; } = "";
    public string Ident { get; internal set; } = "";

    /// <summary>Its name if it has one, else its type.</summary>
    public string Title => Name.Length > 0 ? Name : TypeName;

    public long HullValue { get; internal set; }
    public long ModulesValue { get; internal set; }

    /// <summary>What the shipyard said it is worth (StoredShips), for ships never flown since the journal began.</summary>
    public long StoredValue { get; internal set; }
    public long Rebuy { get; internal set; }

    /// <summary>0 to 1.</summary>
    public double HullHealth { get; internal set; } = 1;
    public double UnladenMass { get; internal set; }
    public int CargoCapacity { get; internal set; }
    public double MaxJumpRange { get; internal set; }
    public double FuelMain { get; internal set; }
    public double FuelReserve { get; internal set; }
    public bool Hot { get; internal set; }

    public IReadOnlyList<FittedModule> Modules { get; internal set; } = [];

    /// <summary>The whole Loadout event as the game wrote it (for EDSY, Coriolis and copying); null when never seen.</summary>
    public string? LoadoutJson { get; internal set; }
    public DateTimeOffset? LoadoutSeen { get; internal set; }

    public FleetPlace Place { get; internal set; } = FleetPlace.Unknown;

    /// <summary>From the last shipyard that listed it elsewhere: what moving it there costs and takes, and which station said so.</summary>
    public long? TransferPrice { get; internal set; }
    public TimeSpan? TransferTime { get; internal set; }
    public string? TransferQuotedAt { get; internal set; }

    public long TotalValue => HullValue + ModulesValue is var v and > 0 ? v : StoredValue;

    public int EngineeredModules => Modules.Count(m => m.Engineering is not null);
}

/// <summary>A module in storage.</summary>
/// <param name="StorageSlot">The game's storage slot number (-1 when not yet known, e.g. right after storing).</param>
/// <param name="Item">Lower-case journal item.</param>
/// <param name="Blueprint">The journal's EngineerModifications, e.g. "FSD_LongRange"; null when not engineered.</param>
public sealed record StoredModule(int StorageSlot, string Item, string? LocalName, FleetPlace Place, long? TransferCost, TimeSpan? TransferTime,
    long? BuyPrice, bool Hot, string? Blueprint, int Level, double Quality)
{
    public string Name => Outfitting.NameOf(Item);
}

/// <summary>
/// Follows your ships and stored modules from the journal: what you own, how each ship is fitted, where it is and where
/// your stored modules are. Loadout gives the full build of the ship you fly; StoredShips and StoredModules (written at
/// shipyards and outfitting) list the rest; buying, selling, swapping, transfers and storing modules move them between.
/// </summary>
public sealed class FleetTracker
{
    public static readonly IReadOnlySet<string> Events = new HashSet<string>(StringComparer.Ordinal)
    {
        "LoadGame", "Loadout", "StoredShips", "StoredModules", "ShipyardBuy", "ShipyardNew", "ShipyardSell", "ShipyardSwap",
        "ShipyardTransfer", "SellShipOnRebuy", "ShipRedeemed", "SetUserShipName", "HullDamage", "RepairAll", "Repair",
        "Location", "Docked", "Undocked", "FSDJump", "CarrierJump", "ModuleStore", "MassModuleStore", "ModuleRetrieve",
        "ModuleSellRemote", "FetchRemoteModule",
    };

    private readonly Dictionary<long, OwnedShip> _ships = [];
    private List<StoredModule> _stored = [];

    public IReadOnlyDictionary<long, OwnedShip> Ships => _ships;

    /// <summary>The ship you fly (or flew last), if known.</summary>
    public long? CurrentShipId { get; private set; }
    public OwnedShip? Current => CurrentShipId is { } id ? _ships.GetValueOrDefault(id) : null;

    public IReadOnlyList<StoredModule> StoredModules => _stored;

    /// <summary>When the game last listed every stored module (null: never).</summary>
    public DateTimeOffset? StoredModulesListed { get; private set; }

    /// <summary>Where you are: system, and the station while docked.</summary>
    public string? System { get; private set; }
    public string? Station { get; private set; }
    public long? MarketId { get; private set; }
    public bool Docked { get; private set; }

    public long TotalValue => _ships.Values.Sum(s => s.TotalValue);

    /// <summary>Takes one journal event; true when it changed something.</summary>
    public bool Observe(string eventName, DateTimeOffset ts, JsonElement e)
    {
        switch (eventName)
        {
            case "Location":
                System = Str(e, "StarSystem") ?? System;
                Docked = Bool(e, "Docked");
                Station = Docked ? StationOf(e) : null;
                MarketId = Docked ? Long(e, "MarketID") : null;
                return true;
            case "Docked":
                System = Str(e, "StarSystem") ?? System;
                Station = StationOf(e);
                MarketId = Long(e, "MarketID");
                Docked = true;
                return true;
            case "Undocked":
                Docked = false;
                Station = null;
                MarketId = null;
                return true;
            case "FSDJump" or "CarrierJump":
                System = Str(e, "StarSystem") ?? System;
                if (eventName == "FSDJump" || !Bool(e, "Docked"))
                {
                    Docked = false;
                    Station = null;
                    MarketId = null;
                }
                return true;
            case "LoadGame":
            {
                if (Long(e, "ShipID") is not { } id || Str(e, "Ship") is not { } type || ShipCatalog.IsNotAShip(type)) return false;
                CurrentShipId = id;
                var s = Ship(id, type);
                if (Str(e, "ShipName") is { } name) s.Name = name.Trim();
                if (Str(e, "ShipIdent") is { } ident) s.Ident = ident.Trim();
                return true;
            }
            case "Loadout":
                return OnLoadout(ts, e);
            case "ShipyardBuy":
                if (Long(e, "SellShipID") is { } sold) _ships.Remove(sold);
                if (Long(e, "StoreShipID") is { } stored) StoreHere(stored, ts);
                return true;
            case "ShipyardNew":
            {
                if (Long(e, "NewShipID") is not { } id || Str(e, "ShipType") is not { } type) return false;
                _ships[id] = new OwnedShip(id, type) { Place = Here(ts) };
                CurrentShipId = id;
                return true;
            }
            case "ShipyardSell":
                return Long(e, "SellShipID") is { } sell && _ships.Remove(sell);
            case "SellShipOnRebuy":
                return (Long(e, "SellShipId") ?? Long(e, "SellShipID")) is { } gone && _ships.Remove(gone);
            case "ShipyardSwap":
            {
                if (Long(e, "SellShipID") is { } swappedOut) _ships.Remove(swappedOut);
                if (Long(e, "StoreShipID") is { } storedOld) StoreHere(storedOld, ts);
                if (Long(e, "ShipID") is { } id && Str(e, "ShipType") is { } type)
                {
                    Ship(id, type);
                    CurrentShipId = id;
                }
                return true;
            }
            case "ShipyardTransfer":
            {
                if (Long(e, "ShipID") is not { } id || Str(e, "ShipType") is not { } type) return false;
                var s = Ship(id, type);
                var seconds = Long(e, "TransferTime") ?? 0;
                s.Place = new FleetPlace(System, Station, Long(e, "MarketID") ?? MarketId, seconds > 0, ts.AddSeconds(seconds), ts);
                s.TransferPrice = null;
                s.TransferTime = null;
                return true;
            }
            case "ShipRedeemed":
            {
                if (Long(e, "NewShipID") is not { } id || Str(e, "ShipType") is not { } type) return false;
                if (!_ships.ContainsKey(id)) _ships[id] = new OwnedShip(id, type) { Place = Here(ts) };
                return true;
            }
            case "SetUserShipName":
            {
                if (Long(e, "ShipID") is not { } id || !_ships.TryGetValue(id, out var s)) return false;
                s.Name = (Str(e, "UserShipName") ?? "").Trim();
                s.Ident = (Str(e, "UserShipId") ?? "").Trim();
                return true;
            }
            case "StoredShips":
                return OnStoredShips(ts, e);
            case "HullDamage":
                if (e.TryGetProperty("PlayerPilot", out var pp) && pp.ValueKind == JsonValueKind.False) return false;
                if (Bool(e, "Fighter") || Current is not { } hurt) return false;
                hurt.HullHealth = Dbl(e, "Health") ?? hurt.HullHealth;
                return true;
            case "RepairAll":
                if (Current is not { } fixedAll) return false;
                fixedAll.HullHealth = 1;
                return true;
            case "Repair":
            {
                if (Current is not { } ship) return false;
                var items = Items(e, "Items").Select(i => i.ValueKind == JsonValueKind.String ? i.GetString() : null).ToList();
                if (Str(e, "Item") is { } one) items.Add(one);
                if (!items.Any(i => i is not null && (i.Equals("Hull", StringComparison.OrdinalIgnoreCase) || i.Equals("All", StringComparison.OrdinalIgnoreCase))))
                    return false;
                ship.HullHealth = 1;
                return true;
            }
            case "StoredModules":
                return OnStoredModules(ts, e);
            case "ModuleStore":
                if (Str(e, "StoredItem") is not { } storedItem) return false;
                _stored.Add(Stored(storedItem, Str(e, "StoredItem_Localised"), e, ts));
                return true;
            case "MassModuleStore":
            {
                var any = false;
                foreach (var i in Items(e, "Items"))
                {
                    if (Str(i, "Name") is not { } item) continue;
                    _stored.Add(Stored(item, null, i, ts));
                    any = true;
                }
                return any;
            }
            case "ModuleRetrieve":
            {
                if (Str(e, "RetrievedItem") is not { } item) return false;
                var symbol = Commodity.Symbol(item);
                var blueprint = Str(e, "EngineerModifications");
                var market = Long(e, "MarketID") ?? MarketId;
                var i = _stored.FindIndex(m => m.Item == symbol && m.Blueprint == blueprint && m.Place.MarketId == market && !m.Place.InTransit);
                if (i < 0) i = _stored.FindIndex(m => m.Item == symbol && m.Blueprint == blueprint);
                if (i < 0) return false;
                _stored.RemoveAt(i);
                return true;
            }
            case "ModuleSellRemote":
            {
                var slot = Long(e, "StorageSlot");
                var i = slot is { } n ? _stored.FindIndex(m => m.StorageSlot == n) : -1;
                if (i < 0 && Str(e, "SellItem") is { } soldItem) i = _stored.FindIndex(m => m.Item == Commodity.Symbol(soldItem));
                if (i < 0) return false;
                _stored.RemoveAt(i);
                return true;
            }
            case "FetchRemoteModule":
            {
                if (Long(e, "StorageSlot") is not { } slot) return false;
                var i = _stored.FindIndex(m => m.StorageSlot == slot);
                if (i < 0) return false;
                var seconds = Long(e, "TransferTime") ?? 0;
                _stored[i] = _stored[i] with
                {
                    Place = new FleetPlace(System, Station, MarketId, seconds > 0, ts.AddSeconds(seconds), ts),
                    TransferCost = null,
                    TransferTime = null,
                };
                return true;
            }
        }
        return false;
    }

    private bool OnLoadout(DateTimeOffset ts, JsonElement e)
    {
        if (Long(e, "ShipID") is not { } id || Str(e, "Ship") is not { } type || ShipCatalog.IsNotAShip(type)) return false;
        CurrentShipId = id;
        var s = Ship(id, type);
        s.Type = type.Trim().ToLowerInvariant();
        s.Name = (Str(e, "ShipName") ?? "").Trim();
        s.Ident = (Str(e, "ShipIdent") ?? "").Trim();
        s.HullValue = Long(e, "HullValue") ?? 0;
        s.ModulesValue = Long(e, "ModulesValue") ?? 0;
        s.Rebuy = Long(e, "Rebuy") ?? 0;
        s.HullHealth = Dbl(e, "HullHealth") ?? 1;
        s.UnladenMass = Dbl(e, "UnladenMass") ?? 0;
        s.CargoCapacity = (int)(Long(e, "CargoCapacity") ?? 0);
        s.MaxJumpRange = Dbl(e, "MaxJumpRange") ?? 0;
        if (e.TryGetProperty("FuelCapacity", out var fuel) && fuel.ValueKind == JsonValueKind.Object)
        {
            s.FuelMain = Dbl(fuel, "Main") ?? 0;
            s.FuelReserve = Dbl(fuel, "Reserve") ?? 0;
        }
        s.Hot = Bool(e, "Hot");
        s.Modules = [.. Items(e, "Modules").Select(Fitted).OfType<FittedModule>()];
        s.LoadoutJson = e.GetRawText();
        s.LoadoutSeen = ts;
        s.Place = Here(ts);
        s.TransferPrice = null;
        s.TransferTime = null;
        return true;
    }

    private bool OnStoredShips(DateTimeOffset ts, JsonElement e)
    {
        var seen = new HashSet<long>();
        var system = Str(e, "StarSystem");
        var station = StationOf(e);
        var market = Long(e, "MarketID");
        foreach (var (list, here) in new[] { ("ShipsHere", true), ("ShipsRemote", false) })
        {
            foreach (var st in Items(e, list))
            {
                if (Long(st, "ShipID") is not { } id || Str(st, "ShipType") is not { } type) continue;
                seen.Add(id);
                var s = Ship(id, type);
                if (Str(st, "Name") is { } name && name.Trim().Length > 0) s.Name = name.Trim();
                s.StoredValue = Long(st, "Value") ?? s.StoredValue;
                s.Hot = Bool(st, "Hot");
                var inTransit = Bool(st, "InTransit");
                if (inTransit)
                {
                    // A transfer under way goes to the station that lists it, as far as the game lets you ask.
                    var arrives = s.Place.InTransit && s.Place.Arrives > ts ? s.Place.Arrives : null;
                    s.Place = new FleetPlace(system, station, market, true, arrives, ts);
                    s.TransferPrice = null;
                    s.TransferTime = null;
                }
                else if (here)
                {
                    s.Place = new FleetPlace(system, station, market, false, null, ts);
                    s.TransferPrice = null;
                    s.TransferTime = null;
                }
                else
                {
                    var shipMarket = Long(st, "ShipMarketID");
                    var shipSystem = Str(st, "StarSystem");
                    // Keep the station we knew when the ship is still at the same market.
                    var keepStation = s.Place.MarketId == shipMarket && shipMarket is not null ? s.Place.Station : null;
                    s.Place = new FleetPlace(shipSystem, keepStation, shipMarket, false, null, ts);
                    s.TransferPrice = Long(st, "TransferPrice");
                    s.TransferTime = Long(st, "TransferTime") is { } secs ? TimeSpan.FromSeconds(secs) : null;
                    s.TransferQuotedAt = station;
                }
            }
        }
        // StoredShips lists every ship but the one you are in: anything else is gone.
        foreach (var id in _ships.Keys.Where(id => !seen.Contains(id) && id != CurrentShipId).ToList()) _ships.Remove(id);
        return true;
    }

    private bool OnStoredModules(DateTimeOffset ts, JsonElement e)
    {
        var system = Str(e, "StarSystem");
        var station = StationOf(e);
        var market = Long(e, "MarketID");
        var list = new List<StoredModule>();
        foreach (var i in Items(e, "Items"))
        {
            if (Str(i, "Name") is not { } name) continue;
            var inTransit = Bool(i, "InTransit");
            var itemMarket = Long(i, "MarketID");
            var itemSystem = Str(i, "StarSystem");
            // Items at this station carry no system or market of their own; transfers come here.
            var atHere = inTransit || itemMarket is null || itemMarket == market;
            var old = _stored.FirstOrDefault(m => m.StorageSlot == (int)(Long(i, "StorageSlot") ?? -1));
            var arrives = inTransit && old?.Place.InTransit == true && old.Place.Arrives > ts ? old.Place.Arrives : null;
            var place = atHere
                ? new FleetPlace(system, station, market, inTransit, arrives, ts)
                : new FleetPlace(itemSystem, null, itemMarket, false, null, ts);
            list.Add(new StoredModule(
                (int)(Long(i, "StorageSlot") ?? -1), Commodity.Symbol(name), Str(i, "Name_Localised"), place,
                atHere ? null : Long(i, "TransferCost"),
                atHere ? null : Long(i, "TransferTime") is { } secs ? TimeSpan.FromSeconds(secs) : null,
                Long(i, "BuyPrice"), Bool(i, "Hot"), Str(i, "EngineerModifications"), (int)(Long(i, "Level") ?? 0), Dbl(i, "Quality") ?? 0));
        }
        _stored = list;
        StoredModulesListed = ts;
        return true;
    }

    private StoredModule Stored(string item, string? localName, JsonElement e, DateTimeOffset ts) => new(
        -1, Commodity.Symbol(item), localName, new FleetPlace(System, Station, Long(e, "MarketID") ?? MarketId, false, null, ts),
        null, null, null, Bool(e, "Hot"), Str(e, "EngineerModifications"), (int)(Long(e, "Level") ?? 0), Dbl(e, "Quality") ?? 0);

    private OwnedShip Ship(long id, string type)
    {
        if (!_ships.TryGetValue(id, out var s)) _ships[id] = s = new OwnedShip(id, type);
        // The game reuses ids of ships sold: the type named last wins.
        else if (!s.Type.Equals(type.Trim(), StringComparison.OrdinalIgnoreCase)) s.Type = type.Trim().ToLowerInvariant();
        return s;
    }

    private void StoreHere(long id, DateTimeOffset ts)
    {
        if (_ships.TryGetValue(id, out var s)) s.Place = Here(ts);
    }

    private FleetPlace Here(DateTimeOffset ts) => new(System, Docked ? Station : null, Docked ? MarketId : null, false, null, ts);

    private static FittedModule? Fitted(JsonElement m)
    {
        if (Str(m, "Slot") is not { } slot || Str(m, "Item") is not { } item) return null;
        ModuleEngineering? eng = null;
        if (m.TryGetProperty("Engineering", out var en) && en.ValueKind == JsonValueKind.Object && Str(en, "BlueprintName") is { } bp)
        {
            eng = new ModuleEngineering(Str(en, "Engineer"), bp, (int)(Long(en, "Level") ?? 0), Dbl(en, "Quality") ?? 0,
                Str(en, "ExperimentalEffect"), Str(en, "ExperimentalEffect_Localised"),
                [.. Items(en, "Modifiers").Where(x => Dbl(x, "Value") is not null).Select(x => new ModuleModifier(
                    Str(x, "Label") ?? "", Dbl(x, "Value") ?? 0, Dbl(x, "OriginalValue") ?? 0, (Long(x, "LessIsGood") ?? 0) == 1))]);
        }
        return new FittedModule(slot, item.Trim().ToLowerInvariant(), !m.TryGetProperty("On", out var on) || on.ValueKind != JsonValueKind.False,
            (int)(Long(m, "Priority") ?? 0), Dbl(m, "Health") ?? 1, Long(m, "Value"), eng);
    }

    /// <summary>"$EXT_PANEL_ColonisationShip; Teshigahara Depot" → "Teshigahara Depot".</summary>
    private static string? StationOf(JsonElement e)
    {
        var raw = Str(e, "StationName")?.Trim();
        if (string.IsNullOrEmpty(raw)) return null;
        if (raw.StartsWith('$') && raw.IndexOf(';') is var i and > 0)
        {
            var rest = raw[(i + 1)..].Trim();
            return rest.Length > 0 ? rest : Outfitting.SplitCamel(raw[1..i].Replace("EXT_PANEL_", "", StringComparison.Ordinal));
        }
        return raw;
    }

    private static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? (v.TryGetInt64(out var i) ? i : (long)Math.Round(v.GetDouble()))
            : null;

    private static double? Dbl(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
