using System.Text.Json;

namespace EdVektor.Journal;

/// <summary>What the status bar shows about the commander, at one moment.</summary>
/// <param name="Credits">Credit balance; null until the journal has said (LoadGame or Status.json).</param>
/// <param name="CartographicValue">Estimated value of unsold cartographic data.</param>
/// <param name="CartographicBodies">Scanned bodies in that data.</param>
/// <param name="CartographicSystems">Systems those bodies are in.</param>
/// <param name="CartographicFirstDiscovered">Bodies in that data nobody had scanned before.</param>
/// <param name="CartographicFirstMapped">Bodies in that data you mapped first.</param>
/// <param name="ExobiologyValue">Value of unsold exobiology samples, with the first footfall bonus (x5) where it applies.</param>
/// <param name="ExobiologySamples">Analysed samples not sold yet.</param>
/// <param name="ExobiologyFirstFootfall">Samples from bodies nobody had set foot on before you.</param>
/// <param name="InMainMenu">The game is in its main menu (its main-menu music played), or closed (Shutdown).</param>
public sealed record CommanderStatus(
    string? Commander,
    long? Credits,
    string? StarSystem,
    string? Ship,
    long CartographicValue,
    int CartographicBodies,
    int CartographicSystems,
    int CartographicFirstDiscovered,
    int CartographicFirstMapped,
    long ExobiologyValue,
    int ExobiologySamples,
    int ExobiologyFirstFootfall,
    bool InMainMenu = false,
    long? ShipId = null)
{
    public static readonly CommanderStatus Empty = new(null, null, null, null, 0, 0, 0, 0, 0, 0, 0, 0);
}

/// <summary>
/// Follows credits, location and unsold exploration and exobiology data through the journal.
/// Feed it every event (as a <see cref="JournalReader.Observer"/>); read <see cref="Snapshot"/>.
/// </summary>
/// <remarks>Not thread-safe: use from the reader's thread and hand snapshots on.</remarks>
public sealed class CommanderTracker : IJournalObserver
{
    private sealed record Body(string System, bool IsStar, string Type, double Mass, bool Terraformable, bool WasDiscovered, bool WasMapped);
    private sealed record Mapping(bool Efficient);
    /// <param name="FirstFootfall">Nobody had set foot on the body before: the sale pays five times the base value.</param>
    private sealed record Sample(string System, string Species, long BaseValue, bool FirstFootfall)
    {
        public long Value => FirstFootfall ? BaseValue * FirstFootfallMultiplier : BaseValue;
    }

    /// <summary>Exobiology from a body without an earlier footfall sells for five times the base value.</summary>
    public const int FirstFootfallMultiplier = 5;

    // Unsold cartographic data, by system then body name.
    private readonly Dictionary<string, Dictionary<string, Body>> _bodies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Mapping> _mapped = new(StringComparer.OrdinalIgnoreCase);
    // Systems where every body was found (FSSAllBodiesFound): 1,000 CR per body on top, sold with the system.
    private readonly Dictionary<string, int> _fullScans = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _soldBodies = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Sample> _samples = [];
    // WasFootfalled from each body's Scan, by (SystemAddress, BodyID). Kept after sales: still true for later samples.
    private readonly Dictionary<(long System, long Body), bool> _footfalled = [];

    private string? _commander;
    private long? _credits;
    private string? _system;
    private string? _ship;
    private long? _shipId;
    private bool _mainMenu;
    private CommanderStatus? _snapshot = CommanderStatus.Empty;

    private static readonly HashSet<string> Watched = new(StringComparer.Ordinal)
    {
        "Commander", "LoadGame", "Location", "FSDJump", "CarrierJump", "Loadout", "ShipyardSwap",
        "Scan", "SAAScanComplete", "FSSAllBodiesFound", "SellExplorationData", "MultiSellExplorationData",
        "ScanOrganic", "SellOrganicData", "Died", "Music", "Shutdown",
        // Credit changes
        "MarketBuy", "MarketSell", "RedeemVoucher", "MissionCompleted", "RefuelAll", "RefuelPartial",
        "Repair", "RepairAll", "BuyAmmo", "RestockVehicle", "BuyDrones", "SellDrones", "ShipyardBuy",
        "ShipyardSell", "ShipyardTransfer", "ModuleBuy", "ModuleSell", "ModuleSellRemote", "FetchRemoteModule",
        "PayFines", "PayBounties", "PayLegacyFines", "Resurrect", "BuyExplorationData", "BuyTradeData",
        "CommunityGoalReward", "PowerplaySalary", "SearchAndRescue", "SellShipOnRebuy", "CrewHire",
        "NpcCrewPaidWage", "BuyMicroResources", "SellMicroResources", "BuySuit", "SellSuit", "BuyWeapon",
        "SellWeapon", "UpgradeSuit", "UpgradeWeapon", "CarrierBuy", "CarrierBankTransfer", "CarrierDepositFuel",
    };

