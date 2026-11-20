using System.Globalization;
using System.Text.Json.Nodes;

namespace EdVektor.Services.Spansh;

/// <summary>The constants of one Frame Shift Drive, as Spansh's plotters want them.</summary>
/// <param name="Size">Module size, 2–8.</param>
/// <param name="Rating">E, D, C, B or A.</param>
/// <param name="Sco">A Supercruise Overcharge drive.</param>
/// <param name="OptimalMass">Optimal mass in tonnes (engineered value when the drive is engineered).</param>
/// <param name="MaxFuelPerJump">Most fuel one jump may use, tonnes (engineered value when engineered).</param>
/// <param name="FuelMultiplier">The linear constant divided by 1000 (0.012 for an A rating).</param>
/// <param name="FuelPower">The power constant, 2.0 for size 2 up to 2.9 for size 8.</param>
/// <param name="SuperchargeMultiplier">Neutron boost: 4, or 6 for the SCO Mk II.</param>
public sealed record FsdSpec(int Size, char Rating, bool Sco, double OptimalMass, double MaxFuelPerJump,
    double FuelMultiplier, double FuelPower, int SuperchargeMultiplier)
{
    // Game data (the FSD module tables): rows are sizes 2–7 (classic) or 2–8 (SCO), columns ratings E, D, C, B, A.
    private static readonly double[,] ClassicOptimalMass =
    {
        { 48, 54, 60, 75, 90 }, { 80, 90, 100, 125, 150 }, { 280, 315, 350, 438, 525 },
        { 560, 630, 700, 875, 1050 }, { 960, 1080, 1200, 1500, 1800 }, { 1440, 1620, 1800, 2250, 2700 },
    };
    private static readonly double[,] ClassicMaxFuel =
    {
        { 0.6, 0.6, 0.6, 0.8, 0.9 }, { 1.2, 1.2, 1.2, 1.5, 1.8 }, { 2.0, 2.0, 2.0, 2.5, 3.0 },
        { 3.3, 3.3, 3.3, 4.1, 5.0 }, { 5.3, 5.3, 5.3, 6.6, 8.0 }, { 8.5, 8.5, 8.5, 10.6, 12.8 },
    };
    private static readonly double[] ClassicLinear = [0.011, 0.010, 0.008, 0.010, 0.012];

    private static readonly double[,] ScoOptimalMass =
    {
        { 60, 90, 90, 90, 100 }, { 100, 150, 150, 150, 167 }, { 350, 525, 525, 525, 585 }, { 700, 1050, 1050, 1050, 1175 },
        { 1200, 1800, 1800, 1800, 2000 }, { 1800, 2700, 2700, 2700, 3000 }, { 2800, 4200, 4200, 4200, 4670 },
    };
    private static readonly double[,] ScoMaxFuel =
    {
        { 0.6, 0.9, 0.9, 0.9, 1.0 }, { 1.2, 1.8, 1.8, 1.8, 1.9 }, { 2.0, 3.0, 3.0, 3.0, 3.2 }, { 3.3, 5.0, 5.0, 5.0, 5.2 },
        { 5.3, 8.0, 8.0, 8.0, 8.3 }, { 8.5, 12.8, 12.8, 12.8, 13.1 }, { 13.6, 20.4, 20.4, 20.4, 20.7 },
    };
    private static readonly double[] ScoLinear = [0.008, 0.012, 0.012, 0.012, 0.013];

    private static readonly double[] FuelPowers = [2.0, 2.15, 2.3, 2.45, 2.6, 2.75, 2.9];
    private const string Ratings = "EDCBA";

    /// <summary>The drive for a module symbol ("int_hyperdrive_size5_class5", "int_hyperdrive_overcharge_size6_class5"...);
    /// null for anything else.</summary>
    public static FsdSpec? For(string item)
    {
        var s = item.Trim().ToLowerInvariant();
        if (!s.StartsWith("int_hyperdrive_", StringComparison.Ordinal)) return null;
        s = s["int_hyperdrive_".Length..];
        var sco = s.StartsWith("overcharge_", StringComparison.Ordinal);
        if (sco) s = s["overcharge_".Length..];
        if (!s.StartsWith("size", StringComparison.Ordinal)) return null;
        var parts = s[4..].Split("_class", 2);
        if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var size)) return null;
        var digits = parts[1].TakeWhile(char.IsAsciiDigit).Count();
        if (digits == 0 || !int.TryParse(parts[1][..digits], NumberStyles.None, CultureInfo.InvariantCulture, out var cls) || cls is < 1 or > 5)
            return null;
        var suffix = parts[1][digits..];
        var col = cls - 1;

        // The SCO Mk II (size 8 A) has its own constants.
        if (suffix.Contains("overchargebooster_mkii", StringComparison.Ordinal))
            return sco && size == 8 && cls == 5 ? new FsdSpec(8, 'A', true, 4670, 6.8, 0.011, 2.5025, 6) : null;
        if (suffix is not ("" or "_free")) return null;

        var row = size - 2;
        var (mass, fuel, linear) = sco ? (ScoOptimalMass, ScoMaxFuel, ScoLinear) : (ClassicOptimalMass, ClassicMaxFuel, ClassicLinear);
        if (row < 0 || row >= mass.GetLength(0)) return null;
        return new FsdSpec(size, Ratings[col], sco, mass[row, col], fuel[row, col], linear[col], FuelPowers[row], 4);
    }

    /// <summary>"5A", "6A SCO".</summary>
    public string Label => $"{Size}{Rating}{(Sco ? " SCO" : "")}";
}

