using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Exobiology › Statistics: what you have analysed, sold, lost and still hold, by genus, and which species of the
/// galaxy you have collected.
/// </summary>
public sealed class BioStatisticsViewModel : ObservableObject
{
    private readonly ExobiologyService _service;

    public BioStatisticsViewModel(ExobiologyService service)
    {
        _service = service;
        service.Changed += Rebuild;
        Rebuild();
    }

    public bool IsLoading => !_service.IsReady;
    public bool HasData { get; private set; }
    public bool HasNone => _service.IsReady && !HasData;

    public string AnalysedText { get; private set; } = "";
    public string AnalysedTip { get; private set; } = "";
    public string CollectedText { get; private set; } = "";
    public string EarnedText { get; private set; } = "";
    public string EarnedTip { get; private set; } = "";
    public string BonusText { get; private set; } = "";
    public string UnsoldText { get; private set; } = "";
    public string UnsoldTip { get; private set; } = "";
    public bool HasLost { get; private set; }
    public string LostText { get; private set; } = "";

    public IReadOnlyList<BioRow> Unsold { get; private set; } = [];
    public bool HasUnsold => Unsold.Count > 0;
    public string UnsoldSummary { get; private set; } = "";

    public IReadOnlyList<GenusEarnings> ByGenus { get; private set; } = [];
    public bool HasSales => ByGenus.Count > 0;

    public IReadOnlyList<BioRow> Latest { get; private set; } = [];

    public IReadOnlyList<GenusCollection> Collection { get; private set; } = [];

    private void Rebuild()
    {
        var t = _service.Tracker;
        var analysed = t.Analysed;
        HasData = analysed.Count > 0 || t.Sales.Count > 0;

        var unsold = analysed.Where(r => r.Status == BioStatus.Unsold).ToList();
        var lost = analysed.Where(r => r.Status == BioStatus.Lost).ToList();
        var bonus = t.Sales.Where(s => s.Bonus > 0).ToList();
        var earned = t.Sales.Sum(s => s.Value + s.Bonus);

        // Species analysed or sold (a sale may be of something analysed before the journal starts).
        var done = analysed.Select(r => r.Species).Concat(t.Sales.Select(s => s.Species))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var colours = analysed.Where(r => r.Colour is not null).Select(r => (r.Species, r.Colour!))
            .Concat(t.Sales.Where(s => s.Colour is not null).Select(s => (s.Species, s.Colour!)))
            .GroupBy(x => x.Species, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Item2).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList(),
                StringComparer.OrdinalIgnoreCase);
        var catalogue = ExobiologyValue.AllSpecies;

        AnalysedText = analysed.Count.ToString("#,0", CultureInfo.InvariantCulture);
        AnalysedTip = $"{unsold.Count} unsold · {analysed.Count(r => r.Status == BioStatus.Sold)} sold · {lost.Count} lost";
        CollectedText = $"{catalogue.Count(done.Contains)} / {catalogue.Count}";
        EarnedText = Format.CreditsShort(earned);
        EarnedTip = $"{Format.Credits(earned)} from {t.Sales.Count} species sold at Vista Genomics";
        BonusText = bonus.Count == 0 ? "None yet" : $"{bonus.Count} · {Format.CreditsShort(bonus.Sum(s => s.Bonus))}";
        UnsoldText = "≈ " + Format.CreditsShort(unsold.Sum(r => r.Payout));
        UnsoldTip = unsold.Count == 0 ? "Everything sold" : $"{unsold.Count} species, {unsold.Count(r => r.FirstFootfall)} with the first footfall bonus (×5)";
        HasLost = lost.Count > 0;
        LostText = $"{lost.Count} · {Format.CreditsShort(lost.Sum(r => r.Payout))}";

        Unsold = [.. unsold.AsEnumerable().Reverse().Select(r => new BioRow(r))];
        UnsoldSummary = unsold.Count == 0 ? "Everything sold."
            : $"{unsold.Count} species · ≈ {Format.CreditsShort(unsold.Sum(r => r.Payout))}";

