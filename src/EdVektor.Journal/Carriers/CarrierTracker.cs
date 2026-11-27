using System.Globalization;
using System.Text.Json;

namespace EdVektor.Journal.Carriers;

/// <summary>Which of your carriers something is about.</summary>
public enum CarrierKind
{
    /// <summary>Your own fleet carrier (CarrierType "FleetCarrier").</summary>
    Personal,
    /// <summary>Your squadron's carrier (CarrierType "SquadronCarrier", since the Vanguards update in 2025).</summary>
    Squadron,
}

/// <summary>
/// Fleet carrier jump timings that the journal does not carry. The countdown itself comes from the journal
/// (CarrierJumpRequest's DepartureTime, which already holds any wait for busy servers); these fill in the rest.
/// </summary>
public static class CarrierTiming
{
    /// <summary>After a jump the carrier cannot jump again for about 5 minutes (Frontier's notes for update 1.43, June 2020).</summary>
    public static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(5);

    /// <summary>The usual countdown from request to departure (same notes). Busy servers make it longer, so it is a minimum.</summary>
    public static readonly TimeSpan Prepare = TimeSpan.FromMinutes(15);

    /// <summary>Pads close and services stop about 3 min 20 s before departure (community wiki, not Frontier).</summary>
    public static readonly TimeSpan Lockdown = TimeSpan.FromSeconds(200);

    /// <summary>The owner can cancel a jump until about 10 minutes before departure (community wiki).</summary>
    public static readonly TimeSpan CancelCutoff = TimeSpan.FromMinutes(10);

    /// <summary>A personal carrier's tritium tank holds 1,000 t.</summary>
    public const int TankSize = 1000;
}

/// <summary>What the carrier's jump drive is doing.</summary>
public enum CarrierPhase
{
    /// <summary>A jump is scheduled and counting down.</summary>
    Countdown,
    /// <summary>The last minutes before departure: pads closed, services stopped.</summary>
    Lockdown,
    /// <summary>Just jumped; it cannot jump again yet.</summary>
    Cooldown,
}

/// <summary>The jump countdown or cooldown running at a moment.</summary>
/// <param name="System">Countdown: where it is going. Cooldown: where it arrived.</param>
/// <param name="Ends">Countdown: the departure (null when the journal left it out). Cooldown: when it can jump again.</param>
/// <param name="Started">When the countdown or cooldown began (for a progress bar).</param>
/// <param name="Estimated">Cooldown counted from the departure: the journal did not see the arrival (you were not aboard).</param>
public sealed record CarrierTimer(CarrierPhase Phase, string System, string? Body, DateTimeOffset? Ends, DateTimeOffset Started, bool Estimated)
{
    /// <summary>Time left; null when the departure time is unknown.</summary>
    public TimeSpan? Left(DateTimeOffset now) => Ends is { } e ? (e - now) < TimeSpan.Zero ? TimeSpan.Zero : e - now : null;

    /// <summary>0 to 1: how far the countdown or cooldown has come.</summary>
    public double Progress(DateTimeOffset now)
    {
        if (Ends is not { } e) return 0;
        var total = (e - Started).TotalSeconds;
        return total <= 0 ? 1 : Math.Clamp((now - Started).TotalSeconds / total, 0, 1);
    }
}

/// <summary>A jump that is scheduled.</summary>
public sealed record PendingCarrierJump(string System, long SystemAddress, string? Body, DateTimeOffset? Departure, DateTimeOffset Requested);

/// <summary>The jump the carrier made last, kept for the cooldown after it.</summary>
/// <param name="Arrived">When the journal saw it arrive; null when only the departure is known.</param>
public sealed record LastCarrierJump(string System, string? Body, DateTimeOffset? Arrived, DateTimeOffset? Departed);

/// <summary>One jump in the carrier's history.</summary>
/// <param name="From">Where it jumped from, when known.</param>
public sealed record CarrierJumpRecord(DateTimeOffset Time, string System, string? Body, string? From);

/// <summary>A buy or sell order on the carrier's market.</summary>
/// <param name="Commodity">Journal symbol, e.g. "tritium".</param>
/// <param name="Name">The game's name, e.g. "Tritium".</param>
/// <param name="Buying">Units the carrier wants to buy (a purchase order), else null.</param>
/// <param name="Selling">Units the carrier offers (a sale order), else null.</param>
public sealed record CarrierOrder(string Commodity, string Name, int? Buying, int? Selling, long? Price, bool BlackMarket, DateTimeOffset Set);

