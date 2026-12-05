using Avalonia;
using EdVektor.App.Services;
using EdVektor.App.ViewModels;
using EdVektor.Journal;

namespace EdVektor.App.Overlays;

/// <summary>
/// What the Notable bodies overlay shows: the bodies in the system you are in that are worth knowing about, by the
/// rule from Elite Nexus (<see cref="NotableRules"/>, switched on and off in Settings › Notable bodies): the valuable
/// world classes, terraformables, gas giants with life, high value, biological signals, black holes and neutron stars.
/// The last scanned first, each with what it is worth and why it is notable. Layout: Overlays/Layouts/notable-bodies.axaml.
/// </summary>
public sealed class NotableBodiesOverlay : ObservableObject
{
    public const string Key = "notable-bodies";

    /// <summary>Rows the overlay shows at most; the rest are counted in the heading.</summary>
    public const int MaxRows = 8;

    public static readonly OverlayDefinition Definition = new(Key, "Notable bodies",
        "The bodies in the system worth knowing about (Settings › Notable bodies), the last scanned first, with what each is worth and why.",
        "notable-bodies.axaml", new Point(0.03, 0.70), IconKey: "Icon.Body",
        DefaultModes: [EdVektor.Journal.GameMode.Space, EdVektor.Journal.GameMode.Supercruise, EdVektor.Journal.GameMode.Planet, EdVektor.Journal.GameMode.SystemMap, EdVektor.Journal.GameMode.Fss],
        IsEmpty: d => ((NotableBodiesOverlay)d).HasNoBodies, HidesWhenEmpty: true);

    private readonly CurrentSystemService _system;
    private readonly NotableOption _rules;
    private readonly TodoOption? _todo;

    public NotableBodiesOverlay(CurrentSystemService system, NotableOption rules, SystemViewOption view, TodoOption? todo = null)
    {
        _system = system;
        _rules = rules;
        _todo = todo;
        if (todo is not null) todo.Changed += Rebuild;
        system.Changed += Rebuild;
        rules.Changed += Rebuild;
        view.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemViewOption.HighValue)) Rebuild();
        };
        Rebuild();
    }

    public IReadOnlyList<NotableBodyLine> Bodies { get; private set; } = [];
    public bool HasBodies => Bodies.Count > 0;
    public bool HasNoBodies => Bodies.Count == 0;

    public string EmptyText => !_system.IsReady ? "Reading the journal…"
        : _system.Current is null ? "No system yet"
        : "Nothing notable in this system";

    /// <summary>"3", or "8 OF 12" when there are more than fit.</summary>
    public string CountText { get; private set; } = "";

    private void Rebuild()
    {
        var sys = _system.IsReady ? _system.Current : null;
        var all = sys is null ? [] : Lines(sys, _rules.Rules, SystemViewOption.HighValueAt, _todo?.Rules);
        Bodies = [.. all.Take(MaxRows)];
        CountText = all.Count == 0 ? "" : all.Count > MaxRows ? $"{MaxRows} OF {all.Count}" : $"{all.Count}";
        foreach (var n in new[] { nameof(Bodies), nameof(HasBodies), nameof(HasNoBodies), nameof(EmptyText), nameof(CountText) })
            OnPropertyChanged(n);
    }

    /// <summary>Every notable body in <paramref name="sys"/>, the last scanned first.</summary>
    internal static IReadOnlyList<NotableBodyLine> Lines(SystemScan sys, NotableRules rules, long highValueAt, TodoRules? todo = null) =>
    [
        .. sys.Bodies.Values
            // Planets with nothing left to do drop off, when that is chosen.
            .Where(b => !rules.HideWhenDone || todo is null || !b.IsPlanet || !b.IsScanned || todo.HasWork(b))
            .Select(b => (Body: b, Reasons: rules.Reasons(b, highValueAt)))
            .Where(x => x.Reasons.Count > 0)
            // Bodies not scanned yet (known from their signals) count as seen when you last arrived.
            .OrderByDescending(x => x.Body.ScannedAt ?? sys.LastVisit)
            .ThenBy(x => x.Body.BodyId)
            .Select(x => Line(sys, x.Body, x.Reasons)),
    ];

    private static NotableBodyLine Line(SystemScan sys, ScannedBody b, IReadOnlyList<NotableReason> reasons)
    {
        var why = string.Join(", ", reasons.Select(NotableRules.Label));
        if (b.FirstDiscovery) why += " · first discovery";
        var value = b.IsScanned ? b.TotalValue : 0;
        return new NotableBodyLine(BiologyOverlay.ShortName(sys.Name, b.Name), why,
            value > 0 ? (b.BioEstimate > 0 ? "≈ " : "") + Format.CreditsShort(value) : "",
            b.FirstDiscovery, reasons.Contains(NotableReason.HighValue));
    }
}

/// <summary>One body on the Notable bodies overlay.</summary>
/// <param name="Name">"A 2 a" (without the system's name).</param>
/// <param name="ReasonText">"Water world, Terraformable · first discovery".</param>
/// <param name="ValueText">"≈ 4.1M CR": the scan, mapping and exobiology; empty before the body is scanned.</param>
public sealed record NotableBodyLine(string Name, string ReasonText, string ValueText, bool IsFirstDiscovery, bool IsHighValue);
