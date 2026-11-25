using System.Text.Json;

namespace EdVektor.Journal;

/// <summary>What a sale was for.</summary>
public enum SaleKind { Cartographics, Exobiology }

/// <summary>One line of a sale: a system's data, or a species.</summary>
/// <param name="Name">The system's or the species' name.</param>
/// <param name="Count">Bodies sold in the system (0 for a species or when the journal does not say).</param>
/// <param name="Value">What it paid before the bonus (0 when the journal only gives the sale's total).</param>
/// <param name="Bonus">First discovery or first footfall bonus.</param>
public sealed record SaleItem(string Name, int Count, long Value, long Bonus);

/// <summary>One sale to Universal Cartographics or Vista Genomics.</summary>
public sealed record Sale(
    DateTimeOffset Timestamp,
    SaleKind Kind,
    string? Station,
    string? System,
    long BaseValue,
    long Bonus,
    long Total,
    IReadOnlyList<SaleItem> Items);

/// <summary>You died. What was lost with you is worked out from the exploration and exobiology history.</summary>
/// <param name="Killers">Who killed you, as the journal names them (empty for a crash or the environment).</param>
/// <param name="RebuyCost">What the insurance cost (from Resurrect), null until you came back.</param>
public sealed record Death(
    DateTimeOffset Timestamp,
    string? System,
    string? Body,
    string? Ship,
    IReadOnlyList<string> Killers,
    long? RebuyCost);

/// <summary>You set foot on a body (Disembark on a planet).</summary>
public sealed record Footfall(DateTimeOffset Timestamp, long SystemAddress, int BodyId, string Body);

/// <summary>
/// Follows what Commander › Discoveries needs beyond the scans themselves: every sale of exploration and exobiology
/// data (with the station), every death, and every time you stepped out on a planet (for first footfalls).
/// Fed the whole history, oldest first, then live.
/// </summary>
/// <remarks>Not thread-safe.</remarks>
public sealed class DiscoveryLog
{
    /// <summary>The events it reads.</summary>
    public static readonly HashSet<string> Events = new(StringComparer.Ordinal)
    {
        "LoadGame", "Loadout", "Location", "FSDJump", "CarrierJump", "ApproachBody", "LeaveBody", "Touchdown",
        "Docked", "Undocked", "Disembark",
        "SellExplorationData", "MultiSellExplorationData", "SellOrganicData", "Died", "Resurrect",
    };

    private string? _system;
    private string? _body;
    private string? _station;
    private string? _stationSystem;
    private string? _ship;
    private readonly HashSet<(long, int)> _footfallSeen = [];

    /// <summary>Every sale, oldest first.</summary>
    public List<Sale> Sales { get; } = [];

    /// <summary>Every death, oldest first.</summary>
    public List<Death> Deaths { get; } = [];

    /// <summary>The first time you stepped out on each body, oldest first.</summary>
    public List<Footfall> Footfalls { get; } = [];

