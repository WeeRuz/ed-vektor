using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Exobiology › Prediction: the bodies of the system you are in with biological signals, and which species each
/// probably carries, at what chance and value. The model is EDEXO's. "Show unlikely" is saved between runs.
/// </summary>
public sealed class BioPredictionViewModel : ObservableObject
{
    private const string StateFile = "exobiology-prediction.json";

    private readonly CurrentSystemService _system;
    private readonly Action<int>? _openBody;
    private bool _showUnlikely;

    public BioPredictionViewModel(CurrentSystemService system, Action<int>? openBody = null)
    {
        _system = system;
        _openBody = openBody;
        _showUnlikely = SavedState.Load<Saved>(StateFile)?.ShowUnlikely ?? false;
        ToggleUnlikelyCommand = new RelayCommand(() => ShowUnlikely = !ShowUnlikely);
        system.Changed += Rebuild;
        Rebuild();
    }

    private sealed record Saved(bool ShowUnlikely);

    public RelayCommand ToggleUnlikelyCommand { get; }

    /// <summary>Species the model rules out on a soft condition are listed too, dimmed.</summary>
    public bool ShowUnlikely
    {
        get => _showUnlikely;
        set
        {
            if (!Set(ref _showUnlikely, value)) return;
            SavedState.Save(StateFile, new Saved(value));
            Rebuild();
        }
    }

    public bool IsLoading => !_system.IsReady;
    public bool HasBodies => Bodies.Count > 0;
    public bool HasNone => _system.IsReady && Bodies.Count == 0;
    public string NoneText { get; private set; } = "";

    public string SystemText { get; private set; } = "";
    public string BodiesText { get; private set; } = "";
    public string SignalsText { get; private set; } = "";
    public string EstimateText { get; private set; } = "";
    public string EstimateTip { get; private set; } = "";

    public IReadOnlyList<BioBodyCard> Bodies { get; private set; } = [];

    private void Rebuild()
    {
        var sys = _system.Current;
        var bodies = sys is null ? [] : sys.Scanned.Where(b => b.BioSignals > 0).OrderBy(b => b.DistanceLs).ToList();
        Bodies = [.. bodies.Select(b => new BioBodyCard(sys!, b, ShowUnlikely, _openBody))];
        SystemText = sys?.Name ?? "";
        BodiesText = bodies.Count.ToString(CultureInfo.InvariantCulture);
        SignalsText = bodies.Sum(b => b.BioSignals).ToString(CultureInfo.InvariantCulture);
        var estimate = Bodies.Sum(c => c.Estimate);
        var done = bodies.Sum(b => b.BioValue);
        EstimateText = "≈ " + Format.CreditsShort(estimate + done);
        EstimateTip = $"Species not sampled yet ≈ {Format.Credits(estimate)}, sampled ≈ {Format.Credits(done)}. "
            + "Chance × Vista Genomics value, ×5 where nobody has set foot.";
        NoneText = sys is null
            ? "Waiting for the journal to say where you are."
            : sys.Bodies.Values.Any(b => b.BioSignals > 0)
                ? "The bodies with biological signals have not been scanned yet. Scan them in the FSS and the prediction shows up here."
                : "No biological signals found in this system yet. Bodies with biological signals show up here, with the species they probably carry.";
        OnPropertyChanged(string.Empty);
    }
}

/// <summary>One body with biological signals and its predicted species.</summary>
public sealed class BioBodyCard
{
    public BioBodyCard(SystemScan sys, ScannedBody b, bool showUnlikely, Action<int>? openBody)
    {
        Name = b.Name.StartsWith(sys.Name + " ", StringComparison.OrdinalIgnoreCase) ? b.Name[(sys.Name.Length + 1)..] : b.Name;
        FullName = b.Name;
        var p = b.Prediction;
        var analysed = b.Organics.Values.Count(o => o.Stage >= 3);
        SignalsText = b.BioSignals == 1 ? "1 signal" : $"{b.BioSignals} signals";
        ProgressText = analysed > 0 ? $"{analysed} / {b.BioSignals} analysed" : "";
        FactsText = string.Join(" · ", new[]
        {
            b.PlanetClass,
            b.Atmosphere.Length > 0 ? b.Atmosphere : "no atmosphere",
            b.TemperatureK is { } t ? string.Create(CultureInfo.InvariantCulture, $"{t:0} K") : null,
            b.Gravity is { } g ? string.Create(CultureInfo.InvariantCulture, $"{g:0.00} g") : null,
            string.Create(CultureInfo.InvariantCulture, $"{b.DistanceLs:#,0} ls"),
        }.Where(x => !string.IsNullOrEmpty(x)));
        IsFirstFootfall = b.WasFootfalled == false;
        GeneraKnown = b.Genuses.Count > 0;
        GeneraText = GeneraKnown ? "Genera from the DSS: " + string.Join(", ", b.Genuses) : "Map the body (DSS) to learn its genera and sharpen the chances.";
        Estimate = p?.Estimate ?? 0;
        var total = Estimate + b.BioValue;
        EstimateText = "≈ " + Format.CreditsShort(total);
        EstimateTip = $"Sampled ≈ {Format.Credits(b.BioValue)}, not sampled yet ≈ {Format.Credits(Estimate)}" + (IsFirstFootfall ? " (first footfall: ×5)" : "");

        var rows = new List<BioSpeciesRow>();
        if (p is not null)
            foreach (var s in p.Species.Where(s => showUnlikely || !s.Unlikely))
                rows.Add(new BioSpeciesRow(s, b, IsFirstFootfall));
        // Species you have sampled that the model did not list (it should not happen, but the journal wins).
        foreach (var o in b.Organics.Values)
            if (!rows.Any(r => string.Equals(r.Species, o.Species, StringComparison.OrdinalIgnoreCase)))
                rows.Add(BioSpeciesRow.FromSample(o, IsFirstFootfall));
        Species = [.. rows.OrderBy(r => r.Rank).ThenByDescending(r => r.ChanceValue)];
        HasSpecies = Species.Count > 0;
        NoPredictionText = p is null ? "No prediction for this body." : "No species fit this body.";
        OpenCommand = openBody is null ? null : new RelayCommand(() => openBody(b.BodyId));
    }

