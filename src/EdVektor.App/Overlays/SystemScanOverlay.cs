using Avalonia;
using EdVektor.App.Services;
using EdVektor.App.ViewModels;
using EdVektor.Journal;

namespace EdVektor.App.Overlays;

/// <summary>
/// What the System scan overlay shows, kept simple (WeeRuz 2026-11-24): the system you are in, whether you have honked
/// (the discovery scan, which counts the bodies), and bodies scanned of all there are with a bar. Follows
/// <see cref="CurrentSystemService"/>, like Scanners › Exploration. Layout: Overlays/Layouts/system-scan.axaml.
/// </summary>
public sealed class SystemScanOverlay : ObservableObject
{
    public const string Key = "system-scan";

    public static readonly OverlayDefinition Definition = new(Key, "System scan",
        "The system you are in: whether you have honked, and how many of its bodies you have scanned.",
        "system-scan.axaml", new Point(0.03, 0.55), IconKey: "Icon.Exploration",
        DefaultModes: [EdVektor.Journal.GameMode.Space, EdVektor.Journal.GameMode.Supercruise, EdVektor.Journal.GameMode.SystemMap, EdVektor.Journal.GameMode.Fss],
        IsEmpty: d => ((SystemScanOverlay)d).HasNoSystem);

    private readonly CurrentSystemService _system;

    public SystemScanOverlay(CurrentSystemService system)
    {
        _system = system;
        system.Changed += Rebuild;
        Rebuild();
    }

    private SystemScan? Sys => _system.IsReady ? _system.Current : null;

    public bool HasSystem => Sys is not null;
    public bool HasNoSystem => Sys is null;
    public string EmptyText => _system.IsReady ? "No system yet" : "Reading the journal…";

    public string Name => Sys?.Name ?? "";

    /// <summary>The discovery scanner has been used here: the game has counted the bodies.</summary>
    public bool Honked => Sys?.BodyCount is not null || Sys?.AllBodiesFound == true;
    public bool NotHonked => !Honked;
    public string HonkText => Honked ? "Yes" : "No";

    /// <summary>"7 / 12", "12 / 12"; before the honk just the bodies scanned so far.</summary>
    public string BodiesText => Sys switch
    {
        null => "",
        { BodyCount: { } n } s => $"{Math.Min(s.ScannedCount, n)} / {n}",
        { } s => $"{s.ScannedCount} / ?",
    };

    /// <summary>0..100 for the bar.</summary>
    public double Progress => Sys is { BodyCount: > 0 and var n } s
        ? Math.Min(1, s.ScannedCount / (double)n!) * 100
        : Sys?.AllBodiesFound == true ? 100 : 0;

    /// <summary>Every body is scanned.</summary>
    public bool IsComplete => Sys?.AllBodiesFound == true || Sys is { BodyCount: { } n } s && s.ScannedCount >= n;

    private void Rebuild()
    {
        foreach (var n in new[]
                 {
                     nameof(HasSystem), nameof(HasNoSystem), nameof(EmptyText), nameof(Name), nameof(Honked), nameof(NotHonked),
                     nameof(HonkText), nameof(BodiesText), nameof(Progress), nameof(IsComplete),
                 })
            OnPropertyChanged(n);
    }
}
