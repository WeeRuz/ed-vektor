using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Threading;
using EdVektor.App.Controls;
using EdVektor.App.Services;
using EdVektor.App.ViewModels;
using EdVektor.Journal;

namespace EdVektor.App.Overlays;

/// <summary>
/// The Approach overlay (WeeRuz 2026-12-05, sketch + option "A, learning like C"): a side view of your way down to
/// a planet. Orange is the path you are on, measured from Status.json (altitude and latitude/longitude over a few
/// seconds; the game gives no speed or pitch). Green is the safe path: in orbital cruise and the glide the middle of
/// the glide window, in flight the steepest sink your thrusters can still stop with a margin, from the planet's
/// gravity, its air and what this ship has shown it can brake (<see cref="ShipBrakeBook"/>, saved in
/// <see cref="StateFile"/>). See <see cref="ApproachRules"/>. Layout: Overlays/Layouts/approach.axaml.
/// </summary>
public sealed class ApproachOverlay : ObservableObject
{
    public const string Key = "approach";
    public const string StateFile = "approach-brakes.json";

    public static readonly OverlayDefinition Definition = new(Key, "Approach",
        "Your way down to a planet: the path you are on (orange) against a safe one (green) from its gravity and what your ship has shown it can brake.",
        "approach.axaml", new Point(0.03, 0.30), IconKey: "Icon.Body", DockedByDefault: false,
        DefaultModes: [GameMode.Planet],
        IsEmpty: d => ((ApproachOverlay)d).HasNoApproach, HidesWhenEmpty: true);

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly JournalService _journal;
    private readonly CurrentSystemService _system;
    private readonly ApproachTracker _tracker = new();
    private readonly LiftLearner _learner = new();
    private readonly ShipBrakeBook _book;
    private readonly DispatcherTimer _timer;
    private ApproachPhase _phase;
    private double? _climbingSince;

    /// <summary>Climbing (path above the horizon) this many seconds hides the overlay; going down shows it at once (WeeRuz 2026-12-05).</summary>
    public const double HideAfterClimb = 5;

    public ApproachOverlay(JournalService journal, CurrentSystemService system)
    {
        _journal = journal;
        _system = system;
        _book = SavedState.Load<ShipBrakeBook>(StateFile) ?? new ShipBrakeBook();
        // While you are near a surface this reads Status.json itself, four times a second (the journal reader only
        // once a second): a quicker measure of your path (WeeRuz 2026-12-05). The file is tiny.
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => Tick();
        journal.SurfaceChanged += OnSurface;
        OnSurface();
    }

    /// <summary>
    /// A gap this long (s) in Status.json's position or approach flags is bridged with the last good reading: the game
    /// rewrites the file all the time and a read can catch it half written (WeeRuz 2026-12-05: the overlay vanished
    /// and started measuring again three times in orbital cruise).
    /// </summary>
    public const double Grace = 3;

    private SurfacePosition? _lastGood;
    private double _lastGoodAt;

    private void OnSurface()
    {
        // A lost surface does not stop the clock at once: Tick bridges short gaps and stops it after the grace.
        if (_journal.Surface is not null && !_timer.IsEnabled)
        {
            _timer.Start();
            Tick();
        }
    }

    private bool InApproach => _phase is ApproachPhase.OrbitalCruise or ApproachPhase.Glide or ApproachPhase.Flight;
    public bool HasApproach => InApproach && !Climbing;

    /// <summary>The ship has been climbing for <see cref="HideAfterClimb"/> seconds: it is not approaching.</summary>
    public bool Climbing { get; private set; }
    public bool HasNoApproach => !HasApproach;
    public string EmptyText => "Not near a planet";

    /// <summary>"ORBITAL CRUISE", "GLIDE", "DESCENT".</summary>
    public string PhaseText { get; private set; } = "";
    public bool IsFlight => _phase == ApproachPhase.Flight;
    public bool IsGlideWindow => _phase is ApproachPhase.OrbitalCruise or ApproachPhase.Glide;

    public string BodyText { get; private set; } = "";
    public string AltitudeText { get; private set; } = "";
    public string GravityText { get; private set; } = "";

    /// <summary>From 2 g orange, from 3 g red (the same lines as the high-gravity alert).</summary>
    public bool IsHighG { get; private set; }
    public bool IsHeavyG { get; private set; }