/// <summary>How the carrier's 25,000 t are used (from carrier management).</summary>
public sealed record CarrierSpace(int Total, int Crew, int Cargo, int CargoReserved, int ShipPacks, int ModulePacks, int Free)
{
    public static readonly CarrierSpace Empty = new(0, 0, 0, 0, 0, 0, 0);
    public int Used => Total - Free;
}

/// <summary>The carrier's bank and the tariffs it charges.</summary>
/// <param name="Balance">Credits in the carrier's bank.</param>
/// <param name="Reserve">Set aside for upkeep.</param>
/// <param name="Available">What can be withdrawn or spent.</param>
/// <param name="Tariffs">Tariff in percent per service, e.g. "refuel" → 10. "general" is the market tariff.</param>
public sealed record CarrierBank(long Balance, long Reserve, long Available, int? ReservePercent, IReadOnlyDictionary<string, int> Tariffs)
{
    public static readonly CarrierBank Empty = new(0, 0, 0, null, new Dictionary<string, int>());
}

/// <summary>One crew role (a service) aboard.</summary>
/// <param name="Role">Journal name, e.g. "Refuel", "VistaGenomics".</param>
/// <param name="Activated">The service is installed.</param>
/// <param name="Suspended">Installed but paused by the owner.</param>
public sealed record CarrierCrewRole(string Role, bool Activated, bool Suspended, string? CrewName)
{
    /// <summary>The service's name as players know it.</summary>
    public string Name => CarrierNames.Service(Role);
}

/// <summary>A ship or module pack installed on the carrier.</summary>
public sealed record CarrierPack(bool IsShipPack, string Theme, int Tier);

/// <summary>A scheduled decommission (CarrierDecommission).</summary>
public sealed record CarrierDecommission(DateTimeOffset Requested, DateTimeOffset ScrapTime, long Refund);

/// <summary>What happened to the carrier, for its log.</summary>
public enum CarrierLogKind { Bought, Jump, JumpCancelled, Bank, Tritium, Service, Docking, Pack, Order, Name, Decommission }

/// <summary>One line in the carrier's log.</summary>
/// <param name="Credits">Money in (positive) or out (negative) of the carrier's bank, when the line is about money.</param>
public sealed record CarrierLogEntry(DateTimeOffset Time, CarrierLogKind Kind, string Text, long? Credits);

/// <summary>One fleet carrier as far as the journal has told: your own or your squadron's.</summary>
public sealed class FleetCarrier(CarrierKind kind, long id)
{
    public CarrierKind Kind { get; } = kind;

    /// <summary>The carrier's id (also its market id).</summary>
    public long Id { get; } = id;

    public string Callsign { get; internal set; } = "";
    public string Name { get; internal set; } = "";

    /// <summary>Its name, else its callsign, else what it is.</summary>
    public string Title => Name.Length > 0 ? Name : Callsign.Length > 0 ? Callsign : Kind == CarrierKind.Squadron ? "Squadron carrier" : "Fleet carrier";

    /// <summary>Tritium in the tank, in tonnes.</summary>
    public int Fuel { get; internal set; }
    public double JumpRange { get; internal set; }
    public double JumpRangeMax { get; internal set; }

    /// <summary>"all", "squadron", "friends", "squadronfriends", "none".</summary>
    public string DockingAccess { get; internal set; } = "";
    public bool AllowNotorious { get; internal set; }

    public CarrierSpace Space { get; internal set; } = CarrierSpace.Empty;
    public CarrierBank Bank { get; internal set; } = CarrierBank.Empty;
    public IReadOnlyList<CarrierCrewRole> Services { get; internal set; } = [];
    public IReadOnlyList<CarrierPack> Packs { get; internal set; } = [];

    /// <summary>The last CarrierStats said a decommission is pending.</summary>
    public bool PendingDecommission { get; internal set; }
    public CarrierDecommission? Decommission { get; internal set; }

    public string? System { get; internal set; }
    public long? SystemAddress { get; internal set; }
    public string? Body { get; internal set; }

    public PendingCarrierJump? PendingJump { get; internal set; }
    public LastCarrierJump? LastJump { get; internal set; }

