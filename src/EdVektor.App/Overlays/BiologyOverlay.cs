using System.Globalization;
using Avalonia;
using EdVektor.App.Services;
using EdVektor.App.ViewModels;
using EdVektor.Journal;
using EdVektor.Journal.Exo;

namespace EdVektor.App.Overlays;

/// <summary>
/// What the Biology overlay shows: the genera a planet with biological signals carries, the most valuable first, with
/// what each pays. Before the DSS the genera are the prediction's (EDEXO model, Scanners › Exobiology › Prediction)
/// with their chances; after it the game has named them and only the species are predicted; once you sample one,
/// that species is certain and its progress (1/3, 2/3, analysed) shows. Values are Vista Genomics prices, five times
/// over where nobody has set foot (first footfall).
/// The planet is the one you have targeted in the game, else the one you are near or on, else the system's most
/// valuable one with biology left. Layout: Overlays/Layouts/biology.axaml.
/// </summary>
public sealed class BiologyOverlay : ObservableObject
{
    public const string Key = "biology";

    public static readonly OverlayDefinition Definition = new(Key, "Biology",
        "The genera on a planet with biological signals, the most valuable first: predicted until the DSS and your samples say, with what each pays (×5 on first footfall).",
        "biology.axaml", new Point(0.03, 0.60), IconKey: "Icon.Exobiology",
        DefaultModes: [EdVektor.Journal.GameMode.Space, EdVektor.Journal.GameMode.Supercruise, EdVektor.Journal.GameMode.Planet, EdVektor.Journal.GameMode.SystemMap, EdVektor.Journal.GameMode.Dss],
        IsEmpty: d => ((BiologyOverlay)d).HasNoBody, HidesWhenEmpty: true);

    private readonly CurrentSystemService _system;
    private readonly JournalService _journal;
    private readonly ExobiologyService? _exobiology;

    public BiologyOverlay(CurrentSystemService system, JournalService journal, ExobiologyService? exobiology = null)
    {
        _system = system;
        _journal = journal;
        _exobiology = exobiology;
        system.Changed += Rebuild;
        journal.TargetChanged += Rebuild;
        if (exobiology is not null) exobiology.Changed += Rebuild;
        Rebuild();
    }

    /// <summary>The planet shown; null when the system has none with biological signals.</summary>
    public ScannedBody? Body { get; private set; }

    public bool HasBody => Body is not null;
    public bool HasNoBody => Body is null;
    public string EmptyText => !_system.IsReady ? "Reading the journal…" : "No biological signals here";

    /// <summary>"TARGET · 3 SIGNALS", "HERE · 2 SIGNALS", "BEST HERE · 4 SIGNALS".</summary>
    public string StatusText { get; private set; } = "";

    /// <summary>The planet's name without the system's ("A 2 a").</summary>
    public string Name { get; private set; } = "";

    /// <summary>What the planet is likely worth in all: sampled species plus the expected value of the rest.</summary>
    public string ValueText { get; private set; } = "";

    /// <summary>Nobody has set foot on it: ×5.</summary>
    public bool IsFirstFootfall => Body?.WasFootfalled == false;

    /// <summary>Someone landed before you (no ×5).</summary>
    public bool IsFootfalled => Body?.WasFootfalled == true;

    public string FootfallText => IsFirstFootfall ? "No footfall · ×5" : IsFootfalled ? "Someone has landed" : "";
    public bool HasFootfall => FootfallText.Length > 0;

    /// <summary>The DSS has not named the genera yet: they are the prediction's.</summary>
    public bool IsPredicted => Body is { } b && b.Genuses.Count == 0;

    /// <summary>The body has no detailed scan yet, so nothing can be predicted.</summary>
    public bool NeedsScan => Body is { IsScanned: false };

    public string NoteText { get; private set; } = "";
    public bool HasNote => NoteText.Length > 0;

    public IReadOnlyList<BioGenusLine> Genera { get; private set; } = [];
    public bool HasGenera => Genera.Count > 0;