    public bool Observe(string eventName, DateTimeOffset timestamp, JsonElement e)
    {
        switch (eventName)
        {
            case "LoadGame":
                _ship = Str(e, "ShipName") is { Length: > 0 } n ? n : Str(e, "Ship_Localised") ?? Str(e, "Ship") ?? _ship;
                return false;
            case "Loadout":
                _ship = Str(e, "ShipName") is { Length: > 0 } m ? m : Str(e, "Ship") ?? _ship;
                return false;
            case "Location" or "FSDJump" or "CarrierJump":
                _system = Str(e, "StarSystem") ?? _system;
                _body = Str(e, "BodyType") is "Planet" ? Str(e, "Body") : null;
                if (eventName == "Location" && Bool(e, "Docked") == true)
                {
                    _station = Str(e, "StationName");
                    _stationSystem = _system;
                }
                else if (eventName == "FSDJump") _station = null;
                return false;
            case "ApproachBody" or "Touchdown":
                _body = Str(e, "Body") ?? _body;
                return false;
            case "LeaveBody":
                _body = null;
                return false;
            case "Docked":
                _station = Str(e, "StationName");
                _stationSystem = Str(e, "StarSystem") ?? _system;
                return false;
            case "Undocked":
                _station = null;
                return false;

            case "Disembark":
            {
                if (Bool(e, "OnPlanet") != true || Bool(e, "OnStation") == true) return false;
                if (Long(e, "SystemAddress") is not { } sa || Long(e, "BodyID") is not { } id) return false;
                if (!_footfallSeen.Add((sa, (int)id))) return false;
                Footfalls.Add(new Footfall(timestamp, sa, (int)id, Str(e, "Body") ?? ""));
                return true;
            }

            case "SellExplorationData":
            {
                var items = new List<SaleItem>();
                if (e.TryGetProperty("Systems", out var systems) && systems.ValueKind == JsonValueKind.Array)
                    foreach (var s in systems.EnumerateArray())
                        if (s.ValueKind == JsonValueKind.String) items.Add(new SaleItem(s.GetString()!, 0, 0, 0));
                AddSale(timestamp, SaleKind.Cartographics, e, items);
                return true;
            }
            case "MultiSellExplorationData":
            {
                var items = new List<SaleItem>();
                if (e.TryGetProperty("Discovered", out var found) && found.ValueKind == JsonValueKind.Array)
                    foreach (var d in found.EnumerateArray())
                        if (d.ValueKind == JsonValueKind.Object && Str(d, "SystemName") is { } name)
                            items.Add(new SaleItem(name, (int)(Long(d, "NumBodies") ?? 0), 0, 0));
                AddSale(timestamp, SaleKind.Cartographics, e, items);
                return true;
            }
            case "SellOrganicData":
            {
                var items = new List<SaleItem>();
                if (e.TryGetProperty("BioData", out var bio) && bio.ValueKind == JsonValueKind.Array)
                    foreach (var b in bio.EnumerateArray())
                        if (b.ValueKind == JsonValueKind.Object)
                            items.Add(new SaleItem(Str(b, "Variant_Localised") ?? Str(b, "Species_Localised") ?? Str(b, "Species") ?? "?",
                                0, Long(b, "Value") ?? 0, Long(b, "Bonus") ?? 0));
                var value = items.Sum(i => i.Value);
                var bonus = items.Sum(i => i.Bonus);
                Sales.Add(new Sale(timestamp, SaleKind.Exobiology, _station, _stationSystem ?? _system, value, bonus, value + bonus, items));
                return true;
            }

            case "Died":
            {
                var killers = new List<string>();
                if ((Str(e, "KillerName_Localised") ?? Str(e, "KillerName")) is { Length: > 0 } killer) killers.Add(killer);
                if (e.TryGetProperty("Killers", out var many) && many.ValueKind == JsonValueKind.Array)
                    foreach (var k in many.EnumerateArray())
                        if (k.ValueKind == JsonValueKind.Object && Str(k, "Name") is { Length: > 0 } name) killers.Add(name);
                Deaths.Add(new Death(timestamp, _system, _body, _ship, killers, null));
                return true;
            }
            case "Resurrect":
            {
                if (Deaths.Count == 0 || Deaths[^1].RebuyCost is not null) return false;
                Deaths[^1] = Deaths[^1] with { RebuyCost = Long(e, "Cost") ?? 0 };
                return true;
            }
        }
        return false;
    }

    private void AddSale(DateTimeOffset timestamp, SaleKind kind, JsonElement e, List<SaleItem> items)
    {
        var value = Long(e, "BaseValue") ?? 0;
        var bonus = Long(e, "Bonus") ?? 0;
        var total = Long(e, "TotalEarnings") ?? value + bonus;
        Sales.Add(new Sale(timestamp, kind, _station, _stationSystem ?? _system, value, bonus, total, items));
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;

    private static bool? Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
}
