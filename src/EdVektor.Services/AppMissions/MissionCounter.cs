using System.Text.Json;
using static EdVektor.Services.AppMissions.MissionWorld;

namespace EdVektor.Services.AppMissions;

/// <summary>Counts journal lines towards objectives. The <see cref="MissionWorld"/> has already taken the line in.</summary>
public static class MissionCounter
{
    /// <summary>Every journal event a Vektor Mission (or the world behind them) reads.</summary>
    public static readonly HashSet<string> Events =
    [
        "LoadGame", "Location", "FSDJump", "CarrierJump", "StartJump", "Docked", "Scan", "FSSDiscoveryScan", "FSSAllBodiesFound",
        "SAAScanComplete", "SAASignalsFound", "FSSBodySignals", "ScanOrganic", "CodexEntry", "JetConeBoost", "FuelScoop", "Touchdown",
        "Disembark", "Screenshot", "SellExplorationData", "MultiSellExplorationData", "SellOrganicData", "MissionCompleted",
        "MarketSell", "Bounty", "Synthesis",
    ];

    /// <summary>Counts one line towards <paramref name="o"/>; true when it moved.</summary>
    public static bool Count(MissionObjective o, string ev, JsonElement e, MissionWorld w)
    {
        if (o.IsDone) return false;
        var before = o.Progress;
        switch (o.Kind)
        {
            case ObjectiveKind.ScanClass or ObjectiveKind.DiscoverClass or ObjectiveKind.ScanTerraformable
                or ObjectiveKind.ScanLandableAtmosphere or ObjectiveKind.ScanRinged when ev == "Scan":
                if (Str(e, "ScanType") == "NavBeaconDetail" || Str(e, "PlanetClass") is not { } cls) break;
                var fits = o.Kind switch
                {
                    ObjectiveKind.ScanClass => o.Param is null || o.Param == cls,
                    ObjectiveKind.DiscoverClass => (o.Param is null || o.Param == cls) && e.TryGetProperty("WasDiscovered", out var wd)
                                                   && wd.ValueKind == JsonValueKind.False,
                    ObjectiveKind.ScanTerraformable => Str(e, "TerraformState") is { Length: > 0 } ts && ts != "Not terraformable"
                                                       && ts != "NotTerraformable",
                    ObjectiveKind.ScanLandableAtmosphere => Bool(e, "Landable") && Str(e, "Atmosphere") is { Length: > 0 },
                    _ => e.TryGetProperty("Rings", out var r) && r.ValueKind == JsonValueKind.Array && r.GetArrayLength() > 0,
                };
                if (fits) Once(o, BodyKey(e));
                break;
            case ObjectiveKind.ScanStar when ev == "Scan":
                if (Str(e, "ScanType") == "NavBeaconDetail" || Str(e, "StarType") is not { } star) break;
                if (o.Param is not null && MissionText.StarGroups.TryGetValue(o.Param, out var g) && g.Matches(star, Str(e, "Luminosity")))
                    Once(o, BodyKey(e));
                break;
            case ObjectiveKind.FullScan when ev == "FSSAllBodiesFound":
                Once(o, Long(e, "SystemAddress")?.ToString() ?? Str(e, "SystemName") ?? "");
                break;
            case ObjectiveKind.BigSystem when ev == "FSSDiscoveryScan":
                if (Num(e, "BodyCount") >= o.Threshold) Once(o, Long(e, "SystemAddress")?.ToString() ?? Str(e, "SystemName") ?? "");
                break;
            case ObjectiveKind.Map or ObjectiveKind.MapEfficient or ObjectiveKind.MapFirst when ev == "SAAScanComplete":
            {
                var id = (int)(Num(e, "BodyID") ?? -1);
                w.Bodies.TryGetValue(id, out var facts);
                var ok = o.Kind switch
                {
                    ObjectiveKind.Map => o.Param is null || facts?.PlanetClass == o.Param,
                    ObjectiveKind.MapEfficient => Num(e, "ProbesUsed") is { } used && Num(e, "EfficiencyTarget") is { } target && used <= target,
                    _ => facts is { WasMapped: false },
                };
                if (ok) Once(o, BodyKey(e));
                break;
            }
            case ObjectiveKind.BioPlanet when ev is "SAASignalsFound" or "FSSBodySignals":
                if (e.TryGetProperty("Signals", out var signals) && signals.ValueKind == JsonValueKind.Array)
                    foreach (var s in signals.EnumerateArray())
                        if (Str(s, "Type") == "$SAA_SignalType_Biological;" && Num(s, "Count") >= o.Threshold)
                            Once(o, BodyKey(e));
                break;
            case ObjectiveKind.Analyse or ObjectiveKind.AnalyseGenus or ObjectiveKind.Genera when ev == "ScanOrganic":
            {
                if (Str(e, "ScanType") != "Analyse") break;
                var genus = Str(e, "Genus_Localised") ?? Str(e, "Genus") ?? "";
                var species = Str(e, "Species_Localised") ?? Str(e, "Species") ?? "";
                var where = $"{Long(e, "SystemAddress")}:{Num(e, "Body")}";
                if (o.Kind == ObjectiveKind.Genera) Once(o, genus);
                else if (o.Kind == ObjectiveKind.Analyse || string.Equals(genus, o.Param, StringComparison.OrdinalIgnoreCase))
                    Once(o, where + ":" + species);
                break;
            }
            case ObjectiveKind.Codex when ev == "CodexEntry":
                if (Bool(e, "IsNewEntry")) o.Progress++;
                break;
            case ObjectiveKind.Jumps when ev == "FSDJump":
                o.Progress++;
                break;
            case ObjectiveKind.Distance when ev == "FSDJump":
                o.Progress += Num(e, "JumpDist") ?? 0;
                break;
            case ObjectiveKind.LongJump when ev == "FSDJump":
                if (Num(e, "JumpDist") >= o.Threshold) o.Progress++;
                break;
            case ObjectiveKind.NeutronBoost when ev == "JetConeBoost":
                o.Progress++;
                break;
            case ObjectiveKind.FuelScooped when ev == "FuelScoop":
                o.Progress += Num(e, "Scooped") ?? 0;
                break;
            case ObjectiveKind.Outward or ObjectiveKind.Homeward when ev is "FSDJump" or "CarrierJump" or "Location":
                if (w.DistSol is not { } dist) break;
                o.Base ??= dist;
                o.Progress = Math.Max(o.Progress, o.Kind == ObjectiveKind.Outward ? dist - o.Base.Value : o.Base.Value - dist);
                break;
            case ObjectiveKind.Landing or ObjectiveKind.LandAtmosphere when ev == "Touchdown":
            {
                if (e.TryGetProperty("PlayerControlled", out var pc) && pc.ValueKind == JsonValueKind.False) break;
                w.Bodies.TryGetValue((int)(Num(e, "BodyID") ?? -1), out var facts);
                var ok = o.Kind == ObjectiveKind.Landing
                    ? o.Threshold <= 0 || facts?.Gravity >= o.Threshold
                    : facts?.Atmosphere == true;
                if (ok) Once(o, $"{Long(e, "SystemAddress")}:{Num(e, "BodyID")}");
                break;
            }
            case ObjectiveKind.Footfall when ev == "Disembark":
                if (Bool(e, "OnPlanet")) Once(o, $"{Long(e, "SystemAddress")}:{Num(e, "BodyID")}");
                break;
            case ObjectiveKind.Postcard when ev == "Screenshot":
                if (o.Param is null || w.SystemStars.Contains(o.Param)) Once(o, Str(e, "System") ?? w.SystemAddress?.ToString() ?? "");
                break;
            case ObjectiveKind.SellCartographic when ev is "SellExplorationData" or "MultiSellExplorationData":
                o.Progress += Num(e, "TotalEarnings") ?? (Num(e, "BaseValue") ?? 0) + (Num(e, "Bonus") ?? 0);
                break;
            case ObjectiveKind.SellOrganic when ev == "SellOrganicData":
                if (e.TryGetProperty("BioData", out var bio) && bio.ValueKind == JsonValueKind.Array)
                    foreach (var b in bio.EnumerateArray()) o.Progress += (Num(b, "Value") ?? 0) + (Num(b, "Bonus") ?? 0);
                break;
            case ObjectiveKind.GameMissions when ev == "MissionCompleted":
                o.Progress++;
                break;
            case ObjectiveKind.TradeProfit when ev == "MarketSell":
                if (Num(e, "SellPrice") is { } sell && Num(e, "AvgPricePaid") is { } paid && Num(e, "Count") is { } count && sell > paid)
                    o.Progress += (sell - paid) * count;
                break;
            case ObjectiveKind.Bounties when ev == "Bounty":
                o.Progress += Num(e, "TotalReward") ?? Num(e, "Reward") ?? 0;
                break;
            case ObjectiveKind.Stations when ev == "Docked":
                Once(o, Long(e, "MarketID")?.ToString() ?? Str(e, "StationName") ?? "");
                break;
            case ObjectiveKind.JumponiumSynthesis when ev == "Synthesis":
                if (Str(e, "Name") is { } n && n.Contains("FSD", StringComparison.OrdinalIgnoreCase)) o.Progress++;
                break;
        }
        return o.Progress != before;
    }

    private static string BodyKey(JsonElement e) => $"{Long(e, "SystemAddress")}:{Num(e, "BodyID")}";

    /// <summary>Counts <paramref name="key"/> once.</summary>
    private static void Once(MissionObjective o, string key)
    {
        if (o.Seen.Contains(key)) return;
        o.Seen.Add(key);
        o.Progress++;
    }
}
