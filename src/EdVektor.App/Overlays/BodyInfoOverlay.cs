using System.Globalization;
using Avalonia;
using EdVektor.App.Services;
using EdVektor.App.ViewModels;
using EdVektor.Journal;

namespace EdVektor.App.Overlays;

/// <summary>
/// What the Body info overlay shows: a short card on one planet, for the approach (WeeRuz 2026-12-05). Its name,
/// surface gravity, signals, temperature and atmosphere, from the scan in <see cref="CurrentSystemService"/>.
/// The planet is the one you have targeted in the game, else the one you are near or on. Layout:
/// Overlays/Layouts/body-info.axaml.
/// </summary>
public sealed class BodyInfoOverlay : ObservableObject
{
    public const string Key = "body-info";

    /// <summary>From this gravity on the number is yellow (take care landing), from <see cref="HeavyG"/> red.</summary>
    public const double HighG = 2.0;
    public const double HeavyG = 3.0;

    public static readonly OverlayDefinition Definition = new(Key, "Body info",
        "A short card on the planet you target or are near: gravity, signals, temperature and atmosphere.",
        "body-info.axaml", new Point(0.03, 0.40), IconKey: "Icon.Body",
        DefaultModes: [GameMode.Space, GameMode.Supercruise, GameMode.Planet, GameMode.SystemMap],
        IsEmpty: d => ((BodyInfoOverlay)d).HasNoBody, HidesWhenEmpty: true);

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly CurrentSystemService _system;
    private readonly JournalService _journal;

    public BodyInfoOverlay(CurrentSystemService system, JournalService journal)
    {
        _system = system;
        _journal = journal;
        system.Changed += Rebuild;
        journal.TargetChanged += Rebuild;
        Rebuild();
    }

    /// <summary>The planet shown; null when nothing is targeted or near.</summary>
    public ScannedBody? Body { get; private set; }

    public bool HasBody => Body is not null;
    public bool HasNoBody => Body is null;
    public string EmptyText => !_system.IsReady ? "Reading the journal…" : "Target a planet";

    /// <summary>"TARGET" or "HERE".</summary>
    public string StatusText { get; private set; } = "";

    /// <summary>The planet's name without the system's ("A 2 a").</summary>
    public string Name { get; private set; } = "";

    /// <summary>"Icy body", "High metal content world"…</summary>
    public string ClassText { get; private set; } = "";

    /// <summary>The planet has no scan yet: only its name is known.</summary>
    public bool NeedsScan => Body is { IsScanned: false };
    public bool IsScanned => Body is { IsScanned: true };

    public bool Landable => Body is { Landable: true };

    /// <summary>"0.42 g", empty before the scan.</summary>
    public string GravityText { get; private set; } = "";
    public bool IsHighG { get; private set; }
    public bool IsHeavyG { get; private set; }

    /// <summary>"182 K".</summary>
    public string TemperatureText { get; private set; } = "";

    /// <summary>"Thin sulphur dioxide", "None".</summary>
    public string AtmosphereText { get; private set; } = "";
    public bool HasAtmosphere => Body is { Atmosphere.Length: > 0 };

    /// <summary>One per signal type on the planet: "BIO 3", "GEO 2"…</summary>
    public IReadOnlyList<BodyInfoSignal> Signals { get; private set; } = [];
    public bool HasSignals => Signals.Count > 0;
    public bool HasNoSignals => Signals.Count == 0;

    private void Rebuild()
    {
        var sys = _system.IsReady ? _system.Current : null;
        var (body, why) = Pick(sys);
        Body = body;
        if (body is null || sys is null)
        {
            StatusText = Name = ClassText = GravityText = TemperatureText = AtmosphereText = "";
            IsHighG = IsHeavyG = false;
            Signals = [];
        }
        else
        {
            StatusText = why;
            Name = BiologyOverlay.ShortName(sys.Name, body.Name);
            ClassText = body.PlanetClass ?? "";
            var g = body.Gravity;
            GravityText = g is { } gv ? gv.ToString(gv < 10 ? "0.00" : "0.0", Inv) + " g" : "";
            IsHeavyG = g >= HeavyG;
            IsHighG = g >= HighG && !IsHeavyG;
            TemperatureText = body.TemperatureK is { } t ? t.ToString("#,0", Inv) + " K" : "";
            AtmosphereText = !body.IsScanned ? "" : body.Atmosphere.Length > 0 ? AtmosphereName(body.Atmosphere) : "None";
            Signals = [.. body.Signals.Where(s => s.Count > 0).Select(s => new BodyInfoSignal(Short(s.Type), s.Count, s.Type == "Biological"))];
        }
        foreach (var n in new[]
                 {
                     nameof(Body), nameof(HasBody), nameof(HasNoBody), nameof(EmptyText), nameof(StatusText), nameof(Name),
                     nameof(ClassText), nameof(NeedsScan), nameof(IsScanned), nameof(Landable), nameof(GravityText), nameof(IsHighG),
                     nameof(IsHeavyG), nameof(TemperatureText), nameof(AtmosphereText), nameof(HasAtmosphere), nameof(Signals),
                     nameof(HasSignals), nameof(HasNoSignals),
                 })
            OnPropertyChanged(n);
    }

    /// <summary>The targeted planet in this system, else the one you are near or on.</summary>
    private (ScannedBody? Body, string Why) Pick(SystemScan? sys)
    {
        if (sys is null) return (null, "");
        var t = _journal.Target;
        if (t.TargetBodyId is { } id && (t.TargetSystem is null || t.TargetSystem == sys.Address)
            && sys.Bodies.TryGetValue(id, out var targeted) && !targeted.IsStar)
            return (targeted, "TARGET");
        if (t.NearBody is { } near
            && sys.Bodies.Values.FirstOrDefault(b => !b.IsStar && string.Equals(b.Name, near, StringComparison.OrdinalIgnoreCase)) is { } here)
            return (here, "HERE");
        return (null, "");
    }

    /// <summary>"thin sulphur dioxide atmosphere" → "Thin sulphur dioxide".</summary>
    internal static string AtmosphereName(string atmosphere)
    {
        var s = atmosphere.Trim();
        if (s.EndsWith(" atmosphere", StringComparison.OrdinalIgnoreCase)) s = s[..^" atmosphere".Length];
        return s.Length == 0 ? "None" : char.ToUpperInvariant(s[0]) + s[1..];
    }

    internal static string Short(string type) => type switch
    {
        "Biological" => "BIO",
        "Geological" => "GEO",
        "Human" => "HUMAN",
        "Guardian" => "GUARDIAN",
        "Thargoid" => "THARGOID",
        "Other" => "OTHER",
        _ => type.ToUpperInvariant(),
    };
}

/// <summary>A signal type on the Body info overlay: "BIO" 3.</summary>
public sealed record BodyInfoSignal(string Label, int Count, bool IsBio)
{
    public string Text => $"{Label} {Count}";
}
