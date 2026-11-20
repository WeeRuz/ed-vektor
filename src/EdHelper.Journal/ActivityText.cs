using System.Globalization;
using System.Text.Json;

namespace EdHelper.Journal;

/// <summary>
/// One-line, human descriptions of the journal events worth showing in an activity list.
/// Missing fields are left out of the text; a describer never throws on unexpected data.
/// </summary>
public static class ActivityText
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static readonly Dictionary<string, Func<JsonElement, string?>> Describers = new(StringComparer.Ordinal)
    {
        ["LoadGame"] = e => Join(", ",
            "Logged in" + Wrap(" as CMDR ", S(e, "Commander")) + Wrap(" (", S(e, "GameMode"), ")"),
            Name(e, "Ship"),
            Cr(e, "Credits")),
        ["Shutdown"] = _ => "Game closed",
        ["Location"] = e => "In " + S(e, "StarSystem")
            + (B(e, "Docked") ? Wrap(", docked at ", S(e, "StationName")) : Wrap(", near ", S(e, "Body"))),
        ["FSDJump"] = e => $"Jumped{Wrap(" ", Ly(e, "JumpDist"))} to {S(e, "StarSystem")}",
        ["CarrierJump"] = e => $"Carrier jumped to {S(e, "StarSystem")}",
        ["CarrierJumpRequest"] = e => $"Carrier jump requested to {S(e, "SystemName")}" + Wrap(", ", S(e, "Body")),
        ["Docked"] = e => $"Docked at {S(e, "StationName")}" + Wrap(" (", S(e, "StarSystem"), ")"),
        ["Undocked"] = e => $"Undocked from {S(e, "StationName")}",
        ["Touchdown"] = e => "Landed" + Wrap(" on ", S(e, "Body")),
        ["Liftoff"] = e => "Lifted off" + Wrap(" from ", S(e, "Body")),
        ["ApproachBody"] = e => $"Approaching {S(e, "Body")}",
        ["SupercruiseExit"] = e => "Dropped from supercruise" + Wrap(" at ", S(e, "Body")),
        ["FSSDiscoveryScan"] = e => $"Honk: {Count(e, "BodyCount", "body", "bodies")}, {Count(e, "NonBodyCount", "non-body signal", "non-body signals")}",
        ["FSSAllBodiesFound"] = e => $"All {Count(e, "Count", "body", "bodies")} found" + Wrap(" in ", S(e, "SystemName")),
        ["SAAScanComplete"] = e => $"Mapped {S(e, "BodyName")}" + Wrap(", ", N(e, "ProbesUsed"), " probes"),
        ["ScanOrganic"] = e => $"{S(e, "ScanType")} sample: {Name(e, "Species")}",
        ["SellOrganicData"] = e => "Sold exobiology data: " + FormatCr(SumOrganic(e)),
        ["SellExplorationData"] = e => "Sold cartographic data: " + Cr(e, "TotalEarnings"),
        ["MultiSellExplorationData"] = e => "Sold cartographic data: " + Cr(e, "TotalEarnings"),
        ["CodexEntry"] = e => B(e, "IsNewEntry") ? $"New codex entry: {Name(e, "Name")}" : null,
        ["MissionAccepted"] = e => $"Accepted mission: {S(e, "LocalisedName") ?? S(e, "Name")}",
        ["MissionCompleted"] = e => $"Completed mission: {S(e, "LocalisedName") ?? S(e, "Name")}" + Wrap(", ", Cr(e, "Reward")),
        ["MissionFailed"] = e => $"Failed mission: {S(e, "LocalisedName") ?? S(e, "Name")}",
        ["MissionAbandoned"] = e => $"Abandoned mission: {S(e, "LocalisedName") ?? S(e, "Name")}",
        ["MarketBuy"] = e => $"Bought {N(e, "Count")} t {Name(e, "Type")} for {Cr(e, "TotalCost")}",
        ["MarketSell"] = e => $"Sold {N(e, "Count")} t {Name(e, "Type")} for {Cr(e, "TotalSale")}",
        ["Bounty"] = e => "Bounty" + Wrap(" on ", Name(e, "Target")) + Wrap(": ", Cr(e, "TotalReward")),
        ["RedeemVoucher"] = e => $"Redeemed {S(e, "Type")} vouchers: {Cr(e, "Amount")}",
        ["Interdicted"] = e => "Interdicted" + Wrap(" by ", Name(e, "Interdictor")) + (B(e, "Submitted") ? " (submitted)" : ""),
        ["EscapeInterdiction"] = e => "Escaped interdiction" + Wrap(" by ", Name(e, "Interdictor")),
        ["Died"] = e => "Ship destroyed" + Wrap(" by ", Name(e, "KillerName")),
        ["Resurrect"] = e => "Rebought ship" + Wrap(" for ", Cr(e, "Cost")),
        ["ShipyardBuy"] = e => $"Bought a {Name(e, "ShipType")}" + Wrap(" for ", Cr(e, "ShipPrice")),
        ["ShipyardSwap"] = e => $"Switched to {Name(e, "ShipType")}",
        ["EngineerCraft"] = e => $"Engineered {S(e, "Slot")}: {S(e, "BlueprintName")} grade {N(e, "Level")}" + Wrap(" (", S(e, "Engineer"), ")"),
        ["Promotion"] = e => "Promoted: " + string.Join(", ", e.EnumerateObject()
            .Where(p => p.Name is not ("timestamp" or "event")).Select(p => p.Name)),
        ["JetConeBoost"] = _ => "FSD supercharged",
        ["CommitCrime"] = e => $"Crime: {S(e, "CrimeType")}" + Wrap(" against ", Name(e, "Victim")),
    };

    /// <summary>True if <paramref name="eventName"/> appears in the activity list.</summary>
    public static bool Handles(string eventName) => Describers.ContainsKey(eventName);

    /// <summary>A description of the event, or null if it is not an activity event.</summary>
    public static string? Describe(string eventName, JsonElement e)
    {
        if (!Describers.TryGetValue(eventName, out var describe) || e.ValueKind != JsonValueKind.Object) return null;
        try
        {
            var text = describe(e);
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or JsonException)
        {
            return eventName; // shown, even if the game changed the format
        }
    }

    // ---- Field helpers: all tolerate a missing field or the wrong type ----

    private static string? S(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    /// <summary>The "_Localised" text if there is one, else the raw value.</summary>
    private static string? Name(JsonElement e, string key) => S(e, key + "_Localised") ?? S(e, key);

    private static bool B(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;

    private static double? D(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static string? N(JsonElement e, string key) => D(e, key)?.ToString("#,0", Inv);

    private static string Count(JsonElement e, string key, string one, string many) =>
        D(e, key) is { } d ? $"{d.ToString("#,0", Inv)} {(d == 1 ? one : many)}" : many;

    private static string? Ly(JsonElement e, string key) => D(e, key) is { } d ? d.ToString("0.00", Inv) + " ly" : null;

    private static string? Cr(JsonElement e, string key) => D(e, key) is { } d ? FormatCr(d) : null;

    private static string FormatCr(double d) => d.ToString("#,0", Inv) + " Cr";

    private static double SumOrganic(JsonElement e)
    {
        if (!e.TryGetProperty("BioData", out var list) || list.ValueKind != JsonValueKind.Array) return 0;
        return list.EnumerateArray().Sum(x => (D(x, "Value") ?? 0) + (D(x, "Bonus") ?? 0));
    }

    private static string Wrap(string before, string? value, string after = "") =>
        value is null ? "" : before + value + after;

    private static string Join(string sep, params string?[] parts) =>
        string.Join(sep, parts.Where(p => !string.IsNullOrEmpty(p)));
}