    internal readonly List<CarrierJumpRecord> JumpList = [];
    internal readonly Dictionary<string, CarrierOrder> OrderMap = new(StringComparer.OrdinalIgnoreCase);
    internal readonly List<CarrierLogEntry> LogList = [];

    /// <summary>Jumps, oldest first.</summary>
    public IReadOnlyList<CarrierJumpRecord> Jumps => JumpList;

    /// <summary>Market orders, by commodity name.</summary>
    public IReadOnlyList<CarrierOrder> Orders => [.. OrderMap.Values.OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase)];

    /// <summary>The carrier's log, oldest first.</summary>
    public IReadOnlyList<CarrierLogEntry> Log => LogList;

    /// <summary>When carrier management (CarrierStats) last told everything; null when never.</summary>
    public DateTimeOffset? StatsUpdated { get; internal set; }

    /// <summary>When the journal last said anything about it.</summary>
    public DateTimeOffset Updated { get; internal set; }

    /// <summary>Scrapped: the decommission's scrap time has passed.</summary>
    public bool IsDecommissioned(DateTimeOffset now) => Decommission is { } d && now >= d.ScrapTime;

    /// <summary>The jump countdown or cooldown running at <paramref name="now"/>; null when the carrier is free to jump.</summary>
    public CarrierTimer? Timer(DateTimeOffset now)
    {
        if (PendingJump is { } p)
        {
            if (p.Departure is { } d && now >= d)
            {
                var ready = d + CarrierTiming.Cooldown;
                return now < ready ? new CarrierTimer(CarrierPhase.Cooldown, p.System, p.Body, ready, d, true) : null;
            }
            var phase = p.Departure is { } dep && dep - now <= CarrierTiming.Lockdown ? CarrierPhase.Lockdown : CarrierPhase.Countdown;
            return new CarrierTimer(phase, p.System, p.Body, p.Departure, p.Requested, false);
        }
        if (LastJump is not { } j || (j.Arrived ?? j.Departed) is not { } from) return null;
        var end = from + CarrierTiming.Cooldown;
        return now < end ? new CarrierTimer(CarrierPhase.Cooldown, j.System, j.Body, end, from, j.Arrived is null) : null;
    }

    /// <summary>
    /// A rough time until <paramref name="jumps"/> more jumps have arrived: whatever countdown or cooldown runs now (a
    /// running countdown is the first of them), then the usual 15-minute countdown for each jump and a 5-minute cooldown
    /// between them. Busy servers add time, so it is a minimum.
    /// </summary>
    public TimeSpan RouteEstimate(DateTimeOffset now, int jumps)
    {
        if (jumps <= 0) return TimeSpan.Zero;
        TimeSpan Rest(int legs) => CarrierTiming.Prepare * legs + CarrierTiming.Cooldown * Math.Max(0, legs - 1);
        var t = Timer(now);
        return t switch
        {
            { Phase: CarrierPhase.Countdown or CarrierPhase.Lockdown, Ends: not null } =>
                t.Left(now)!.Value + (CarrierTiming.Cooldown + CarrierTiming.Prepare) * (jumps - 1),
            { Phase: CarrierPhase.Cooldown } => t.Left(now)!.Value + Rest(jumps),
            _ => Rest(jumps),
        };
    }

    /// <summary>A jump that departed long enough ago must have arrived, even if you were not aboard to see it.</summary>
    internal void Settle(DateTimeOffset now)
    {
        if (PendingJump is not { Departure: { } d } p || now <= d + CarrierTiming.Cooldown) return;
        PendingJump = null;
        Arrive(p.System, p.SystemAddress, p.Body, null, d);
    }

    internal void Arrive(string system, long? address, string? body, DateTimeOffset? arrived, DateTimeOffset? departed)
    {
        var from = System;
        System = system;
        SystemAddress = address ?? SystemAddress;
        Body = body;
        var time = arrived ?? departed ?? Updated;
        JumpList.Add(new CarrierJumpRecord(time, system, body, from));
        LastJump = new LastCarrierJump(system, body, arrived, departed);
        LogList.Add(new CarrierLogEntry(time, CarrierLogKind.Jump, $"Jumped to {system}" + (from is { Length: > 0 } ? $" from {from}" : ""), null));
    }
}