/// <summary>What the plotters need to know about a ship, from the journal's Loadout event.</summary>
public sealed record ShipProfile(
    string Ship,
    string? ShipName,
    string? ShipIdent,
    FsdSpec Fsd,
    bool FsdEngineered,
    double? RangeBoost,
    double TankSize,
    double ReservoirSize,
    double UnladenMass,
    int CargoCapacity,
    double? MaxJumpRange,
    string ShipBuild)
{
    // Guardian FSD booster bonus by size 1–5, light years.
    private static readonly double[] GuardianBoost = [4.0, 6.0, 7.75, 9.25, 10.5];

    /// <summary>Spansh's base mass: the ship without fuel and cargo, plus the reservoir.</summary>
    public double BaseMass => UnladenMass + ReservoirSize;

    /// <summary>Reads a Loadout event; null with a reason when the ship can not be plotted for.</summary>
    public static ShipProfile? FromLoadout(JsonObject loadout, string appName, string appVersion, out string? problem)
    {
        problem = null;
        if (loadout["Modules"] is not JsonArray modules)
        {
            problem = "The ship's loadout has no modules.";
            return null;
        }
        var fsdModule = modules.OfType<JsonObject>().FirstOrDefault(m => string.Equals(Str(m["Slot"]), "FrameShiftDrive", StringComparison.OrdinalIgnoreCase));
        if (fsdModule is null || Str(fsdModule["Item"]) is not { } fsdItem)
        {
            problem = "The ship has no Frame Shift Drive.";
            return null;
        }
        if (FsdSpec.For(fsdItem) is not { } fsd)
        {
            problem = $"Unknown Frame Shift Drive ({fsdItem}).";
            return null;
        }
        var engineered = false;
        if (fsdModule["Engineering"]?["Modifiers"] is JsonArray modifiers)
            foreach (var m in modifiers.OfType<JsonObject>())
            {
                if (Num(m["Value"]) is not (> 0 and var v)) continue;
                switch (Str(m["Label"])?.ToLowerInvariant())
                {
                    case "fsdoptimalmass": fsd = fsd with { OptimalMass = v }; engineered = true; break;
                    case "maxfuelperjump": fsd = fsd with { MaxFuelPerJump = v }; engineered = true; break;
                }
            }

        double? boost = null;
        foreach (var item in modules.OfType<JsonObject>().Select(m => Str(m["Item"])?.ToLowerInvariant()))
            if (item is not null && item.StartsWith("int_guardianfsdbooster_size", StringComparison.Ordinal)
                && int.TryParse(item["int_guardianfsdbooster_size".Length..], out var size) && size is >= 1 and <= 5)
                boost = Math.Max(boost ?? 0, GuardianBoost[size - 1]);

        if (Num(loadout["FuelCapacity"]?["Main"]) is not (> 0 and var tank))
        {
            problem = "The loadout does not say how big the fuel tank is.";
            return null;
        }
        if (Num(loadout["UnladenMass"]) is not (> 0 and var unladen))
        {
            problem = "The loadout does not say what the ship weighs.";
            return null;
        }
        var build = new JsonArray(new JsonObject
        {
            ["header"] = new JsonObject { ["appName"] = appName, ["appVersion"] = appVersion },
            ["data"] = loadout.DeepClone(),
        }).ToJsonString();

        return new ShipProfile(
            Str(loadout["Ship"])?.ToLowerInvariant() ?? "",
            Str(loadout["ShipName"]) is { Length: > 0 } n && !string.IsNullOrWhiteSpace(n) ? n.Trim() : null,
            Str(loadout["ShipIdent"]) is { Length: > 0 } id && !string.IsNullOrWhiteSpace(id) ? id.Trim() : null,
            fsd, engineered, boost, tank,
            Num(loadout["FuelCapacity"]?["Reserve"]) is >= 0 and var r ? r : 0,
            unladen,
            (int)(Num(loadout["CargoCapacity"]) ?? 0),
            Num(loadout["MaxJumpRange"]) is > 0 and var max ? max : null,
            build);
    }

    /// <summary>Jump range in light years with <paramref name="fuel"/> t in the tank and <paramref name="cargo"/> t aboard
    /// (the game's formula plus the Guardian booster; an estimate, Spansh does its own maths).</summary>
    public double JumpRange(double fuel, double cargo)
    {
        var mass = BaseMass + Math.Max(fuel, 0) + Math.Max(cargo, 0);
        var used = Math.Min(Math.Max(fuel, 0), Fsd.MaxFuelPerJump);
        if (mass <= 0 || used <= 0) return 0;
        return Fsd.OptimalMass / mass * Math.Pow(used / Fsd.FuelMultiplier, 1 / Fsd.FuelPower) + (RangeBoost ?? 0);
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static double? Num(JsonNode? n) =>
        n is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? d
        : n is JsonValue l && l.TryGetValue<long>(out var x) ? x : null;
}