    public string Name { get; }
    public string FullName { get; }
    public string SignalsText { get; }
    public string ProgressText { get; }
    public bool HasProgress => ProgressText.Length > 0;
    public string FactsText { get; }
    public bool IsFirstFootfall { get; }
    public bool GeneraKnown { get; }
    public string GeneraText { get; }
    public long Estimate { get; }
    public string EstimateText { get; }
    public string EstimateTip { get; }
    public IReadOnlyList<BioSpeciesRow> Species { get; }
    public bool HasSpecies { get; }
    public string NoPredictionText { get; }
    public RelayCommand? OpenCommand { get; }
    public bool CanOpen => OpenCommand is not null;
}

/// <summary>One predicted (or sampled) species on a body.</summary>
public sealed class BioSpeciesRow
{
    private BioSpeciesRow(string species, string genus)
    {
        Species = species;
        Genus = genus;
    }

    public BioSpeciesRow(PredictedSpecies s, ScannedBody b, bool firstFootfall) : this(s.Species, s.Genus)
    {
        var progress = b.Organics.Values.FirstOrDefault(o => string.Equals(o.Species, s.Species, StringComparison.OrdinalIgnoreCase));
        Stage = progress?.Stage ?? 0;
        IsUnlikely = s.Unlikely && Stage == 0;
        ChanceValue = s.Chance ?? 0;
        ChanceText = Stage >= 3 ? "✓" : s.Chance is { } c ? string.Create(CultureInfo.InvariantCulture, $"{c * 100:0.#} %") : "?";
        ChanceTip = Stage > 0 ? StageText(Stage)
            : IsUnlikely ? "Unlikely: " + string.Join(", ", s.Why.Select(w => w.TrimEnd('~')))
            : s.GenusShare is { } gs && !b.Genuses.Any() ? string.Create(CultureInfo.InvariantCulture, $"Chance it is here. If the DSS finds the genus: {gs * 100:0.#} %")
            : "Chance it is here";
        Colour = s.Colour;
        Value = s.Value * (firstFootfall ? 5 : 1);
        ValueText = Format.CreditsShort(Value);
        ValueTip = Format.Credits(s.Value) + (firstFootfall ? " × 5 (first footfall) = " + Format.Credits(Value) : "");
        RangeText = s.MinSampleM is { } m ? $"{m} m" : "";
        Rank = Stage > 0 ? 0 : IsUnlikely ? 2 : 1;
    }

    internal static BioSpeciesRow FromSample(OrganicProgress o, bool firstFootfall)
    {
        var baseValue = ExobiologyValue.Of(o.Species) ?? 0;
        var value = baseValue * (firstFootfall ? 5 : 1);
        return new BioSpeciesRow(o.Species, o.Genus)
        {
            Stage = o.Stage,
            ChanceValue = 1,
            ChanceText = o.Stage >= 3 ? "✓" : "",
            ChanceTip = StageText(o.Stage),
            Value = value,
            ValueText = Format.CreditsShort(value),
            ValueTip = Format.Credits(value),
            Rank = 0,
        };
    }

    private static string StageText(int stage) => stage switch
    {
        1 => "Sampled 1 of 3",
        2 => "Sampled 2 of 3",
        >= 3 => "Analysed",
        _ => "",
    };

    public string Species { get; }
    public string Genus { get; }

    /// <summary>The species on the Elite Dangerous Fandom wiki (its own page, or a search if it has none), to see what it looks like.</summary>
    public string WikiUrl => "https://elite-dangerous.fandom.com/index.php?title=Special:Search&go=Go&search=" + Uri.EscapeDataString(Species);
    public int Stage { get; private init; }
    public bool IsAnalysed => Stage >= 3;
    public bool IsInProgress => Stage is 1 or 2;
    public string StageChip => Stage is 1 or 2 ? $"{Stage}/3" : "";
    public bool IsUnlikely { get; private init; }
    public double ChanceValue { get; private init; }
    /// <summary>Width of the chance bar, 0–60 px.</summary>
    public double BarWidth => Stage > 0 ? 60 : Math.Clamp(ChanceValue, 0, 1) * 60;
    public string ChanceText { get; private init; } = "";
    public string ChanceTip { get; private init; } = "";
    public string? Colour { get; private init; }
    public bool HasColour => Colour is not null;
    public long Value { get; private init; }
    public string ValueText { get; private init; } = "";
    public string ValueTip { get; private init; } = "";
    public string RangeText { get; private init; } = "";
    public int Rank { get; private init; }
}
