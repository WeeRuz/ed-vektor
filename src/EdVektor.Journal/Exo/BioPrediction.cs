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

using EdVektor.Journal.Exo;

namespace EdVektor.Journal;

/// <summary>One species a body is likely to carry, from the prediction.</summary>
/// <param name="Chance">Chance it is on the body, 0–1 (null when the model cannot rank it).</param>
/// <param name="GenusShare">Its share of its genus, 0–1: what the chance becomes once the DSS confirms the genus.</param>
/// <param name="Value">Vista Genomics base value.</param>
/// <param name="Colour">The colour it would show here, when the colour tables can tell.</param>
/// <param name="MinSampleM">How far apart the samples must be, in metres (the colony range).</param>
/// <param name="Sampled">You have scanned it here already.</param>
/// <param name="Unlikely">Kept only behind "show unlikely".</param>
/// <param name="Why">Why it is unlikely: the conditions that failed (~ = soft).</param>
public sealed record PredictedSpecies(
    string Id, string Genus, string Species, double? Chance, double? GenusShare, long Value, string? Colour,
    int? MinSampleM, bool Sampled, bool Unlikely, IReadOnlyList<string> Why);

/// <summary>What a body with biological signals probably carries.</summary>
public sealed class BioPrediction
{
    /// <summary>Every candidate, best first: the likely ones by chance, then the unlikely ones.</summary>
    public required IReadOnlyList<PredictedSpecies> Species { get; init; }

    /// <summary>The likely species.</summary>
    public IEnumerable<PredictedSpecies> Likely => Species.Where(s => !s.Unlikely);

    /// <summary>
    /// What the species not sampled yet are likely worth: chance × value, five times over on a body nobody has set
    /// foot on. Genera you have sampled already count through the samples, not here.
    /// </summary>
    public required long Estimate { get; init; }

    /// <summary>The DSS has named the genera (the chances are then shares within each genus).</summary>
    public required bool GeneraKnown { get; init; }
}

/// <summary>Builds the prediction's inputs from what the journal told about the system.</summary>
public static class BioPredictor
{
    /// <summary>The prediction for a body with biological signals; null when it has none or is not scanned.</summary>
    public static BioPrediction? Predict(SystemScan sys, ScannedBody b)
    {
        if (!b.IsScanned || b.BioSignals <= 0 || b.PlanetClass is null) return null;
        var db = ExoDb.Instance;
        var body = Body(b);
        var ctx = ExoContextBuilder.Build(db, System(sys), b.BodyId, b.SignalSymbols);
        var state = new ExoState
        {
            Signals = b.BioSignals,
            Genera = [.. b.Genuses],
            Sampled = [.. b.Organics.Values.Where(o => o.Stage > 0).Select(o => (o.Genus, o.Species))],
        };
        var candidates = Exo.Exo.Predict(body, ctx, state);
        var sampledGenera = new HashSet<string>(b.Organics.Values.Select(o => ExoText.Letters(o.Genus)), StringComparer.Ordinal);
        var ff = b.WasFootfalled == false ? 5.0 : 1.0;
        var species = candidates.Select(c =>
        {
            var sp = db.Species[c.Species];
            return new PredictedSpecies(sp.Id, sp.Genus, sp.Name, c.Chance, c.GenusShare, sp.Price ?? 0,
                Exo.Exo.Colour(sp, body, ctx), sp.MinSampleM, c.Sampled, c.Unlikely, c.Failed);
        }).ToList();
        var estimate = species
            .Where(s => !s.Unlikely && !s.Sampled && !sampledGenera.Contains(ExoText.Letters(s.Genus)))
            .Sum(s => (s.Chance ?? 0) * s.Value * ff);
        return new BioPrediction
        {
            Species = species,
            Estimate = (long)Math.Round(estimate, MidpointRounding.AwayFromZero),
            GeneraKnown = b.Genuses.Count > 0,
        };
    }

    /// <summary>The body as the model reads it.</summary>
    public static ExoBody Body(ScannedBody b) => new()
    {
        PlanetClass = b.PlanetClass ?? "",
        AtmosphereType = b.Raw.AtmosphereType,
        Atmosphere = b.Atmosphere,
        AtmosphereComposition = [.. b.AtmosphereComposition],
        Materials = [.. b.Materials],
        Composition = b.Raw.Composition,
        GravityMs2 = b.Raw.SurfaceGravityMs2,
        TemperatureK = b.TemperatureK,
        PressurePa = b.Raw.SurfacePressurePa,
        // The journal writes an empty Volcanism on a quiet body.
        Volcanism = b.Volcanism,
        Landable = b.Landable,
        MassEm = b.Raw.MassEm,
        RadiusM = b.Raw.RadiusM,
        SemiMajorAxisM = b.Raw.SemiMajorAxisM,
        Eccentricity = b.Raw.Eccentricity,
        InclinationDeg = b.Raw.InclinationDeg,
        PeriapsisDeg = b.Orbit?.Periapsis,
        AscendingNodeDeg = b.Orbit?.AscendingNode,
        MeanAnomalyDeg = b.Orbit?.MeanAnomaly,
        OrbitalPeriodS = b.Raw.OrbitalPeriodS,
        RotationPeriodS = b.Raw.RotationPeriodS,
        TidalLock = b.TidalLock,
        TerraformState = b.TerraformState,
        DistanceLs = b.DistanceLs,
        Parents = [.. b.Parents],
    };

    /// <summary>The system as the model's context builder reads it.</summary>
    public static SystemInfo System(SystemScan sys) => new()
    {
        Name = sys.Name,
        Address = sys.Address,
        Coords = sys.Position is { } p ? [p.X, p.Y, p.Z] : null,
        Records = [.. sys.Scanned.OrderBy(b => b.BodyId).Select(b => new SysRecord
        {
            BodyId = b.BodyId,
            Name = b.Name,
            StarType = b.StarType,
            Subclass = b.Subclass,
            Luminosity = b.Luminosity,
            StellarMass = b.Raw.StellarMass,
            RadiusM = b.Raw.RadiusM,
            SurfaceTemperatureK = b.TemperatureK,
            AbsoluteMagnitude = b.AbsoluteMagnitude,
            DistanceLs = b.DistanceLs,
            SemiMajorAxisM = b.Raw.SemiMajorAxisM,
            Parents = [.. b.Parents],
            PlanetClass = b.PlanetClass,
        })],
        Barycentres = sys.Barycentres.Where(kv => kv.Value.SemiMajorAxisLs > 0)
            .ToDictionary(kv => kv.Key, kv => kv.Value.SemiMajorAxisLs * Exo.Exo.LightSecondM),
        AllBodiesFound = sys.AllBodiesFound,
    };
}
