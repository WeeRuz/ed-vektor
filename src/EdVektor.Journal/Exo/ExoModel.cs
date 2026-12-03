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

/// <summary>Journal facts about a landable body (the Scan event, units as the journal writes them).</summary>
public sealed class ExoBody
{
    public string PlanetClass { get; set; } = "";
    /// <summary>AtmosphereType ("CarbonDioxide", "NeonRich", "None").</summary>
    public string? AtmosphereType { get; set; }
    /// <summary>Atmosphere text ("thin carbon dioxide atmosphere").</summary>
    public string? Atmosphere { get; set; }
    public List<(string Name, double Percent)> AtmosphereComposition { get; set; } = [];
    public List<(string Name, double Percent)> Materials { get; set; } = [];
    /// <summary>Composition ice, rock, metal as fractions 0–1.</summary>
    public double[]? Composition { get; set; }
    public double? GravityMs2 { get; set; }
    public double? TemperatureK { get; set; }
    public double? PressurePa { get; set; }
    /// <summary>Volcanism: null = not reported, "" = none.</summary>
    public string? Volcanism { get; set; }
    public bool? Landable { get; set; }
    public double? MassEm { get; set; }
    public double? RadiusM { get; set; }
    public double? SemiMajorAxisM { get; set; }
    public double? Eccentricity { get; set; }
    public double? InclinationDeg { get; set; }
    public double? PeriapsisDeg { get; set; }
    public double? AscendingNodeDeg { get; set; }
    public double? MeanAnomalyDeg { get; set; }
    public double? OrbitalPeriodS { get; set; }
    public double? RotationPeriodS { get; set; }
    public bool? TidalLock { get; set; }
    public string? TerraformState { get; set; }
    public double? DistanceLs { get; set; }
    /// <summary>Parents, nearest first: ("Star" | "Planet" | "Null", body id).</summary>
    public List<(string Kind, int Id)> Parents { get; set; } = [];

    public double? GravityG => GravityMs2 / Exo.EarthG;
    public double? PressureAtm => PressurePa / Exo.AtmPa;
}

/// <summary>A star of the system.</summary>
public sealed class StarInfo
{
    public int BodyId { get; set; }
    public string StarType { get; set; } = "";
    public string? Luminosity { get; set; }
    public int? Subclass { get; set; }
    public double? DistanceLs { get; set; }
}

/// <summary>What the rest of the system says about the body.</summary>
public sealed class ExoContext
{
    public string? HostStarType { get; set; }
    public int? HostStarSubclass { get; set; }
    public string? HostStarLuminosity { get; set; }
    public string? MainStarClass { get; set; }
    /// <summary>The brightest star in the body's sky: it decides the colour.</summary>
    public string? ColourStarType { get; set; }
    public List<string> ColourCandidateStarTypes { get; set; } = [];
    public double? OrbitDistanceLs { get; set; }
    public bool? OrbitsAStar { get; set; }
    /// <summary>Immediate parent: "Star", "Planet" or "Null".</summary>
    public string? ParentKind { get; set; }
    public long? SystemAddress { get; set; }
    public byte? RegionIndex { get; set; }
    /// <summary>FSS/DSS signal type symbols on the body, lower case.</summary>
    public List<string> SignalHints { get; set; } = [];
    public double[]? SystemCoords { get; set; }
    public List<string> HostStarClasses { get; set; } = [];
    public string? MainStarType { get; set; }
    public string? MainStarLuminosity { get; set; }
    public bool MainStarIsArrival { get; set; }
    public List<(string StarType, string? Luminosity)> SystemStars { get; set; } = [];
    public List<string> SystemBodyClasses { get; set; } = [];
    public bool SystemBodyListComplete { get; set; }
    public double? StellarIrradiance { get; set; }
    public List<StarInfo> Stars { get; set; } = [];
}

/// <summary>What the commander has learned about the body so far.</summary>
public sealed class ExoState
{
    /// <summary>Biological signal count (FSSBodySignals / SAASignalsFound).</summary>
    public int? Signals { get; set; }
    /// <summary>Genera named by the DSS (localised name or codex symbol).</summary>
    public List<string> Genera { get; set; } = [];
    /// <summary>Species sampled on this body: (genus, species), localised.</summary>
    public List<(string Genus, string Species)> Sampled { get; set; } = [];
}

/// <summary>One species the body may carry.</summary>
public sealed record ExoCandidate
{
    /// <summary>Index into <see cref="ExoDb.Species"/>.</summary>
    public int Species { get; init; }
    /// <summary>Chance the species is on the body, 0–1; null when there is no profile to rank it with.</summary>
    public double? Chance { get; set; }
    /// <summary>Its share of its genus (what the chance becomes once a DSS confirms the genus).</summary>
    public double? GenusShare { get; set; }
    /// <summary>Kept only behind "show unlikely": a soft condition failed, or the chance is under the floor.</summary>
    public bool Unlikely { get; set; }
    public bool Sampled { get; set; }
    /// <summary>Why it is unlikely (field names, ~ = soft).</summary>
    public List<string> Failed { get; set; } = [];
    public bool GateUnresolved { get; set; }
}

public static partial class Exo
{
    public const double EarthG = 9.80665;
    public const double AtmPa = 101_325.0;
    public const double LightSecondM = 299_792_458.0;
    public const double AuM = 149_597_870_700.0;
    public const double ThinAtmosphereMaxAtm = 0.1;

    /// <summary>JavaScript Math.round (halves toward +∞).</summary>
    public static double JsRound(double x) => Math.Floor(x + 0.5);
}