    /// <summary>Your path's angle below the horizon, "32°" ("…" while measuring).</summary>
    public string AngleText { get; private set; } = "";
    /// <summary>The safe angle or band: "15–45°" in the glide window, "≤ 21°" in flight.</summary>
    public string SafeAngleText { get; private set; } = "";

    /// <summary>In flight: "85 m/s" down now, and the safe sink "60 m/s".</summary>
    public string SinkText { get; private set; } = "";
    public string SafeSinkText { get; private set; } = "";

    /// <summary>"OK", "STEEP", "TOO STEEP", "SINKING TOO FAST"…</summary>
    public string VerdictText { get; private set; } = "";
    public bool IsOk { get; private set; }
    public bool IsWarn { get; private set; }
    public bool IsBad { get; private set; }

    /// <summary>"Thrust learned: 2.4 g" or "Thrust not learned yet: counting on 1.6 g".</summary>
    public string LiftText { get; private set; } = "";
    public bool LiftLearned { get; private set; }

    public ApproachPicture? Picture { get; private set; }

    private void Tick()
    {
        var now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        var read = StatusFile.ReadSurface(_journal.Folder) ?? _journal.Surface;
        var readPhase = read is null ? ApproachPhase.None : ApproachRules.Phase(read.Flags, read.Flags2);
        SurfacePosition? s;
        ApproachPhase phase;
        if (readPhase is ApproachPhase.OrbitalCruise or ApproachPhase.Glide or ApproachPhase.Flight or ApproachPhase.Landed)
        {
            s = read;
            phase = readPhase;
            _lastGood = read;
            _lastGoodAt = now;
        }
        else if (_lastGood is { } last && now - _lastGoodAt < Grace)
        {
            // A gap: keep showing what was there; no new sample, so the measuring goes on undisturbed.
            s = null;
            phase = _phase;
            read = last;
        }
        else
        {
            s = read;
            phase = readPhase;
            _lastGood = null;
            if (_journal.Surface is null) _timer.Stop();
        }
        if (phase != _phase)
        {
            _learner.Reset();
            if (phase is ApproachPhase.None or ApproachPhase.Landed) _tracker.Reset();
        }
        _phase = phase;
        var motion = s is not null && InApproach ? _tracker.Add(now, s) : _tracker.Motion;
        s ??= read;
        if (motion is { DescentAngle: < 0 }) _climbingSince ??= now;
        else if (motion is not null || !InApproach) _climbingSince = null;
        Climbing = _climbingSince is { } since && now - since >= HideAfterClimb;

        var body = Body(s?.BodyName);
        var gravity = body?.Gravity;
        var shipId = _journal.Commander.ShipId;
        var atm = body is null ? null : body.Atmosphere.Length == 0 ? 0 : body.PressureAtm;
        if (phase == ApproachPhase.Flight && motion is not null && gravity is { } gl && atm is { } air && shipId is { } id
            && _learner.Observe(now, motion) is { } brake && _book.Add(id, new BrakeSeen(gl, air, brake.Decel, brake.Angle)))
            SavedState.Save(StateFile, _book);

        var model = _book.For(shipId, motion?.DescentAngle);
        LiftLearned = model.IsLearned;
        // Said as what the ship can brake on THIS planet (thrust minus its gravity, plus air): a thrust figure next to
        // the planet's gravity read like a second gravity (WeeRuz 2026-12-05).
        var brakings = $"{model.Count} braking{(model.Count == 1 ? "" : "s")}";
        // Said as time to stop a 100 m/s fall: any figure in g read like a planet's gravity (WeeRuz 2026-12-05).
        var cap = gravity is { } gh ? model.Capacity(gh, atm) : (double?)null;
        var here = cap switch
        {
            null => "?",
            < 0.5 => "hardly at all",
            { } c => "in ≈ " + Math.Min(999.0, 100 / c).ToString("0", Inv) + " s",
        };
        LiftText = !LiftLearned ? $"Stops a 100 m/s fall {here} here · a cautious guess until you brake"
            : model.ShownLiftG < ApproachRules.DefaultLiftG ? $"Stops a 100 m/s fall {here} here · {brakings}, gentle so far"
            : $"Stops a 100 m/s fall {here} here · from {brakings}" + (model.AirG > 0 && atm > 0 ? ", air helps" : "");

        PhaseText = phase switch
        {
            ApproachPhase.OrbitalCruise => "ORBITAL CRUISE",
            ApproachPhase.Glide => "GLIDE",
            ApproachPhase.Flight => "DESCENT",
            _ => "",
        };
        BodyText = s?.BodyName is { } bn && _system.Current is { } sys ? BiologyOverlay.ShortName(sys.Name, bn) : s?.BodyName ?? "";
        var alt = HasApproach ? _tracker.Altitude ?? s?.Altitude ?? 0 : 0;
        AltitudeText = alt >= 10_000 ? (alt / 1000).ToString("0", Inv) + " km"
            : alt >= 1000 ? (alt / 1000).ToString("0.0", Inv) + " km"
            : alt.ToString("0", Inv) + " m";
        GravityText = gravity is { } g ? g.ToString("0.00", Inv) + " g" : "? g";
        IsHeavyG = gravity >= EdVektor.Services.Alerts.GravityAlerts.Extreme;
        IsHighG = gravity >= EdVektor.Services.Alerts.GravityAlerts.Careful && !IsHeavyG;
        AngleText = motion is { } m ? m.DescentAngle.ToString("0", Inv) + "°" : "…";
        SinkText = motion is { } mv ? mv.SinkRate.ToString("0", Inv) + " m/s" : "…";

        string verdict;
        var level = 0; // 0 ok, 1 warn, 2 bad, -1 nothing to say
        IReadOnlyList<(double X, double H)> safe = [];
        double? bandMin = null, bandMax = null;
        if (IsGlideWindow)
        {
            SafeAngleText = $"{ApproachRules.GlideSafeMin:0}–{ApproachRules.GlideSafeMax:0}°";
            SafeSinkText = "";
            safe = alt > 0 ? ApproachRules.GlidePath(alt) : [];
            bandMin = ApproachRules.GlideSafeMin;
            bandMax = ApproachRules.GlideSafeMax;
            var d = motion?.DescentAngle;
            (verdict, level) = d switch
            {
                null => ("MEASURING", -1),
                > ApproachRules.GlideHardMax => ("TOO STEEP", 2),
                > ApproachRules.GlideSafeMax => ("STEEP", 1),
                < ApproachRules.GlideHardMin => ("NOSE DOWN TO DESCEND", -1),
                < ApproachRules.GlideSafeMin => ("SHALLOW", 1),
                _ => ("IN THE WINDOW", 0),
            };
        }
        else if (gravity is { } gf && alt > 0)
        {
            var capacity = model.Capacity(gf, atm);
            var safeSink = ApproachRules.SafeSink(alt, capacity);
            SafeSinkText = safeSink.ToString("0", Inv) + " m/s";
            var gs = motion?.GroundSpeed ?? 0;
            safe = ApproachRules.SafePath(alt, gs, capacity);
            var safeAngle = Math.Atan2(safeSink, Math.Max(ApproachRules.MinGroundSpeed, gs)) * 180 / Math.PI;
            SafeAngleText = "≤ " + safeAngle.ToString("0", Inv) + "°";
            (verdict, level) = motion?.SinkRate switch
            {
                null => ("MEASURING", -1),
                var sink when sink > safeSink => ("SINKING TOO FAST", 2),
                var sink when sink > safeSink * 0.8 => ("CLOSE TO THE LIMIT", 1),
                _ => ("OK", 0),
            };
        }
        else
        {
            SafeAngleText = SafeSinkText = "";
            (verdict, level) = HasApproach ? ("SCAN THE PLANET FOR ITS GRAVITY", -1) : ("", -1);
        }
        VerdictText = verdict;
        IsOk = level == 0;
        IsWarn = level == 1;
        IsBad = level == 2;
        Picture = HasApproach && alt > 0 ? new ApproachPicture(alt, motion?.DescentAngle, safe, bandMin, bandMax) : null;

        foreach (var n in new[]
                 {
                     nameof(HasApproach), nameof(HasNoApproach), nameof(PhaseText), nameof(IsFlight), nameof(IsGlideWindow),
                     nameof(BodyText), nameof(AltitudeText), nameof(GravityText), nameof(IsHighG), nameof(IsHeavyG), nameof(AngleText), nameof(SafeAngleText),
                     nameof(SinkText), nameof(SafeSinkText), nameof(VerdictText), nameof(IsOk), nameof(IsWarn), nameof(IsBad),
                     nameof(LiftText), nameof(LiftLearned), nameof(Picture),
                 })
            OnPropertyChanged(n);
    }

    private ScannedBody? Body(string? name) =>
        name is null || !_system.IsReady || _system.Current is not { } sys ? null
            : sys.Bodies.Values.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));
}
