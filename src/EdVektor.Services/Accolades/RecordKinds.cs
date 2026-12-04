using System.Globalization;
using EdVektor.Journal;
using EdVektor.Services.Alerts;

namespace EdVektor.Services.Accolades;

/// <summary>What a body record measures (one record of each in every planet class and star type).</summary>
public enum BodyStat
{
    Largest, Smallest, Heaviest, Hottest, Coldest, HighestGravity, LowestGravity, FastestSpin, LongestYear,
    TightestMoonOrbit, MostMoons, MostBio,
}

/// <summary>A rare find: made once, and a reward the first time.</summary>
public enum RareFind
{
    ElwAtNeutronStar, RingedElw, ElwMoon, BinaryElw, ThreeElws, FirstDiscoveredElw, RingedWaterWorld, RingedLandable,
    MoonOfMoon, HuggingItsStar, WolfRayet, CarbonStar, SupermassiveBlackHole, FirstFootfall,
    HeliumRichGasGiant, HeliumGasGiant, LandableOxygenAtmosphere, LandableWaterAtmosphere, LandableAmmoniaRichAtmosphere,
}

/// <summary>How rare a planet class is (the Elite Dangerous wiki's grades).</summary>
public enum Rarity { VeryCommon, Common, Uncommon, Rare, VeryRare, ExtremelyRare }

/// <summary>Where a feat belongs on the page.</summary>
public enum FeatGroup { Travel, Landings, Exobiology }

/// <summary>A feat: a record that is not about a class of body.</summary>
public enum Feat
{
    LongestJump, LongestNeutronJump, LongestWhiteDwarfJump, LongestInjectedJump, LowestFuel, BiggestScoop, FarthestFromSol,
    MostJumpsInSession, FarthestInSession, HighestGravityLanding, LowestGravityLanding, HottestLanding, ColdestLanding,
    DearestSpecies, MostSpeciesOnPlanet, BiggestBioSale, BiggestDataSale,
}