    public bool Wants(string eventName) => Watched.Contains(eventName);

    /// <summary>The current state; a new object after every change.</summary>
    public CommanderStatus Snapshot => _snapshot ??= Build();

    /// <summary>The live balance from Status.json, which the game keeps up to date while it runs.</summary>
    public void ApplyBalance(long balance)
    {
        if (_credits == balance) return;
        _credits = balance;
        _snapshot = null;
    }

    public void Observe(string eventName, DateTimeOffset timestamp, JsonElement e)
    {
        _snapshot = null;
        switch (eventName)
        {
            case "Music":
                _mainMenu = Str(e, "MusicTrack") == "MainMenu";
                break;
            case "Shutdown":
                _mainMenu = true;
                break;
            case "Commander":
                _commander = Str(e, "Name") ?? _commander;
                break;
            case "LoadGame":
                _mainMenu = false;
                _commander = Str(e, "Commander") ?? _commander;
                _credits = Long(e, "Credits") ?? _credits;
                _ship = Str(e, "ShipName") is { Length: > 0 } name ? name : Str(e, "Ship_Localised") ?? Str(e, "Ship") ?? _ship;
                _shipId = Long(e, "ShipID") ?? _shipId;
                break;
            case "Loadout":
                _ship = Str(e, "ShipName") is { Length: > 0 } n ? n : Str(e, "Ship") ?? _ship;
                _shipId = Long(e, "ShipID") ?? _shipId;
                break;
            case "Location" or "FSDJump" or "CarrierJump":
                _system = Str(e, "StarSystem") ?? _system;
                break;

            case "Scan":
                OnScan(e);
                break;
            case "FSSAllBodiesFound":
                if ((Str(e, "SystemName") ?? _system) is { } full && Long(e, "Count") is { } bodyCount)
                    _fullScans[full] = (int)bodyCount;
                break;
            case "SAAScanComplete":
                if (Str(e, "BodyName") is { } mapped)
                    _mapped[mapped] = new Mapping(Long(e, "ProbesUsed") <= Long(e, "EfficiencyTarget"));
                break;
            case "SellExplorationData":
                if (e.TryGetProperty("Systems", out var systems) && systems.ValueKind == JsonValueKind.Array)
                    foreach (var s in systems.EnumerateArray())
                        if (s.ValueKind == JsonValueKind.String) Sold(s.GetString()!);
                Add(Long(e, "TotalEarnings"));
                break;
            case "MultiSellExplorationData":
                if (e.TryGetProperty("Discovered", out var found) && found.ValueKind == JsonValueKind.Array)
                    foreach (var s in found.EnumerateArray())
                        if (Str(s, "SystemName") is { } sys) Sold(sys);
                Add(Long(e, "TotalEarnings"));
                break;

            case "ScanOrganic":
                if (Str(e, "ScanType") == "Analyse")
                {
                    var species = Str(e, "Species_Localised") ?? Str(e, "Species") ?? "?";
                    // First footfall: the body's Scan said nobody had landed there (no Scan seen: no bonus).
                    var first = Long(e, "SystemAddress") is { } sa && Long(e, "Body") is { } bid
                        && _footfalled.TryGetValue((sa, bid), out var footfalled) && !footfalled;
                    _samples.Add(new Sample(_system ?? "", species, ExobiologyValue.Of(species) ?? 0, first));
                }
                break;
            case "SellOrganicData":
                _samples.Clear();
                if (e.TryGetProperty("BioData", out var bio) && bio.ValueKind == JsonValueKind.Array)
                    foreach (var b in bio.EnumerateArray())
                        Add((Long(b, "Value") ?? 0) + (Long(b, "Bonus") ?? 0));
                break;
            case "Died":
                // Unsold data is lost with the ship.
                _bodies.Clear();
                _fullScans.Clear();
                _mapped.Clear();
                _samples.Clear();
                break;

            // ---- Credits -------------------------------------------------------------------------
            case "MarketBuy": Sub(Long(e, "TotalCost")); break;
            case "MarketSell": Add(Long(e, "TotalSale")); break;
            case "RedeemVoucher": Add(Long(e, "Amount")); break;
            case "MissionCompleted": Add(Long(e, "Reward")); Sub(Long(e, "Donated")); break;
            case "RefuelAll" or "RefuelPartial" or "Repair" or "RepairAll" or "BuyAmmo" or "RestockVehicle"
                or "PayFines" or "PayBounties" or "PayLegacyFines" or "Resurrect" or "BuyExplorationData"
                or "BuyTradeData" or "FetchRemoteModule" or "CrewHire":
                Sub(Long(e, "Cost") ?? Long(e, "Amount") ?? Long(e, "TransferCost"));
                break;
            case "BuyDrones": Sub(Long(e, "TotalCost")); break;
            case "SellDrones": Add(Long(e, "TotalSale")); break;
            case "ShipyardBuy": Sub(Long(e, "ShipPrice")); Add(Long(e, "SellPrice")); break;
            case "ShipyardSell": Add(Long(e, "ShipPrice")); break;
            case "ShipyardTransfer": Sub(Long(e, "TransferPrice")); break;
            case "ModuleBuy": Sub(Long(e, "BuyPrice")); Add(Long(e, "SellPrice")); break;
            case "ModuleSell" or "ModuleSellRemote": Add(Long(e, "SellPrice")); break;
            case "CommunityGoalReward" or "PowerplaySalary": Add(Long(e, "Reward") ?? Long(e, "Amount")); break;
            case "SearchAndRescue": Add(Long(e, "Reward")); break;
            case "SellShipOnRebuy": Add(Long(e, "ShipPrice")); break;
            case "NpcCrewPaidWage": break; // paid from earnings already counted
            case "BuyMicroResources": Sub(Long(e, "TotalCost") ?? Long(e, "Price")); break;
            case "SellMicroResources": Add(Long(e, "Price")); break;
            case "BuySuit" or "BuyWeapon": Sub(Long(e, "Price")); break;
            case "SellSuit" or "SellWeapon": Add(Long(e, "Price")); break;
            case "UpgradeSuit" or "UpgradeWeapon": Sub(Long(e, "Cost")); break;
            case "CarrierBuy": Sub(Long(e, "Price")); break;
            case "CarrierBankTransfer": _credits = Long(e, "PlayerBalance") ?? _credits; break;
            case "CarrierDepositFuel": break;
        }
    }

