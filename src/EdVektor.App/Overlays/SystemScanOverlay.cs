using Avalonia;
using EdVektor.App.Services;
using EdVektor.App.ViewModels;
using EdVektor.Journal;
using EdVektor.Services.Alerts;

namespace EdVektor.App.Overlays;

/// <summary>
/// What the System scan overlay shows: the system you are in, how far the scan is (bodies scanned of the discovery
/// scan's count), what the data is worth now and with every planet mapped, firsts and signals, and the bodies worth
/// your time (high value or bio) with whether they are mapped yet. Follows <see cref="CurrentSystemService"/>, the
/// same as Scanners › Exploration. Layout: Overlays/Layouts/system-scan.axaml.
/// </summary>
public sealed class SystemScanOverlay : ObservableObject
{
    public const string Key = "system-scan";

    public static readonly OverlayDefinition Definition = new(Key, "System scan",
        "The system you are in: bodies scanned of all there are, what the data is worth, firsts and signals, and the bodies worth mapping or landing on.",
        "system-scan.axaml", new Point(0.03, 0.55), IconKey: "Icon.Exploration");

    /// <summary>How many bodies worth your time are listed.</summary>
    public const int ListCount = 5;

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

    // ---- Progress ----

    /// <summary>"12 / 20", "All 20", "7 scanned" (no discovery scan yet).</summary>
    public string BodiesText => Sys switch
    {
        null => "",
        { AllBodiesFound: true, BodyCount: { } n } => $"All {n}",
        { BodyCount: { } n } s => $"{Math.Min(s.ScannedCount, n)} / {n}",
        { } s => $"{s.ScannedCount} scanned",
    };

    public string BodiesCaption => Sys switch
    {
        null => "",
        { BodyCount: null } => "honk to count the bodies",
        { AllBodiesFound: true } => "every body found",
        { BodyCount: { } n } s when n > s.ScannedCount => $"{n - s.ScannedCount} left in the FSS",
        _ => "every body found",
    };

    /// <summary>0..100 for the bar.</summary>
    public double Progress => Sys is { BodyCount: > 0 and var n } s
        ? Math.Min(1, s.ScannedCount / (double)n!) * 100
        : Sys?.AllBodiesFound == true ? 100 : 0;

    public bool IsComplete => Sys?.AllBodiesFound == true || Sys is { BodyCount: { } n } s && s.ScannedCount >= n;
    public bool IsCounted => Sys?.BodyCount is not null;

    // ---- Value ----

    public string ValueText => Sys is { } s ? "≈ " + Format.CreditsShort(s.Value) : "";
    public string MappedValueText { get; private set; } = "";
    public bool HasMappedValue => MappedValueText.Length > 0;

    // ---- Firsts and signals ----

    public string FirstsText { get; private set; } = "";
    public bool HasFirsts { get; private set; }
    public string BioText { get; private set; } = "";
    public bool HasBio { get; private set; }
    public string GeoText { get; private set; } = "";
    public bool HasGeo { get; private set; }
    public string OtherText { get; private set; } = "";
    public bool HasOther { get; private set; }

    // ---- Bodies worth your time ----

    public IReadOnlyList<ScanBodyRow> Bodies { get; private set; } = [];
    public bool HasBodies => Bodies.Count > 0;
    public string MoreText { get; private set; } = "";
    public bool HasMore => MoreText.Length > 0;

    private void Rebuild()
    {
        if (Sys is { } s)
        {
            var all = s.ValueIfMapped;
            MappedValueText = all > s.Value ? "≈ " + Format.CreditsShort(all) + " mapped" : "";

            var scanned = s.Scanned.ToList();
            var firsts = scanned.Count(b => b.FirstDiscovery);
            FirstsText = firsts == 1 ? "1 first" : $"{firsts} firsts";
            HasFirsts = firsts > 0;
            var bio = s.Bodies.Values.Sum(b => b.BioSignals);
            BioText = $"{bio} bio";
            HasBio = bio > 0;
            var geo = s.Bodies.Values.Sum(b => b.GeoSignals);
            GeoText = $"{geo} geo";
            HasGeo = geo > 0;
            var other = s.Signals.Count > 0 ? s.Signals.Count : s.NonBodyCount ?? 0;
            OtherText = other == 1 ? "1 signal" : $"{other} signals";
            HasOther = other > 0;

            // Worth your time: high value planets, and planets with life on them. Most valuable first.
            var worth = scanned
                .Where(b => b.IsPlanet && (b.BioSignals > 0 || b.TotalValue >= SystemViewOption.HighValueAt))
                .OrderByDescending(b => b.TotalValue)
                .ToList();
            Bodies = [.. worth.Take(ListCount).Select(b => new ScanBodyRow(b, s.Name))];
            MoreText = worth.Count > ListCount ? $"+{worth.Count - ListCount} more on Exploration" : "";
        }
        else
        {
            MappedValueText = FirstsText = BioText = GeoText = OtherText = MoreText = "";
            HasFirsts = HasBio = HasGeo = HasOther = false;
            Bodies = [];
        }
        foreach (var n in new[]
                 {
                     nameof(HasSystem), nameof(HasNoSystem), nameof(EmptyText), nameof(Name), nameof(BodiesText), nameof(BodiesCaption),
                     nameof(Progress), nameof(IsComplete), nameof(IsCounted), nameof(ValueText), nameof(MappedValueText), nameof(HasMappedValue),
                     nameof(FirstsText), nameof(HasFirsts), nameof(BioText), nameof(HasBio), nameof(GeoText), nameof(HasGeo),
                     nameof(OtherText), nameof(HasOther), nameof(Bodies), nameof(HasBodies), nameof(MoreText), nameof(HasMore),
                 })
            OnPropertyChanged(n);
    }
}

/// <summary>A body worth your time, as a line of the overlay.</summary>
public sealed class ScanBodyRow(ScannedBody body, string system)
{
    /// <summary>"A 3", "B 1 a".</summary>
    public string Name { get; } = AlertWords.BodyShort(body.Name, system);

    /// <summary>"Earth-like world", "Terraformable high metal content world".</summary>
    public string Type { get; } = AlertWords.BodyType(body);

    public string ValueText { get; } = "≈ " + Format.CreditsShort(body.TotalValue);
    public bool IsHighValue { get; } = body.TotalValue >= SystemViewOption.HighValueAt;

    public bool IsMapped { get; } = body.Mapped;
    public bool IsNotMapped => !IsMapped;
    public string MappedText => IsMapped ? "MAPPED" : "MAP";

    public bool IsFirst { get; } = body.FirstDiscovery;
    public bool IsUnmappedByAll { get; } = !body.WasMapped && !body.Mapped;
    public bool HasBio { get; } = body.BioSignals > 0;
    public string BioText { get; } = body.BioSignals > 0 ? $"{body.BioSignals} bio" : "";
    public bool IsLandable { get; } = body.Landable;
}
