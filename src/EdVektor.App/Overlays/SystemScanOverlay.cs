using Avalonia;
using EdVektor.App.Services;
using EdVektor.App.ViewModels;
using EdVektor.Journal;
using EdVektor.Services.Systems;

namespace EdVektor.App.Overlays;

/// <summary>
/// What the System scan overlay shows, kept simple (WeeRuz 2026-11-24): the system you are in, whether you have honked
/// (the discovery scan, which counts the bodies), and bodies scanned of all there are with a bar. Follows
/// <see cref="CurrentSystemService"/>, like Scanners › Exploration. Also whether EDSM and Spansh know the system (and
/// whether EDSM lacks bodies) and who discovered it, from the same cached lookups as the Exploration page; the journal's
/// WasDiscovered on the main star stands in when EDSM has no discoverer. Layout: Overlays/Layouts/system-scan.axaml.
/// </summary>
public sealed class SystemScanOverlay : ObservableObject
{
    public const string Key = "system-scan";

    public static readonly OverlayDefinition Definition = new(Key, "System scan",
        "The system you are in: whether you have honked, how many of its bodies you have scanned, whether EDSM and Spansh know it, and who discovered it.",
        "system-scan.axaml", new Point(0.03, 0.55), IconKey: "Icon.Exploration",
        DefaultModes: [EdVektor.Journal.GameMode.Space, EdVektor.Journal.GameMode.Supercruise, EdVektor.Journal.GameMode.SystemMap, EdVektor.Journal.GameMode.Fss],
        IsEmpty: d => ((SystemScanOverlay)d).HasNoSystem);

    private readonly CurrentSystemService _system;

    public SystemScanOverlay(CurrentSystemService system)
    {
        _system = system;
        system.Changed += Rebuild;
        system.LookupsChanged += Rebuild;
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

    // ---- EDSM, Spansh and the discoverer ----

    private SystemLookup? Lookup => _system.Lookup;
    private RouteStop? Here => _system.Here;
    private EdsmSystem? Edsm => Here is { } h ? Lookup?.Edsm(h) : null;
    private SpanshSystem? Spansh => Here is { SystemAddress: not null } h ? Lookup?.Spansh(h) : null;
    private bool Asking => Here is { } h && Lookup?.IsAsking(h) == true;

    /// <summary>Bodies as far as you know: the honk's count, or what you scanned.</summary>
    private int? KnownBodies => Sys is { } s ? s.BodyCount ?? (s.ScannedCount > 0 ? s.ScannedCount : null) : null;

    /// <summary>"EDSM 7 of 12 bodies", "EDSM Not on EDSM", "EDSM checking…"; empty when EDSM lookups are off. As Next jump.</summary>
    public string EdsmText => Lookup is not { } l || Here is not { } h || !l.EdsmOn ? ""
        : "EDSM " + Edsm switch
        {
            null when l.EdsmGaveUp(h) => "No answer",
            null => Asking ? "checking…" : "waiting",
            { Known: false } => "Not on EDSM",
            { Bodies: 0 } => "No bodies",
            { Bodies: var n } when (KnownBodies ?? Edsm.BodyCount) is { } total && total > n => $"{n} of {total} bodies",
            { Bodies: 1 } => "1 body",
            { Bodies: var n } => $"{n} bodies",
        };

    public bool HasEdsm => HasSystem && EdsmText.Length > 0;

    /// <summary>EDSM lacks the system or some of its bodies (against the honk's count): yellow.</summary>
    public bool IsEdsmMissing => Edsm switch
    {
        { Known: false } or { Bodies: 0 } => true,
        { Bodies: var n } => (KnownBodies ?? Edsm.BodyCount) is { } total && n < total,
        _ => false,
    };

    /// <summary>"Spansh known", "Spansh Not on Spansh", "Spansh checking…"; empty when Spansh lookups are off.</summary>
    public string SpanshText => Lookup is not { } l || Here is not { } h || !l.SpanshOn ? ""
        : "Spansh " + (h.SystemAddress is null ? "no system id" : Spansh switch
        {
            null when l.SpanshGaveUp(h) => "No answer",
            null => Asking ? "checking…" : "waiting",
            { Known: false } => "Not on Spansh",
            _ => "known",
        });

    public bool HasSpansh => HasSystem && SpanshText.Length > 0;
    public bool IsSpanshMissing => Spansh is { Known: false };

    /// <summary>The main star as you scanned it (arrival star, distance 0).</summary>
    private ScannedBody? MainStar => Sys?.Scanned.FirstOrDefault(b => b.IsStar && b.DistanceLs == 0);

    /// <summary>
    /// Who discovered the system, worded as in Next jump: EDSM's discoverer, else the journal's scan of the main star
    /// (you were first, or someone was before you).
    /// </summary>
    public string DiscovererText => Edsm switch
    {
        { Discoverer: { } who } when IsYou => "You (CMDR " + who + ")",
        { Discoverer: { } who } => "CMDR " + who,
        _ when MainStar is { } star => star.FirstDiscovery ? "You" : "Another CMDR",
        { Known: false } when IsSpanshMissing => "Unknown to EDSM and Spansh",
        { Known: false } => "Nobody on record",
        { Known: true, Bodies: > 0 } => "No discoverer on record",
        { Known: true } => "No bodies on record",
        _ => "",
    };

    public bool HasDiscoverer => HasSystem && DiscovererText.Length > 0;
    public bool IsYou => Edsm?.Discoverer is { } who
        ? _system.Commander is { } me && string.Equals(who, me, StringComparison.OrdinalIgnoreCase)
        : MainStar?.FirstDiscovery == true;
    public bool IsOtherPlayer => !IsYou && (Edsm?.Discoverer is not null || MainStar is { FirstDiscovery: false });

    private void Rebuild()
    {
        foreach (var n in new[]
                 {
                     nameof(HasSystem), nameof(HasNoSystem), nameof(EmptyText), nameof(Name), nameof(Honked), nameof(NotHonked),
                     nameof(HonkText), nameof(BodiesText), nameof(Progress), nameof(IsComplete), nameof(EdsmText), nameof(HasEdsm),
                     nameof(IsEdsmMissing), nameof(SpanshText), nameof(HasSpansh), nameof(IsSpanshMissing),
                     nameof(DiscovererText), nameof(HasDiscoverer), nameof(IsYou), nameof(IsOtherPlayer),
                 })
            OnPropertyChanged(n);
    }
}