/// <summary>Names, units and rules of the records, finds and feats.</summary>
public static class RecordKinds
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const double SolarRadiusKm = 695_700;
    private const double KmPerLs = 299_792.458;

    public static readonly IReadOnlyList<BodyStat> Stats = Enum.GetValues<BodyStat>();
    public static readonly IReadOnlyList<RareFind> Finds = Enum.GetValues<RareFind>();
    public static readonly IReadOnlyList<Feat> Feats = Enum.GetValues<Feat>();

    public static string Label(BodyStat s) => s switch
    {
        BodyStat.Largest => "Largest",
        BodyStat.Smallest => "Smallest",
        BodyStat.Heaviest => "Heaviest",
        BodyStat.Hottest => "Hottest",
        BodyStat.Coldest => "Coldest",
        BodyStat.HighestGravity => "Highest gravity",
        BodyStat.LowestGravity => "Lowest gravity",
        BodyStat.FastestSpin => "Fastest spin",
        BodyStat.LongestYear => "Longest year",
        BodyStat.TightestMoonOrbit => "Tightest moon orbit",
        BodyStat.MostMoons => "Most moons",
        _ => "Most biological signals",
    };

    /// <summary>Whether a bigger number beats a smaller one.</summary>
    public static bool HigherWins(BodyStat s) =>
        s is not (BodyStat.Smallest or BodyStat.Coldest or BodyStat.LowestGravity or BodyStat.FastestSpin or BodyStat.TightestMoonOrbit);

    /// <summary>The value as people read it ("4,212 km", "0.42 solar radii", "1.8 g").</summary>
    public static string Show(BodyStat s, double v, bool star) => s switch
    {
        // Neutron stars, white dwarfs and black holes are tiny: in km rather than "0.00 solar radii".
        BodyStat.Largest or BodyStat.Smallest => star && v >= SolarRadiusKm * 0.05 ? $"{Round(v / SolarRadiusKm, 2)} solar radii" : v < 100 ? $"{Round(v, 1)} km" : $"{Group(v)} km",
        BodyStat.Heaviest => star ? $"{Round(v, 2)} solar masses" : $"{Round(v, v < 0.1 ? 4 : 2)} Earth masses",
        BodyStat.Hottest or BodyStat.Coldest => $"{Group(v)} K",
        BodyStat.HighestGravity or BodyStat.LowestGravity => $"{Round(v, v < 0.1 ? 3 : 2)} g",
        BodyStat.FastestSpin => v < 48 ? $"{Round(v, 1)} h" : $"{Round(v / 24, 1)} days",
        BodyStat.LongestYear => v < 730 ? $"{Round(v, 1)} days" : $"{Round(v / 365.25, 1)} years",
        BodyStat.TightestMoonOrbit => $"{Group(v)} km",
        BodyStat.MostMoons => v == 1 ? "1 moon" : $"{v:0} moons",
        _ => v == 1 ? "1 signal" : $"{v:0} signals",
    };

    /// <summary>
    /// What <paramref name="s"/> is for this body in the record's own unit (km, Earth or solar masses, K, g, hours,
    /// days, km, a count); null where it does not apply or is not known.
    /// </summary>
    public static double? Measure(BodyStat s, SystemScan sys, ScannedBody b)
    {
        static double? Positive(double? v) => v is { } x && double.IsFinite(x) && x > 0 ? x : null;
        var planet = b.IsPlanet;
        return s switch
        {
            BodyStat.Largest or BodyStat.Smallest => Positive(b.RadiusKm),
            BodyStat.Heaviest => Positive(b.Mass),
            BodyStat.Hottest or BodyStat.Coldest => Positive(b.TemperatureK),
            BodyStat.HighestGravity or BodyStat.LowestGravity when planet => Positive(b.Gravity),
            BodyStat.FastestSpin when planet => Positive(b.RotationDays is { } d ? Math.Abs(d) * 24 : null),
            BodyStat.LongestYear when planet => Positive(b.OrbitalPeriodDays),
            BodyStat.TightestMoonOrbit when planet && b.IsMoon => Positive(b.SemiMajorAxisLs * KmPerLs),
            BodyStat.MostMoons when planet => Moons(sys, b.BodyId) is > 0 and var n ? n : null,
            BodyStat.MostBio when planet => b.BioSignals > 0 ? b.BioSignals : null,
            _ => null,
        };
    }

    /// <summary>How many bodies orbit this planet directly.</summary>
    public static int Moons(SystemScan sys, int id) =>
        sys.Bodies.Values.Count(m => m.Parents.Count > 0 && m.Parents[0].Kind == "Planet" && m.Parents[0].Id == id);

    /// <summary>The class a body is counted in (its planet class or star type) and whether it is a star.</summary>
    public static (string Class, bool Star)? ClassOf(ScannedBody b) =>
        b.PlanetClass is { Length: > 0 } p ? (p, false) : b.StarType is { Length: > 0 } t ? (t, true) : null;

    /// <summary>A class as people read it: "Icy body", "Earth-like world", "Neutron star", "K star".</summary>
    public static string ClassName(string cls, bool star) => star ? AlertWords.StarName(cls) : AlertWords.PlanetType(cls);

    /// <summary>"Largest icy body", "Hottest neutron star"; "Water world: fastest spin" for the rest.</summary>
    public static string RecordTitle(BodyStat s, string cls, bool star)
    {
        var name = ClassName(cls, star);
        if (s is BodyStat.Largest or BodyStat.Smallest or BodyStat.Heaviest or BodyStat.Hottest or BodyStat.Coldest)
        {
            // Keep names like "K star" or "M red dwarf" as written; lower-case the first letter of the rest.
            if (name.Length > 1 && !char.IsUpper(name[1]) && name[1] != ' ') name = char.ToLowerInvariant(name[0]) + name[1..];
            return Label(s) + " " + name;
        }
        var label = Label(s);
        return name + ": " + char.ToLowerInvariant(label[0]) + label[1..];
    }

    public static string Label(RareFind f) => f switch
    {
        RareFind.ElwAtNeutronStar => "Earth-like world at a neutron star",
        RareFind.RingedElw => "Earth-like world with rings",
        RareFind.ElwMoon => "Earth-like moon",
        RareFind.BinaryElw => "Binary Earth-like worlds",
        RareFind.ThreeElws => "Three Earth-like worlds in one system",
        RareFind.FirstDiscoveredElw => "An Earth-like world nobody had found",
        RareFind.RingedWaterWorld => "Water world with rings",
        RareFind.RingedLandable => "Landable planet with rings",
        RareFind.MoonOfMoon => "A moon of a moon",
        RareFind.HuggingItsStar => "Closer than 1 Ls to its star",
        RareFind.WolfRayet => "A Wolf-Rayet star",
        RareFind.CarbonStar => "A carbon star",
        RareFind.SupermassiveBlackHole => "A supermassive black hole",
        RareFind.HeliumRichGasGiant => "A helium-rich gas giant",
        RareFind.HeliumGasGiant => "A helium gas giant",
        RareFind.LandableOxygenAtmosphere => "Landable planet with thin oxygen",
        RareFind.LandableWaterAtmosphere => "Landable planet with thin water",
        RareFind.LandableAmmoniaRichAtmosphere => "Landable planet with thin ammonia-rich air",
        _ => "First footfall",
    };

    public static string About(RareFind f) => f switch
    {
        RareFind.ElwAtNeutronStar => "An Earth-like world whose nearest star is a neutron star.",
        RareFind.RingedElw => "An Earth-like world with a ring system.",
        RareFind.ElwMoon => "An Earth-like world that orbits another planet.",
        RareFind.BinaryElw => "Two Earth-like worlds orbiting each other.",
        RareFind.ThreeElws => "A system with three Earth-like worlds or more.",
        RareFind.FirstDiscoveredElw => "An Earth-like world you were the first to discover.",
        RareFind.RingedWaterWorld => "A water world with a ring system.",
        RareFind.RingedLandable => "A planet you can land on that has rings.",
        RareFind.MoonOfMoon => "A moon that orbits a moon.",
        RareFind.HuggingItsStar => "A planet orbiting its star less than one light second away.",
        RareFind.WolfRayet => "Scan a Wolf-Rayet star, one of the hottest stars there are.",
        RareFind.CarbonStar => "Scan a carbon star, a giant rich in carbon.",
        RareFind.SupermassiveBlackHole => "Scan the supermassive black hole at the heart of the galaxy.",
        RareFind.HeliumRichGasGiant => "A gas giant with far more helium than hydrogen. Very rare.",
        RareFind.HeliumGasGiant => "A gas giant that has lost its hydrogen. Extremely rare: worth reporting to explorer groups.",
        RareFind.LandableOxygenAtmosphere => "A planet you can land on with a thin oxygen atmosphere, one of the rarest.",
        RareFind.LandableWaterAtmosphere => "A planet you can land on with a thin water atmosphere, one of the rarest.",
        RareFind.LandableAmmoniaRichAtmosphere => "A planet you can land on with a thin ammonia-rich atmosphere. Only a handful are known.",
        _ => "Step out on a planet where nobody had set foot before you.",
    };

    /// <summary>The finds this body makes in its system (planets and stars; nothing for belts).</summary>
    public static List<RareFind> FindsOf(SystemScan sys, ScannedBody b)
    {
        var out_ = new List<RareFind>();
        if (b.IsStar)
        {
            var t = b.StarType!;
            if (t.StartsWith('W')) out_.Add(RareFind.WolfRayet);
            else if (t.StartsWith('C') || t is "MS" or "S") out_.Add(RareFind.CarbonStar);
            else if (t == "SupermassiveBlackHole") out_.Add(RareFind.SupermassiveBlackHole);
            return out_;
        }
        if (!b.IsPlanet) return out_;
        var elw = IsElw(b);
        if (elw)
        {
            var nearestStar = b.Parents.FirstOrDefault(p => p.Kind == "Star");
            if (nearestStar.Kind is not null && sys.Bodies.TryGetValue(nearestStar.Id, out var star) && star.StarType == "N")
                out_.Add(RareFind.ElwAtNeutronStar);
            if (b.Rings.Count > 0) out_.Add(RareFind.RingedElw);
            if (b.IsMoon) out_.Add(RareFind.ElwMoon);
            if (b.Parents.Count > 0 && b.Parents[0].Kind == "Null"
                && sys.Bodies.Values.Any(o => o.BodyId != b.BodyId && IsElw(o) && o.Parents.Count > 0 && o.Parents[0] == b.Parents[0]))
                out_.Add(RareFind.BinaryElw);
            if (sys.Bodies.Values.Count(IsElw) >= 3) out_.Add(RareFind.ThreeElws);
            if (b.FirstDiscovery) out_.Add(RareFind.FirstDiscoveredElw);
        }
        if (b.PlanetClass == "Water world" && b.Rings.Count > 0) out_.Add(RareFind.RingedWaterWorld);
        if (b.PlanetClass == "Helium rich gas giant") out_.Add(RareFind.HeliumRichGasGiant);
        if (b.PlanetClass == "Helium gas giant") out_.Add(RareFind.HeliumGasGiant);
        if (b.Landable)
            switch (b.Raw.AtmosphereType)
            {
                case "Oxygen": out_.Add(RareFind.LandableOxygenAtmosphere); break;
                case "Water": out_.Add(RareFind.LandableWaterAtmosphere); break;
                case "AmmoniaRich": out_.Add(RareFind.LandableAmmoniaRichAtmosphere); break;
            }
        if (b.Landable && b.Rings.Count > 0) out_.Add(RareFind.RingedLandable);
        if (b.IsMoon && sys.Bodies.TryGetValue(b.Parents[0].Id, out var parent) && parent.IsMoon) out_.Add(RareFind.MoonOfMoon);
        if (b.Parents.Count > 0 && b.Parents[0].Kind == "Star" && b.SemiMajorAxisLs is > 0 and < 1) out_.Add(RareFind.HuggingItsStar);
        return out_;
    }

    public static bool IsElw(ScannedBody b) => b.PlanetClass == "Earthlike body";

    /// <summary>Finds so rare that explorer groups want to hear about them (a toast says so, the page links to GEC).</summary>
    public static bool IsExtremelyRare(RareFind f) => f is RareFind.HeliumGasGiant or RareFind.LandableAmmoniaRichAtmosphere;

    /// <summary>Where players share notable finds: the Galactic Exploration Catalog on EDAstro.</summary>
    public const string ReportUrl = "https://edastro.com/gec/";

    /// <summary>How rare a planet class is, from the Elite Dangerous wiki's Planets page; null for stars and unknown classes.</summary>
    public static Rarity? RarityOf(string planetClass) => planetClass switch
    {
        "Icy body" or "Rocky body" => Rarity.VeryCommon,
        "Rocky ice body" or "High metal content body" or "Sudarsky class I gas giant" or "Sudarsky class III gas giant" => Rarity.Common,
        "Metal rich body" or "Water world" or "Sudarsky class II gas giant" or "Gas giant with ammonia based life"
            or "Gas giant with water based life" => Rarity.Uncommon,
        "Ammonia world" or "Earthlike body" or "Sudarsky class IV gas giant" or "Sudarsky class V gas giant" or "Water giant"
            or "Water giant with life" => Rarity.Rare,
        "Helium rich gas giant" => Rarity.VeryRare,
        "Helium gas giant" => Rarity.ExtremelyRare,
        _ => null,
    };

    public static string Label(Rarity r) => r switch
    {
        Rarity.VeryCommon => "Very common",
        Rarity.Common => "Common",
        Rarity.Uncommon => "Uncommon",
        Rarity.Rare => "Rare",
        Rarity.VeryRare => "Very rare",
        _ => "Extremely rare",
    };

    public static FeatGroup GroupOf(Feat f) => f switch
    {
        Feat.HighestGravityLanding or Feat.LowestGravityLanding or Feat.HottestLanding or Feat.ColdestLanding => FeatGroup.Landings,
        Feat.DearestSpecies or Feat.MostSpeciesOnPlanet or Feat.BiggestBioSale or Feat.BiggestDataSale => FeatGroup.Exobiology,
        _ => FeatGroup.Travel,
    };

    public static string Label(Feat f) => f switch
    {
        Feat.LongestJump => "Longest jump",
        Feat.LongestNeutronJump => "Longest jump, neutron boost",
        Feat.LongestWhiteDwarfJump => "Longest jump, white dwarf boost",
        Feat.LongestInjectedJump => "Longest jump, FSD injection",
        Feat.LowestFuel => "Lowest fuel after a jump",
        Feat.BiggestScoop => "Most fuel scooped at one star",
        Feat.FarthestFromSol => "Farthest from Sol",
        Feat.MostJumpsInSession => "Most jumps in a session",
        Feat.FarthestInSession => "Farthest in a session",
        Feat.HighestGravityLanding => "Highest gravity landed on",
        Feat.LowestGravityLanding => "Lowest gravity landed on",
        Feat.HottestLanding => "Hottest planet landed on",
        Feat.ColdestLanding => "Coldest planet landed on",
        Feat.DearestSpecies => "Most valuable species analysed",
        Feat.MostSpeciesOnPlanet => "Most species analysed on one planet",
        Feat.BiggestBioSale => "Biggest sale at Vista Genomics",
        _ => "Biggest sale of exploration data",
    };

    public static bool HigherWins(Feat f) => f is not (Feat.LowestFuel or Feat.LowestGravityLanding or Feat.ColdestLanding);

    public static string Show(Feat f, double v) => f switch
    {
        Feat.LongestJump or Feat.LongestNeutronJump or Feat.LongestWhiteDwarfJump or Feat.LongestInjectedJump => $"{Round(v, 2)} ly",
        Feat.FarthestFromSol or Feat.FarthestInSession => $"{Group(v)} ly",
        Feat.LowestFuel or Feat.BiggestScoop => $"{Round(v, 2)} t",
        Feat.MostJumpsInSession => $"{v:0} jumps",
        Feat.HighestGravityLanding or Feat.LowestGravityLanding => $"{Round(v, v < 0.1 ? 3 : 2)} g",
        Feat.HottestLanding or Feat.ColdestLanding => $"{Group(v)} K",
        Feat.MostSpeciesOnPlanet => v == 1 ? "1 species" : $"{v:0} species",
        _ => $"{Group(v)} CR",
    };

    internal static string Round(double v, int decimals) => v.ToString("F" + decimals, Inv);

    /// <summary>"1,234,567".</summary>
    public static string Group(double v) => Math.Round(v).ToString("#,0", Inv);
}