        ByGenus = [.. t.Sales.GroupBy(s => s.Genus, StringComparer.OrdinalIgnoreCase)
            .Select(g => new GenusEarnings(g.Key, g.Count(), g.Sum(s => s.Value + s.Bonus)))
            .OrderByDescending(g => g.Earned)];

        Latest = [.. analysed.AsEnumerable().Reverse().Take(15).Select(r => new BioRow(r))];

        Collection = [.. catalogue.GroupBy(ExobiologyValue.GenusOf)
            .Select(g => new GenusCollection(g.Key, [.. g.Select(s => new SpeciesChip(g.Key, s, done.Contains(s),
                colours.GetValueOrDefault(s) ?? []))]))];

        OnPropertyChanged(string.Empty);
    }
}

/// <summary>An analysed species in a list.</summary>
public sealed class BioRow(BioRecord record)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public BioRecord Record { get; } = record;
    public string Name => Record.Colour is { } c ? $"{Record.Species} · {c}" : Record.Species;
    public string BodyText => Short(Record.Body, Record.System);
    public string BodyTip => Record.System;
    public string WhenText => Record.Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Inv);
    public string PayoutText => Record.BaseValue == 0 && Record.PaidValue is null ? "?" : Format.CreditsShort(Record.Payout);
    public string PayoutTip => Record.Status == BioStatus.Sold
        ? $"Paid {Format.Credits(Record.Payout)}" + (Record.PaidBonus > 0 ? $" (bonus {Format.Credits(Record.PaidBonus.Value)})" : "")
        : Record.FirstFootfall ? $"Base value {Format.Credits(Record.BaseValue)} ×5: nobody had set foot on the body"
        : $"Base value {Format.Credits(Record.BaseValue)}";
    public bool IsFirstFootfall => Record.FirstFootfall;
    public bool IsUnsold => Record.Status == BioStatus.Unsold;
    public bool IsSold => Record.Status == BioStatus.Sold;
    public bool IsLost => Record.Status == BioStatus.Lost;

    /// <summary>"3 a" for "Synuefe XY-Z d1-2 3 a" in the system "Synuefe XY-Z d1-2".</summary>
    private static string Short(string body, string system) =>
        system.Length > 0 && body.StartsWith(system + " ", StringComparison.OrdinalIgnoreCase) ? body[(system.Length + 1)..] : body;
}

/// <summary>What one genus has paid.</summary>
public sealed record GenusEarnings(string Genus, int Count, long Earned)
{
    public string CountText => $"{Count} sold";
    public string EarnedText => Format.CreditsShort(Earned);
}

/// <summary>One genus of the collection, with its species.</summary>
public sealed record GenusCollection(string Genus, IReadOnlyList<SpeciesChip> Species)
{
    public int Have => Species.Count(s => s.IsDone);
    public string CountText => $"{Have}/{Species.Count}";
    public bool IsComplete => Have == Species.Count;
}

/// <summary>A species in the collection: lit once you have analysed it.</summary>
public sealed class SpeciesChip(string genus, string species, bool done, IReadOnlyList<string> colours)
{
    public string Species { get; } = species;
    public bool IsDone { get; } = done;
    public IReadOnlyList<string> Colours { get; } = colours;

    /// <summary>"Tectonicas" for "Stratum Tectonicas"; the whole name when it is its own genus.</summary>
    public string ShortName => Species.StartsWith(genus + " ", StringComparison.OrdinalIgnoreCase) ? Species[(genus.Length + 1)..]
        : Species.EndsWith(" " + genus, StringComparison.OrdinalIgnoreCase) ? Species[..^(genus.Length + 1)] : Species;

    public string Text => Colours.Count > 1 ? $"{ShortName} ×{Colours.Count}" : ShortName;

    public string Tip => $"{Species} · {Format.CreditsShort(ExobiologyValue.Of(Species) ?? 0)}"
        + (IsDone ? Colours.Count > 0 ? "\nColours: " + string.Join(", ", Colours) : "\nAnalysed" : "\nNot analysed yet")
        + (IsDone && Colours.Count > 1 ? "\n×n is how many colours you have" : "");
}