    private void OnScan(JsonElement e)
    {
        if (Long(e, "SystemAddress") is { } sa && Long(e, "BodyID") is { } bid && Bool(e, "WasFootfalled") is { } ff)
            _footfalled[(sa, bid)] = ff;

        if (Str(e, "ScanType") == "NavBeaconDetail") return; // bought data, not sellable
        var name = Str(e, "BodyName");
        var system = Str(e, "StarSystem") ?? _system;
        if (name is null || system is null || _soldBodies.Contains(name)) return;

        var star = Str(e, "StarType");
        var planet = Str(e, "PlanetClass");
        if (star is null && planet is null) return; // belt clusters and rings

        var body = new Body(
            system,
            star is not null,
            star ?? planet!,
            Double(e, star is not null ? "StellarMass" : "MassEM") ?? 0,
            Str(e, "TerraformState") is "Terraformable" or "Terraforming" or "Terraformed",
            Bool(e, "WasDiscovered") ?? true,
            Bool(e, "WasMapped") ?? true);

        if (!_bodies.TryGetValue(system, out var inSystem))
            _bodies[system] = inSystem = new Dictionary<string, Body>(StringComparer.OrdinalIgnoreCase);
        // A detailed scan replaces an earlier one; WasDiscovered stays as it was at the first scan.
        if (inSystem.TryGetValue(name, out var earlier))
            body = body with { WasDiscovered = earlier.WasDiscovered, WasMapped = earlier.WasMapped };
        inSystem[name] = body;
    }

    private void Sold(string system)
    {
        _fullScans.Remove(system);
        if (!_bodies.Remove(system, out var bodies)) return;
        foreach (var name in bodies.Keys)
        {
            _soldBodies.Add(name);
            _mapped.Remove(name);
        }
    }

    private CommanderStatus Build()
    {
        long carto = 0;
        int count = 0, firstDiscovered = 0, firstMapped = 0;
        foreach (var (_, bodies) in _bodies)
            foreach (var (name, b) in bodies)
            {
                count++;
                if (!b.WasDiscovered) firstDiscovered++;
                if (b.IsStar)
                {
                    carto += ExplorationValue.Star(b.Type, b.Mass, !b.WasDiscovered);
                }
                else
                {
                    var mapped = _mapped.TryGetValue(name, out var m);
                    // A Scan written after your own mapping already says WasMapped; nobody maps an undiscovered body first.
                    var firstMap = !b.WasMapped || !b.WasDiscovered;
                    if (mapped && firstMap) firstMapped++;
                    carto += ExplorationValue.Planet(b.Type, b.Terraformable, b.Mass, !b.WasDiscovered,
                        mapped, firstMap, m?.Efficient == true);
                }
            }

        foreach (var (system, n) in _fullScans)
            if (_bodies.ContainsKey(system)) carto += 1000L * n;

        return new CommanderStatus(_commander, _credits, _system, _ship,
            carto, count, _bodies.Count, firstDiscovered, firstMapped,
            _samples.Sum(s => s.Value), _samples.Count, _samples.Count(s => s.FirstFootfall), _mainMenu, _shipId);
    }

    private void Add(long? amount)
    {
        if (amount is { } a && _credits is { } c) _credits = c + a;
    }

    private void Sub(long? amount)
    {
        if (amount is { } a && _credits is { } c) _credits = c - a;
    }

    private static string? Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? Long(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.TryGetInt64(out var l) ? l : (long)v.GetDouble()
            : null;

    private static double? Double(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static bool? Bool(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
}