    private void Rebuild()
    {
        var sys = _system.IsReady ? _system.Current : null;
        var bio = sys?.Bodies.Values.Where(b => b.BioSignals > 0).ToList() ?? [];
        var (body, why) = Pick(sys, bio);
        Body = body;
        if (body is null || sys is null)
        {
            StatusText = Name = ValueText = NoteText = "";
            Genera = [];
        }
        else
        {
            StatusText = $"{why} · {body.BioSignals} SIGNAL{(body.BioSignals == 1 ? "" : "S")}";
            Name = ShortName(sys.Name, body.Name);
            Genera = body.IsScanned ? Lines(body, sys.Position, Codex(sys.Position)) : [];
            var total = body.BioValue + body.BioEstimate;
            ValueText = total > 0 ? "≈ " + Format.CreditsShort(total) : "";
            NoteText = !body.IsScanned ? "Scan the planet (FSS) to predict what grows there."
                : Genera.Count == 0 ? "No species fits this planet."
                : "";
        }
        foreach (var n in new[]
                 {
                     nameof(Body), nameof(HasBody), nameof(HasNoBody), nameof(EmptyText), nameof(StatusText), nameof(Name), nameof(ValueText),
                     nameof(IsFirstFootfall), nameof(IsFootfalled), nameof(FootfallText), nameof(HasFootfall), nameof(IsPredicted),
                     nameof(NeedsScan), nameof(NoteText), nameof(HasNote), nameof(Genera), nameof(HasGenera),
                 })
            OnPropertyChanged(n);
    }

    /// <summary>The targeted planet, else the one you are near, else the most valuable one with biology left.</summary>
    private (ScannedBody? Body, string Why) Pick(SystemScan? sys, List<ScannedBody> bio)
    {
        if (sys is null || bio.Count == 0) return (null, "");
        var t = _journal.Target;
        if (t.TargetBodyId is { } id && (t.TargetSystem is null || t.TargetSystem == sys.Address)
            && bio.FirstOrDefault(b => b.BodyId == id) is { } targeted)
            return (targeted, "TARGET");
        if (t.NearBody is { } near && bio.FirstOrDefault(b => string.Equals(b.Name, near, StringComparison.OrdinalIgnoreCase)) is { } here)
            return (here, "HERE");
        var best = bio
            .OrderBy(b => Done(b) ? 1 : 0)
            .ThenByDescending(b => b.BioEstimate + b.BioValue)
            .ThenBy(b => b.BodyId)
            .First();
        return (best, "BEST HERE");
    }

    /// <summary>
    /// Whether a species is in your codex for the region you are in; null until the journal is read or the region is
    /// unknown.
    /// </summary>
    private Func<string, bool>? Codex((double X, double Y, double Z)? position)
    {
        if (_exobiology is not { IsReady: true } exo || ExoRarity.Region(position) is not { } region) return null;
        var tracker = exo.Tracker;
        return species => tracker.InCodex(species, region);
    }

    /// <summary>Every signal on it has been analysed.</summary>
    private static bool Done(ScannedBody b) => b.Organics.Values.Count(o => o.Stage >= 3) >= b.BioSignals;

    internal static string ShortName(string system, string body) =>
        body.StartsWith(system, StringComparison.OrdinalIgnoreCase) && body.Length > system.Length ? body[system.Length..].Trim() : body;