/// <summary>
/// Follows your fleet carrier, and your squadron's, from the journal: where it is, its jump countdown and cooldown,
/// tritium, bank, capacity, services, market orders, and what you did with it. Carrier management (CarrierStats)
/// tells everything at once; the other Carrier* events change one thing each. Events about carriers that are not yours
/// (another commander's CarrierJumpRequest never reaches your journal, but a CarrierJump while docked on a stranger's
/// carrier does) are ignored.
/// </summary>
public sealed class CarrierTracker
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static readonly IReadOnlySet<string> Events = new HashSet<string>(StringComparer.Ordinal)
    {
        "CarrierStats", "CarrierBuy", "CarrierFinance", "CarrierBankTransfer", "CarrierDepositFuel", "CarrierJumpRequest",
        "CarrierJumpCancelled", "CarrierJump", "CarrierLocation", "CarrierCrewServices", "CarrierDockingPermission",
        "CarrierTradeOrder", "CarrierNameChange", "CarrierDecommission", "CarrierCancelDecommission", "CarrierShipPack",
        "CarrierModulePack", "Docked", "Location",
    };

    private FleetCarrier? _personal;
    private FleetCarrier? _squadron;

    /// <summary>Your own carrier (it may have been decommissioned since: see <see cref="FleetCarrier.IsDecommissioned"/>).</summary>
    public FleetCarrier? Personal => _personal;

    /// <summary>Your squadron's carrier.</summary>
    public FleetCarrier? Squadron => _squadron;

    public FleetCarrier? Of(CarrierKind kind) => kind == CarrierKind.Squadron ? _squadron : _personal;

    /// <summary>The carriers you have at <paramref name="now"/> (a scrapped one is left out), your own first.</summary>
    public IReadOnlyList<FleetCarrier> Active(DateTimeOffset now) =>
        [.. new[] { _personal, _squadron }.Where(c => c is not null && !c.IsDecommissioned(now)).Select(c => c!)];

    /// <summary>Things worth telling right away (a jump scheduled, arrived, cancelled), taken by <see cref="TakeNotices"/>.</summary>
    private readonly List<CarrierLogEntry> _notices = [];

    /// <summary>Takes one journal event; true when it changed something.</summary>
    public bool Observe(string eventName, DateTimeOffset ts, JsonElement e)
    {
        _personal?.Settle(ts);
        _squadron?.Settle(ts);
        switch (eventName)
        {
            case "Docked" or "Location" or "CarrierJump":
                return OnPlace(eventName, ts, e);
        }

        if (Long(e, "CarrierID") is not { } id) return false;
        var kind = KindOf(Str(e, "CarrierType"), id);
        if (kind is null) return false;

        switch (eventName)
        {
            case "CarrierStats":
            {
                var c = Take(kind.Value, id, fresh: true);
                c.Callsign = Str(e, "Callsign") ?? c.Callsign;
                c.Name = Str(e, "Name") ?? c.Name;
                c.Fuel = (int)(Long(e, "FuelLevel") ?? c.Fuel);
                c.JumpRange = Dbl(e, "JumpRangeCurr") ?? c.JumpRange;
                c.JumpRangeMax = Dbl(e, "JumpRangeMax") ?? c.JumpRangeMax;
                c.DockingAccess = Str(e, "DockingAccess") ?? c.DockingAccess;
                c.AllowNotorious = Bool(e, "AllowNotorious");
                c.PendingDecommission = Bool(e, "PendingDecommission");
                if (!c.PendingDecommission) c.Decommission = null;
                if (e.TryGetProperty("SpaceUsage", out var s) && s.ValueKind == JsonValueKind.Object)
                    c.Space = new CarrierSpace(Int(s, "TotalCapacity"), Int(s, "Crew"), Int(s, "Cargo"), Int(s, "CargoSpaceReserved"),
                        Int(s, "ShipPacks"), Int(s, "ModulePacks"), Int(s, "FreeSpace"));
                if (e.TryGetProperty("Finance", out var f) && f.ValueKind == JsonValueKind.Object) c.Bank = Bank(f, c.Bank);
                if (e.TryGetProperty("Crew", out var crew) && crew.ValueKind == JsonValueKind.Array)
                    c.Services = [.. crew.EnumerateArray().Select(m => new CarrierCrewRole(Str(m, "CrewRole") ?? "",
                        Bool(m, "Activated"), Bool(m, "Activated") && m.TryGetProperty("Enabled", out var en) && en.ValueKind == JsonValueKind.False,
                        Str(m, "CrewName"))).Where(m => m.Role.Length > 0)];
                c.Packs = [.. Packs(e, "ShipPacks", true).Concat(Packs(e, "ModulePacks", false))];
                c.StatsUpdated = ts;
                c.Updated = ts;
                return true;
            }
            case "CarrierBuy":
            {
                var c = New(kind.Value, id);
                c.Callsign = Str(e, "Callsign") ?? "";
                c.System = Str(e, "Location");
                c.SystemAddress = Long(e, "SystemAddress");
                c.Updated = ts;
                var price = Long(e, "Price");
                Log(c, ts, CarrierLogKind.Bought, $"Bought at {c.System ?? "a shipyard"}" + (c.Callsign.Length > 0 ? $" · callsign {c.Callsign}" : ""),
                    price is { } p ? -p : null);
                return true;
            }
        }

        var carrier = Mine(kind.Value, id);
        if (carrier is null) return false;
        carrier.Updated = ts;
        switch (eventName)
        {
            case "CarrierFinance":
                carrier.Bank = Bank(e, carrier.Bank);
                return true;
            case "CarrierBankTransfer":
            {
                var deposit = Long(e, "Deposit") ?? 0;
                var withdraw = Long(e, "Withdraw") ?? 0;
                if (Long(e, "CarrierBalance") is { } bal)
                    carrier.Bank = carrier.Bank with { Balance = bal, Available = Math.Max(0, carrier.Bank.Available + deposit - withdraw) };
                if (deposit > 0) Log(carrier, ts, CarrierLogKind.Bank, $"Deposited {Cr(deposit)}", deposit);
                if (withdraw > 0) Log(carrier, ts, CarrierLogKind.Bank, $"Withdrew {Cr(withdraw)}", -withdraw);
                return true;
            }
            case "CarrierDepositFuel":
            {
                var amount = (int)(Long(e, "Amount") ?? 0);
                carrier.Fuel = (int)(Long(e, "Total") ?? carrier.Fuel + amount);
                Log(carrier, ts, CarrierLogKind.Tritium, $"Donated {amount:#,0} t tritium · {carrier.Fuel:#,0} t in the tank", null);
                return true;
            }
            case "CarrierJumpRequest":
            {
                var system = Str(e, "SystemName") ?? "";
                var body = Str(e, "Body");
                DateTimeOffset? departs = DateTimeOffset.TryParse(Str(e, "DepartureTime"), Inv, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
                carrier.PendingJump = new PendingCarrierJump(system, Long(e, "SystemAddress") ?? 0, Body(body, system), departs, ts);
                Log(carrier, ts, CarrierLogKind.Jump, $"Jump to {system} scheduled" + (departs is { } dd && dd > ts ? $" · departs in {(int)Math.Round((dd - ts).TotalMinutes)} min" : ""), null, notice: true);
                return true;
            }
            case "CarrierJumpCancelled":
                if (carrier.PendingJump is not { } p) return false;
                carrier.PendingJump = null;
                Log(carrier, ts, CarrierLogKind.JumpCancelled, $"Jump to {p.System} cancelled", null, notice: true);
                return true;
            case "CarrierLocation":
            {
                var system = Str(e, "StarSystem");
                var address = Long(e, "SystemAddress");
                if (carrier.PendingJump is { } pj && address is { } a && a == pj.SystemAddress)
                {
                    carrier.PendingJump = null;
                    carrier.Arrive(pj.System, a, pj.Body, ts, pj.Departure);
                    _notices.Add(carrier.LogList[^1]);
                    return true;
                }
                if (system is null) return false;
                if (carrier.SystemAddress is { } was && address is { } now && was != now)
                {
                    carrier.Arrive(system, address, null, ts, null);
                    return true;
                }
                carrier.System = system;
                carrier.SystemAddress = address ?? carrier.SystemAddress;
                return true;
            }
            case "CarrierCrewServices":
            {
                var role = Str(e, "CrewRole") ?? "";
                var op = Str(e, "Operation") ?? "";
                var crewName = Str(e, "CrewName");
                var list = carrier.Services.ToList();
                var i = list.FindIndex(s => string.Equals(s.Role, role, StringComparison.OrdinalIgnoreCase));
                var old = i >= 0 ? list[i] : new CarrierCrewRole(role, false, false, null);
                var updated = op.ToLowerInvariant() switch
                {
                    "activate" => old with { Activated = true, Suspended = false },
                    "deactivate" => old with { Activated = false, Suspended = false },
                    "pause" => old with { Suspended = true },
                    "resume" => old with { Suspended = false },
                    _ => old,
                };
                if (crewName is not null) updated = updated with { CrewName = crewName };
                if (i >= 0) list[i] = updated; else list.Add(updated);
                carrier.Services = list;
                var verb = op.ToLowerInvariant() switch
                {
                    "activate" => "installed",
                    "deactivate" => "removed",
                    "pause" => "suspended",
                    "resume" => "resumed",
                    "replace" => "crew replaced",
                    _ => op.ToLowerInvariant(),
                };
                Log(carrier, ts, CarrierLogKind.Service, $"{updated.Name} {verb}" + (crewName is { Length: > 0 } ? $" · {crewName}" : ""), null);
                return true;
            }
            case "CarrierDockingPermission":
                carrier.DockingAccess = Str(e, "DockingAccess") ?? carrier.DockingAccess;
                carrier.AllowNotorious = Bool(e, "AllowNotorious");
                Log(carrier, ts, CarrierLogKind.Docking, $"Docking: {CarrierNames.Docking(carrier.DockingAccess)}" +
                    (carrier.AllowNotorious ? " · notorious commanders allowed" : ""), null);
                return true;
            case "CarrierTradeOrder":
            {
                var symbol = Str(e, "Commodity") ?? "";
                var name = Str(e, "Commodity_Localised") ?? CarrierNames.Commodity(symbol);
                if (Bool(e, "CancelTrade"))
                {
                    carrier.OrderMap.Remove(symbol);
                    Log(carrier, ts, CarrierLogKind.Order, $"Order for {name} cancelled", null);
                    return true;
                }
                var buy = Long(e, "PurchaseOrder") is { } b ? (int?)b : null;
                var sell = Long(e, "SaleOrder") is { } s ? (int?)s : null;
                var price = Long(e, "Price");
                carrier.OrderMap[symbol] = new CarrierOrder(symbol, name, buy, sell, price, Bool(e, "BlackMarket"), ts);
                var what = buy is { } bb ? $"Buying {bb:#,0} t {name}" : sell is { } ss ? $"Selling {ss:#,0} t {name}" : $"Order for {name}";
                Log(carrier, ts, CarrierLogKind.Order, what + (price is { } pp ? $" at {pp:#,0} CR" : ""), null);
                return true;
            }
            case "CarrierNameChange":
                carrier.Name = Str(e, "Name") ?? carrier.Name;
                carrier.Callsign = Str(e, "Callsign") ?? carrier.Callsign;
                Log(carrier, ts, CarrierLogKind.Name, $"Renamed to {carrier.Name}", null);
                return true;
            case "CarrierDecommission":
            {
                var scrap = Long(e, "ScrapTime") is { } t ? DateTimeOffset.FromUnixTimeSeconds(t) : ts.AddDays(7);
                var refund = Long(e, "ScrapRefund") ?? 0;
                carrier.PendingDecommission = true;
                carrier.Decommission = new CarrierDecommission(ts, scrap, refund);
                Log(carrier, ts, CarrierLogKind.Decommission, $"Decommission requested · scrapped in {Math.Max(0, (int)Math.Round((scrap - ts).TotalDays))} days, refund {Cr(refund)}", null);
                return true;
            }
            case "CarrierCancelDecommission":
                carrier.PendingDecommission = false;
                carrier.Decommission = null;
                Log(carrier, ts, CarrierLogKind.Decommission, "Decommission cancelled", null);
                return true;
            case "CarrierShipPack" or "CarrierModulePack":
            {
                var ship = eventName == "CarrierShipPack";
                var theme = Str(e, "PackTheme") ?? "";
                var tier = Int(e, "PackTier");
                var op = (Str(e, "Operation") ?? "").ToLowerInvariant();
                var packs = carrier.Packs.Where(p => !(p.IsShipPack == ship && p.Theme == theme)).ToList();
                if (op is "buypack") packs.Add(new CarrierPack(ship, theme, tier));
                else if (op is "restockpack") packs.Add(new CarrierPack(ship, theme, tier));
                carrier.Packs = packs;
                var cost = Long(e, "Cost");
                var refund = Long(e, "Refund");
                var verb = op switch { "buypack" => "bought", "sellpack" => "sold", "restockpack" => "restocked", _ => op };
                Log(carrier, ts, CarrierLogKind.Pack, $"{(ship ? "Shipyard" : "Outfitting")} pack {CarrierNames.Split(theme)} (tier {tier}) {verb}",
                    cost is { } c ? -c : refund);
                return true;
            }
        }
        return false;
    }

    /// <summary>Jumps scheduled, cancelled or arrived since the last call (for alerts and the log).</summary>
    public IReadOnlyList<CarrierLogEntry> TakeNotices()
    {
        var list = _notices.ToList();
        _notices.Clear();
        return list;
    }

    /// <summary>Settles jumps that must have arrived by <paramref name="now"/> (the clock moves on without the journal).</summary>
    public void Tick(DateTimeOffset now)
    {
        _personal?.Settle(now);
        _squadron?.Settle(now);
    }

    // ---- Where carriers are ----------------------------------------------------------------------

    private bool OnPlace(string eventName, DateTimeOffset ts, JsonElement e)
    {
        if (Long(e, "MarketID") is not { } market) return false;
        var c = _personal?.Id == market ? _personal : _squadron?.Id == market ? _squadron : null;
        if (c is null || Str(e, "StarSystem") is not { } system) return false;
        if (eventName == "Location" && !Bool(e, "Docked")) return false;
        var address = Long(e, "SystemAddress");
        c.Updated = ts;
        if (eventName == "CarrierJump")
        {
            // You were docked aboard as it jumped: the arrival is known to the second.
            var departed = c.PendingJump?.Departure;
            c.PendingJump = null;
            c.Arrive(system, address, Body(Str(e, "Body"), system), ts, departed);
            _notices.Add(c.LogList[^1]);
            return true;
        }
        if (c.SystemAddress is { } was && address is { } now && was != now)
        {
            if (c.PendingJump is { } p && p.SystemAddress == now)
            {
                c.PendingJump = null;
                c.Arrive(p.System, now, p.Body, null, p.Departure);
            }
            else c.Arrive(system, address, null, null, ts);
            return true;
        }
        c.System = system;
        c.SystemAddress = address ?? c.SystemAddress;
        return true;
    }

    // ---- Helpers --------------------------------------------------------------------------------

    /// <summary>
    /// The carrier an event is about, from its CarrierType. Older journals have no type; then only personal carriers
    /// existed, unless the id is the squadron carrier's. Null for a type not known yet.
    /// </summary>
    private CarrierKind? KindOf(string? type, long id) => type switch
    {
        "FleetCarrier" => CarrierKind.Personal,
        "SquadronCarrier" => CarrierKind.Squadron,
        null or "" => _squadron?.Id == id ? CarrierKind.Squadron : CarrierKind.Personal,
        _ => null,
    };

    /// <summary>The carrier of this kind; a different id means a new carrier (the old one was scrapped, or you changed squadron).</summary>
    private FleetCarrier Take(CarrierKind kind, long id, bool fresh)
    {
        var c = Of(kind);
        if (c is not null && (c.Id == id || !fresh)) return c;
        return New(kind, id);
    }

    private FleetCarrier New(CarrierKind kind, long id)
    {
        var c = new FleetCarrier(kind, id);
        if (kind == CarrierKind.Squadron) _squadron = c; else _personal = c;
        return c;
    }

    /// <summary>The carrier of this kind if the id is its; a carrier first seen in a smaller event is taken on too.</summary>
    private FleetCarrier? Mine(CarrierKind kind, long id)
    {
        var c = Of(kind);
        if (c is null) return New(kind, id);
        return c.Id == id ? c : null;
    }

    private void Log(FleetCarrier c, DateTimeOffset ts, CarrierLogKind kind, string text, long? credits, bool notice = false)
    {
        var entry = new CarrierLogEntry(ts, kind, text, credits);
        c.LogList.Add(entry);
        if (notice) _notices.Add(entry);
    }

    private static CarrierBank Bank(JsonElement f, CarrierBank old)
    {
        var tariffs = new Dictionary<string, int>(old.Tariffs, StringComparer.OrdinalIgnoreCase);
        foreach (var p in f.EnumerateObject())
        {
            if (p.Value.ValueKind != JsonValueKind.Number) continue;
            if (p.Name == "TaxRate") tariffs["general"] = (int)Math.Round(p.Value.GetDouble());
            else if (p.Name.StartsWith("TaxRate_", StringComparison.Ordinal)) tariffs[p.Name[8..].ToLowerInvariant()] = (int)Math.Round(p.Value.GetDouble());
        }
        return new CarrierBank(Long(f, "CarrierBalance") ?? old.Balance, Long(f, "ReserveBalance") ?? old.Reserve,
            Long(f, "AvailableBalance") ?? old.Available, Long(f, "ReservePercent") is { } rp ? (int)rp : old.ReservePercent, tariffs);
    }

    private static IEnumerable<CarrierPack> Packs(JsonElement e, string name, bool ship) =>
        e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray().Select(p => new CarrierPack(ship, Str(p, "PackTheme") ?? "", Int(p, "PackTier"))).Where(p => p.Theme.Length > 0).ToList()
            : [];

    /// <summary>The body, unless it is just the system's name (a jump to the system's main star).</summary>
    private static string? Body(string? body, string system) =>
        string.IsNullOrWhiteSpace(body) || string.Equals(body, system, StringComparison.OrdinalIgnoreCase) ? null : body;

    private static string Cr(long v) => v.ToString("#,0", Inv) + " CR";

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? (v.TryGetInt64(out var i) ? i : (long)Math.Round(v.GetDouble()))
            : null;

    private static int Int(JsonElement e, string name) => (int)(Long(e, name) ?? 0);

    private static double? Dbl(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}

/// <summary>Names players know for the journal's carrier words.</summary>
public static class CarrierNames
{
    private static readonly Dictionary<string, string> Services = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Captain"] = "Captain",
        ["CarrierFuel"] = "Tritium depot",
        ["Refuel"] = "Refuel",
        ["Repair"] = "Repair",
        ["Rearm"] = "Rearm",
        ["Commodities"] = "Commodities",
        ["BlackMarket"] = "Secure warehouse",
        ["VoucherRedemption"] = "Redemption office",
        ["Exploration"] = "Universal Cartographics",
        ["Shipyard"] = "Shipyard",
        ["Outfitting"] = "Outfitting",
        ["VistaGenomics"] = "Vista Genomics",
        ["PioneerSupplies"] = "Pioneer Supplies",
        ["Bartender"] = "Bar",
    };

    private static readonly Dictionary<string, string> Tariffs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["general"] = "Market",
        ["refuel"] = "Refuel",
        ["repair"] = "Repair",
        ["rearm"] = "Rearm",
        ["shipyard"] = "Shipyard",
        ["outfitting"] = "Outfitting",
        ["pioneersupplies"] = "Pioneer Supplies",
    };

    /// <summary>"VistaGenomics" → "Vista Genomics", "BlackMarket" → "Secure warehouse".</summary>
    public static string Service(string role) => Services.TryGetValue(role, out var n) ? n : Split(role);

    /// <summary>"refuel" → "Refuel"; "general" → "Market".</summary>
    public static string Tariff(string key) => Tariffs.TryGetValue(key, out var n) ? n : Split(key);

    /// <summary>"squadronfriends" → "Squadron and friends".</summary>
    public static string Docking(string access) => access.ToLowerInvariant() switch
    {
        "all" => "Everyone",
        "none" => "Owner only",
        "friends" => "Friends",
        "squadron" => "Squadron",
        "squadronfriends" => "Squadron and friends",
        "" => "Unknown",
        _ => access,
    };

    /// <summary>"tritium" → "Tritium", "$performanceenhancers_name;" → "Performanceenhancers" (the journal's localised name is used when given).</summary>
    public static string Commodity(string symbol)
    {
        var s = symbol.Trim('$', ';');
        if (s.EndsWith("_name", StringComparison.OrdinalIgnoreCase)) s = s[..^5];
        return s.Length == 0 ? symbol : char.ToUpperInvariant(s[0]) + s[1..];
    }

    /// <summary>"VistaGenomics" → "Vista Genomics", "zorgon_peterson" → "Zorgon Peterson".</summary>
    public static string Split(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (ch == '_') { sb.Append(' '); continue; }
            if (i > 0 && char.IsUpper(ch) && char.IsLower(s[i - 1])) sb.Append(' ');
            sb.Append(sb.Length == 0 || sb[^1] == ' ' ? char.ToUpperInvariant(ch) : ch);
        }
        return sb.ToString();
    }
}
