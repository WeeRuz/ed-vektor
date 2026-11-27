using System.ComponentModel;
using EdVektor.App.Services;
using EdVektor.Journal;

namespace EdVektor.App.ViewModels;

/// <summary>
/// The status bar: credits, unsold data, location and what the outside services are doing.
/// The same view model drives every placement; only the layout differs.
/// </summary>
public sealed class StatusBarViewModel : ObservableObject
{
    public StatusBarViewModel(JournalService journal, ApiActivity api)
    {
        Journal = journal;
        Api = api;
        journal.PropertyChanged += OnJournalChanged;
    }

    /// <summary>Page load time and freezes (bottom right of the bar).</summary>
    public TimingViewModel Timing { get; } = new(PerfLog.Instance);

    public JournalService Journal { get; }
    public ApiActivity Api { get; }
    public ApiChannel Eddn => Api.Eddn;
    public IReadOnlyList<ApiChannel> Services => Api.Services;

    private CommanderStatus S => Journal.Commander;

    public string CommanderText => S.Commander is { } c ? "CMDR " + c.ToUpperInvariant() : "NO COMMANDER";
    public string SystemText => S.StarSystem ?? "Unknown system";
    public string ShipText => S.Ship ?? "";

    public string CreditsText => S.Credits is { } c ? Format.Credits(c) : "—";
    public string CreditsShortText => S.Credits is { } c ? Format.CreditsShort(c) : "—";

    public bool HasCartographic => S.CartographicBodies > 0;
    public string CartographicText => HasCartographic ? "≈ " + Format.CreditsShort(S.CartographicValue) : "None";
    public string CartographicDetail =>
        $"{S.CartographicBodies:#,0} {(S.CartographicBodies == 1 ? "body" : "bodies")} in {S.CartographicSystems:#,0} {(S.CartographicSystems == 1 ? "system" : "systems")}";
    public string CartographicTip =>
        $"Unsold cartographic data, estimated value: {Format.Credits(S.CartographicValue)}\n{CartographicDetail}\n" +
        $"First discovered: {S.CartographicFirstDiscovered:#,0} (x2.6) · First mapped: {S.CartographicFirstMapped:#,0}\n\n" +
        "Estimated from your scans with the community's formula; the game pays the exact amount when you sell. " +
        "If another commander sells data for the same body first, the first discovered and first mapped bonuses are lost; " +
        "the journal cannot tell. Lost if the ship is destroyed.";

    public bool HasExobiology => S.ExobiologySamples > 0;
    public string ExobiologyText => HasExobiology ? "≈ " + Format.CreditsShort(S.ExobiologyValue) : "None";
    public string ExobiologyDetail =>
        $"{S.ExobiologySamples:#,0} {(S.ExobiologySamples == 1 ? "sample" : "samples")}" +
        (S.ExobiologyFirstFootfall > 0 ? $", {S.ExobiologyFirstFootfall:#,0} first footfall" : "");
    public string ExobiologyTip =>
        $"Unsold exobiology data, estimated value: {Format.Credits(S.ExobiologyValue)}\n{ExobiologyDetail}\n\n" +
        "Samples from a body nobody had set foot on before count five times (first footfall). " +
        "If another commander sells data from the same body first, the bonus is lost; the journal cannot tell. " +
        "Lost if you die before selling.";

    public string UnsoldTotalTip =>
        $"Estimated value of all unsold data: {Format.Credits(S.CartographicValue + S.ExobiologyValue)}\n" +
        "The game pays the exact amount when you sell.";

    /// <summary>Both kinds of unsold data together.</summary>
    public string UnsoldTotalText => Format.CreditsShort(S.CartographicValue + S.ExobiologyValue);

    private void OnJournalChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(JournalService.Commander)) return;
        foreach (var name in (string[])[nameof(CommanderText), nameof(SystemText), nameof(ShipText), nameof(CreditsText),
                     nameof(CreditsShortText), nameof(HasCartographic), nameof(CartographicText), nameof(CartographicDetail),
                     nameof(CartographicTip), nameof(HasExobiology), nameof(ExobiologyText), nameof(ExobiologyDetail),
                     nameof(ExobiologyTip), nameof(UnsoldTotalText), nameof(UnsoldTotalTip)])
            OnPropertyChanged(name);
    }
}
