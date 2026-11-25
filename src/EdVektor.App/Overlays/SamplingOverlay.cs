using Avalonia;

namespace EdVektor.App.Overlays;

/// <summary>
/// The Sampling overlay: the plant you are sampling, the samples taken, how far you are from the nearest earlier
/// sample against the colony range, and a small radar. It shows the same data as Scanners › Exobiology › Sampling
/// (a <see cref="ViewModels.SamplingViewModel"/> on <see cref="Services.SamplingService"/>) with its own layout,
/// Overlays/Layouts/sampling.axaml.
/// </summary>
public static class SamplingOverlay
{
    public const string Key = "sampling";

    public static readonly OverlayDefinition Definition = new(Key, "Sampling",
        "The plant you are sampling: samples taken, how far you are from the earlier ones against the colony range, and a radar.",
        "sampling.axaml", new Point(0.03, 0.70), IconKey: "Icon.Exobiology",
        DefaultModes: [EdVektor.Journal.GameMode.Planet],
        IsEmpty: d => ((ViewModels.SamplingViewModel)d).HasNoSample, HidesWhenEmpty: true);
}
