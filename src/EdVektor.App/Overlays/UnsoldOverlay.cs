using System.ComponentModel;
using Avalonia;
using EdVektor.App.Services;
using EdVektor.App.ViewModels;
using EdVektor.Journal;

namespace EdVektor.App.Overlays;

/// <summary>
/// What the Unsold data overlay shows: what the data you carry is worth, which is lost if your ship is destroyed
/// before you sell it. The total, then cartographic data (Universal Cartographics) and exobiology (Vista Genomics)
/// each with what it holds. The same estimates as the status bar and Commander › Discoveries › Unsold data.
/// Layout: Overlays/Layouts/unsold.axaml.
/// </summary>
public sealed class UnsoldOverlay : ObservableObject
{
    public const string Key = "unsold";

    public static readonly OverlayDefinition Definition = new(Key, "Unsold data",
        "What the data you carry is worth, lost if your ship is destroyed before you sell it: the total, cartographic data and exobiology.",
        "unsold.axaml", new Point(0.03, 0.85), IconKey: "Icon.Cartographic",
        DefaultModes: [EdVektor.Journal.GameMode.Space, EdVektor.Journal.GameMode.Supercruise, EdVektor.Journal.GameMode.Docked, EdVektor.Journal.GameMode.StationMenu],
        IsEmpty: d => ((UnsoldOverlay)d).HasNone, HidesWhenEmpty: true);

    private readonly JournalService _journal;

    public UnsoldOverlay(JournalService journal)
    {
        _journal = journal;
        journal.PropertyChanged += OnJournalChanged;
    }

    private CommanderStatus S => _journal.Commander;

    public bool HasCarto => S.CartographicBodies > 0;
    public bool HasExo => S.ExobiologySamples > 0;
    public bool HasAny => HasCarto || HasExo;
    public bool HasNone => !HasAny;

    /// <summary>"≈ 60.6M CR".</summary>
    public string TotalText => "≈ " + Format.CreditsShort(S.CartographicValue + S.ExobiologyValue);

    public string CartoText => "≈ " + Format.CreditsShort(S.CartographicValue);

    /// <summary>"7 systems · 42 bodies · 12 first discovered".</summary>
    public string CartoDetail =>
        $"{Plural(S.CartographicSystems, "system", "systems")} · {Plural(S.CartographicBodies, "body", "bodies")}"
        + (S.CartographicFirstDiscovered > 0 ? $" · {S.CartographicFirstDiscovered:#,0} first discovered" : "");

    public string ExoText => "≈ " + Format.CreditsShort(S.ExobiologyValue);

    /// <summary>"3 species · 1 first footfall (×5)".</summary>
    public string ExoDetail =>
        Plural(S.ExobiologySamples, "species", "species")
        + (S.ExobiologyFirstFootfall > 0 ? $" · {S.ExobiologyFirstFootfall:#,0} first footfall (×5)" : "");

    private static string Plural(int n, string one, string many) => $"{n:#,0} {(n == 1 ? one : many)}";

    private void OnJournalChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(JournalService.Commander)) return;
        foreach (var n in new[]
                 {
                     nameof(HasCarto), nameof(HasExo), nameof(HasAny), nameof(HasNone), nameof(TotalText), nameof(CartoText),
                     nameof(CartoDetail), nameof(ExoText), nameof(ExoDetail),
                 })
            OnPropertyChanged(n);
    }
}
