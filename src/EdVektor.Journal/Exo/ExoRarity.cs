// =====================================================================================================================
//  EXOBIOLOGY PREDICTION: PORTED FROM EDEXO BY BAHUCKEL (by way of Elite Nexus's port)
//  EDEXO: https://github.com/bahuckel/EDEXO
//
//  Required Notice: Copyright (c) 2026 bahuckel (https://bahuckel.com/projects/edexo-compare)
//
//  Code: PolyForm Noncommercial License 1.0.0 with EDEXO's additional permissions (licenses/EDEXO-LICENSE.txt).
//  Data (edexo-db.json): CC BY-NC-SA 3.0, partly derived from EDAstro (CMDR Orvidius) (licenses/EDEXO-DATA-LICENSE.txt);
//  region map MIT (c) 2020 Ben Peddell. Non-commercial use only. See THIRD-PARTY-NOTICES.md.
//  Used in ED Vektor with permission granted by bahuckel on 2026-11-30.
// =====================================================================================================================


namespace EdVektor.Journal.Exo;

/// <summary>How rare a species is, in RPG terms: common to legendary.</summary>
public enum RarityTier { Common, Uncommon, Rare, Epic, Legendary }

/// <summary>
/// Species rarity from EDEXO's data (edexo-db.json "rarity" and "regionRarity"; EDEXO builds the tiers from how many
/// systems EDSM's and EDAstro's codex have each species in). The region's tier where the species grows there, else
/// the galaxy-wide one. The scale and its five tiers are EDEXO's; letters and colours in ED Vektor are its own.
/// </summary>
public static class ExoRarity
{
    private static Dictionary<string, string>? _idByName;

    /// <summary>The species' tier where you are; null when the data has none (Thargoid life, unknown species).</summary>
    public static RarityTier? Of(string species, (double X, double Y, double Z)? position)
    {
        var db = ExoDb.Instance;
        var id = db.ById.ContainsKey(species) ? species : IdOf(species);
        if (id is null) return null;
        var region = position is { } p ? db.RegionIndex(p.X, p.Z) : null;
        return Parse(db.RarityOf(id, region));
    }

    /// <summary>"C", "U", "R", "E", "L".</summary>
    public static string Letter(RarityTier tier) => tier switch
    {
        RarityTier.Common => "C",
        RarityTier.Uncommon => "U",
        RarityTier.Rare => "R",
        RarityTier.Epic => "E",
        _ => "L",
    };

    /// <summary>The region you are in, by EDEXO's region map (Ben Peddell's), as the game names it.</summary>
    public static string? Region((double X, double Y, double Z)? position)
    {
        if (position is not { } p) return null;
        var db = ExoDb.Instance;
        return db.RegionIndex(p.X, p.Z) is { } i ? db.RegionName(i) : null;
    }

    internal static RarityTier? Parse(string? tier) => tier?.ToLowerInvariant() switch
    {
        "common" => RarityTier.Common,
        "uncommon" => RarityTier.Uncommon,
        "rare" => RarityTier.Rare,
        "epic" => RarityTier.Epic,
        "legendary" => RarityTier.Legendary,
        _ => null,
    };

    private static string? IdOf(string name)
    {
        var map = _idByName ??= ExoDb.Instance.Species
            .GroupBy(s => ExoText.Letters(s.Name))
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.Ordinal);
        return map.GetValueOrDefault(ExoText.Letters(name));
    }
}