    /// <summary>One line per genus: sampled ones as they are, the rest from the prediction, the most valuable first.</summary>
    internal static IReadOnlyList<BioGenusLine> Lines(ScannedBody b, (double X, double Y, double Z)? position = null,
        Func<string, bool>? inCodex = null)
    {
        var ff = b.WasFootfalled == false ? 5 : 1;
        var prediction = b.Prediction;
        var likely = prediction?.Likely.ToList() ?? [];
        var generaKnown = b.Genuses.Count > 0;
        static string Key(string genus) => ExoText.Letters(genus);

        var lines = new List<BioGenusLine>();
        var done = new HashSet<string>(StringComparer.Ordinal);

        // What you have sampled is certain.
        foreach (var o in b.Organics.Values.OrderByDescending(o => o.Stage))
        {
            var genus = o.Genus.Length > 0 ? o.Genus : o.Species.Split(' ')[0];
            if (!done.Add(Key(genus))) continue;
            var value = (EdVektor.Journal.ExobiologyValue.Of(o.Species) ?? 0) * ff;
            lines.Add(new BioGenusLine(genus, SpeciesPart(genus, o.Species) + (o.Stage >= 3 ? " · analysed" : $" · {o.Stage}/3"),
                ChanceText: "", value, Format.CreditsShort(value), IsSampled: true, IsAnalysed: o.Stage >= 3, IsCertain: true, UpToText: "")
            {
                Rarity = ExoRarity.Of(o.Species, position),
                Species = o.Species,
                InCodex = inCodex?.Invoke(o.Species),
            });
        }

        // The rest: the genera the DSS named, or else the prediction's.
        var genera = generaKnown
            ? b.Genuses.Select(g => (Name: g, Key: Key(g)))
            : likely.GroupBy(s => Key(s.Genus)).Select(g => (Name: g.First().Genus, g.Key));
        foreach (var (name, key) in genera)
        {
            if (!done.Add(key)) continue;
            var species = likely.Where(s => Key(s.Genus) == key && !s.Sampled).ToList();
            if (species.Count == 0)
            {
                lines.Add(new BioGenusLine(name, "no species fits", "", 0, "", false, false, false, ""));
                continue;
            }
            var chance = Math.Min(1.0, species.Sum(s => s.Chance ?? 0));
            // Within the genus: each species' share of it.
            double Share(PredictedSpecies s) => generaKnown ? s.Chance ?? 0
                : s.GenusShare ?? (chance > 0 ? (s.Chance ?? 0) / chance : 0);
            var best = species.OrderByDescending(Share).First();
            var share = Share(best);
            var certain = share >= 0.995 && (generaKnown || chance >= 0.995);
            var expected = (long)Math.Round(species.Sum(s => Share(s) * s.Value) * ff);
            var top = species.Max(s => s.Value) * ff;
            var speciesText = certain ? SpeciesPart(name, best.Species)
                : $"{SpeciesPart(name, best.Species)} {Percent(share)}";
            lines.Add(new BioGenusLine(name, speciesText,
                ChanceText: generaKnown ? "" : Percent(chance),
                certain ? best.Value * ff : expected,
                (certain ? "" : "≈ ") + Format.CreditsShort(certain ? best.Value * ff : expected),
                IsSampled: false, IsAnalysed: false, IsCertain: certain,
                UpToText: certain || top <= expected ? "" : "up to " + Format.CreditsShort(top))
            {
                Rarity = ExoRarity.Of(best.Id, position),
                Species = best.Species,
                InCodex = inCodex?.Invoke(best.Species),
            });
        }
        return [.. lines.OrderByDescending(l => l.Value).ThenBy(l => l.Genus, StringComparer.Ordinal)];
    }

    private static string SpeciesPart(string genus, string species)
    {
        var part = species.StartsWith(genus + " ", StringComparison.OrdinalIgnoreCase) ? species[(genus.Length + 1)..] : species;
        return part.Length > 0 ? char.ToUpperInvariant(part[0]) + part[1..] : part;
    }

    private static string Percent(double v) => string.Create(CultureInfo.InvariantCulture, $"{v * 100:0} %");
}

/// <summary>One genus on the Biology overlay.</summary>
/// <param name="Genus">"Bacterium".</param>
/// <param name="SpeciesText">"Aurasus · 2/3", "Informem 64 %", "Vulgaris".</param>
/// <param name="ChanceText">Chance the genus is there at all, before the DSS ("38 %"); empty after.</param>
/// <param name="Value">Credits it pays (sampled or certain) or is expected to pay, ×5 on first footfall.</param>
/// <param name="UpToText">"up to 19.0M CR" when a less likely species pays more.</param>
public sealed record BioGenusLine(string Genus, string SpeciesText, string ChanceText, long Value, string ValueText,
    bool IsSampled, bool IsAnalysed, bool IsCertain, string UpToText)
{
    /// <summary>The species the line is about: the one sampled, or the likeliest of the genus.</summary>
    public string Species { get; init; } = "";

    /// <summary>How rare the species is where you are (EDEXO's data); null when unknown.</summary>
    public RarityTier? Rarity { get; init; }

    /// <summary>In your codex for this region (true), new to it (false), or not known (null).</summary>
    public bool? InCodex { get; init; }

    public bool HasRarity => Rarity is not null;
    public string RarityLetter => Rarity is { } r ? ExoRarity.Letter(r) : "";
    public string RarityTip => Rarity is { } r ? $"{Species}: {r}" : "";
    public bool IsCommon => Rarity == RarityTier.Common;
    public bool IsUncommon => Rarity == RarityTier.Uncommon;
    public bool IsRare => Rarity == RarityTier.Rare;
    public bool IsEpic => Rarity == RarityTier.Epic;
    public bool IsLegendary => Rarity == RarityTier.Legendary;

    /// <summary>New to your codex in this region: logging it pays a codex voucher.</summary>
    public bool IsNewToCodex => InCodex == false;
    public bool IsInCodex => InCodex == true;
    public string CodexTip => InCodex switch
    {
        false => $"{Species} is not in your codex for this region yet",
        true => $"{Species} is already in your codex for this region",
        _ => "",
    };

    public bool HasChance => ChanceText.Length > 0;
    public bool HasUpTo => UpToText.Length > 0;
    public bool IsOpen => !IsSampled;
}
