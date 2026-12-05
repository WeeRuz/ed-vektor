namespace EdVektor.Journal;

/// <summary>Where you are in a planetary approach, from Status.json's flags.</summary>
public enum ApproachPhase
{
    /// <summary>Not approaching a planet in the ship (no latitude/longitude, in the SRV or on foot).</summary>
    None,
    /// <summary>Supercruise close to a planet, before the glide.</summary>
    OrbitalCruise,
    /// <summary>The glide from orbital cruise down towards the surface.</summary>
    Glide,
    /// <summary>Normal flight near the surface: the part where your thrusters have to stop the ship.</summary>
    Flight,
    Landed,
}

/// <summary>How the ship moves, measured from Status.json over a few seconds.</summary>
/// <param name="VerticalSpeed">Metres a second, negative while you go down.</param>
/// <param name="GroundSpeed">Metres a second over the ground (always positive).</param>
public sealed record ApproachMotion(double VerticalSpeed, double GroundSpeed)
{
    /// <summary>How fast you go down (0 while level or climbing).</summary>
    public double SinkRate => Math.Max(0, -VerticalSpeed);

    /// <summary>The angle of your path below the horizon in degrees: positive going down, negative climbing.</summary>
    public double DescentAngle => Math.Atan2(-VerticalSpeed, Math.Max(GroundSpeed, 0.01)) * 180 / Math.PI;
}

/// <summary>
/// The rules behind the safe line on the Approach overlay (WeeRuz 2026-12-05, option A + learning).
/// <para>Orbital cruise and the glide: the game itself takes over the speed, but it breaks off the glide when you dive
/// too steeply. Players put that window at about <see cref="GlideHardMin"/>–<see cref="GlideHardMax"/>° nose down;
/// with a margin on both sides the safe band is <see cref="GlideSafeMin"/>–<see cref="GlideSafeMax"/>°, aiming at
/// <see cref="GlideBest"/>°.</para>
/// <para>Flight: your thrusters must be able to stop the fall before the ground. With an upward thrust of
/// <c>lift</c> g on a planet of <c>gravity</c> g they brake a fall at <c>(lift − gravity) × 9.81</c> m/s²; we count on
/// only <see cref="Margin"/> of that. From the altitude <c>h</c> the fastest safe sink is then <c>√(2·a·h)</c>.
/// The lift is not in the journal: until the ship has shown more it is <see cref="DefaultLiftG"/> (a cautious
/// guess), then what <see cref="LiftLearner"/> has seen the ship do.</para>
/// </summary>
public static class ApproachRules
{
    public const double G0 = 9.80665;

    public const double GlideHardMin = 5, GlideHardMax = 60;
    public const double GlideSafeMin = 15, GlideSafeMax = 45, GlideBest = 30;

    /// <summary>Upward thrust assumed for a ship that has not shown more yet, in g.</summary>
    public const double DefaultLiftG = 1.6;

    /// <summary>Share of the braking the ship can do that the safe line counts on.</summary>
    public const double Margin = 0.5;

    /// <summary>The safe line never counts on less braking than this (m/s²): a crawl, not a stop.</summary>
    public const double MinBrake = 0.05 * G0;

    /// <summary>Highest sink rate ever called safe (m/s), however high you are.</summary>
    public const double MaxSafeSink = 250;

    /// <summary>The ground speed the safe line counts on when you hover or creep (m/s).</summary>
    public const double MinGroundSpeed = 30;

    public static ApproachPhase Phase(uint flags, uint flags2)
    {
        if ((flags & StatusBits.Landed) != 0) return ApproachPhase.Landed;
        if ((flags & StatusBits.HasLatLong) == 0 || (flags & StatusBits.InSrv) != 0 || (flags & StatusBits.InMainShip) == 0)
            return ApproachPhase.None;
        if ((flags2 & StatusBits.GlideMode) != 0) return ApproachPhase.Glide;
        return (flags & StatusBits.Supercruise) != 0 ? ApproachPhase.OrbitalCruise : ApproachPhase.Flight;
    }

    /// <summary>The braking the safe line counts on, m/s².</summary>
    public static double Brake(double gravityG, double liftG) => Math.Max(MinBrake, (liftG - gravityG) * G0 * Margin);

    /// <summary>The fastest sink (m/s) from which the ship still stops, with the margin, before the ground.</summary>
    public static double SafeSink(double altitude, double gravityG, double liftG) =>
        Math.Min(MaxSafeSink, Math.Sqrt(2 * Brake(gravityG, liftG) * Math.Max(0, altitude)));

    /// <summary>
    /// The safe path down from <paramref name="altitude"/> in flight, keeping <paramref name="groundSpeed"/>: points
    /// (metres ahead, metres up), from where you are to the ground. It steepens nowhere and flattens out at the end.
    /// </summary>
    public static IReadOnlyList<(double X, double H)> SafePath(double altitude, double groundSpeed, double gravityG, double liftG)
    {
        var gs = Math.Max(MinGroundSpeed, groundSpeed);
        var pts = new List<(double, double)> { (0, altitude) };
        double x = 0, h = altitude;
        for (var i = 0; i < 400 && h > 0.5; i++)
        {
            var sink = Math.Max(0.5, SafeSink(h, gravityG, liftG));
            var dt = Math.Max(0.02, h / sink / 25);
            x += gs * dt;
            h = Math.Max(0, h - sink * dt);
            pts.Add((x, h));
        }
        return pts;
    }

    /// <summary>The safe glide line: straight at <see cref="GlideBest"/>° to the ground.</summary>
    public static IReadOnlyList<(double X, double H)> GlidePath(double altitude) =>
        [(0, altitude), (altitude / Math.Tan(GlideBest * Math.PI / 180), 0)];
}

/// <summary>
/// Measures how the ship moves from successive Status.json positions: altitude change for the vertical speed,
/// latitude/longitude change over the planet's radius for the ground speed. Status.json has neither speed nor pitch,
/// so this is the honest way to know your path. Feed it a position a few times a second.
/// Below the glide the game gives the altitude above the ground under you, which jumps with every hill and crater
/// (WeeRuz 2026-12-05: the landing line jumped). So the speeds are the slope of a straight line fitted through
/// every sample of the last <see cref="Window"/> seconds, the newest counting most (<see cref="Recency"/>). Then
/// when the last second's own line leaves it the same way twice running (a real turn, not a bump, which flips back),
/// the old samples are dropped and the new line shows at once. Between turns the shown value follows adaptively (WeeRuz 2026-12-05: "aggressive at first, then tone out"): a big change goes
/// through at once, a small one only by <see cref="MinEase"/> a step, so it is quick to turn and calm when steady.
/// The altitude shown follows the same way (<see cref="Altitude"/>).
/// </summary>
public sealed class ApproachTracker
{
    private readonly record struct Sample(double T, double Lat, double Lon, double Alt, double Radius, bool FromAverage);

    private readonly List<Sample> _samples = [];

    /// <summary>Seconds of history the speeds are fitted over.</summary>
    public const double Window = 4;

    /// <summary>The shortest span that gives a speed.</summary>
    public const double MinSpan = 1.5;

    /// <summary>How far a tiny change moves the shown value a step (0–1).</summary>
    public const double MinEase = 0.3;

    /// <summary>A change this big in m/s (or in metres for the altitude, ×10) goes through at once.</summary>
    public const double FullStep = 20;

    /// <summary>The last second's own line, to see a change of course early.</summary>
    public const double ShortWindow = 1.0;

    /// <summary>When the last second's vertical speed is this far (m/s) from the long fit's, twice running, you turned.</summary>
    public const double TurnAt = 10;

    private int _lastTurn;

    /// <summary>Seconds after which a sample counts half as much in the fit.</summary>
    public const double Recency = 1.5;

    /// <summary>Moves <paramref name="shown"/> towards <paramref name="now"/>: the further off, the bigger the step.</summary>
    public static double Follow(double shown, double now, double fullStep)
    {
        var diff = now - shown;
        var ease = Math.Min(1, MinEase + (1 - MinEase) * Math.Abs(diff) / fullStep);
        return shown + ease * diff;
    }

    /// <summary>An unchanged position is taken again only after this many seconds (the game may not have rewritten it).</summary>
    public const double SameAgain = 2;

    public ApproachMotion? Motion { get; private set; }

    /// <summary>The altitude, eased; null while unknown.</summary>
    public double? Altitude { get; private set; }

    public void Reset()
    {
        _samples.Clear();
        Motion = null;
        Altitude = null;
        _lastTurn = 0;
    }

    /// <summary>A position at <paramref name="seconds"/> (any steady clock); returns the motion, null while unknown.</summary>
    public ApproachMotion? Add(double seconds, SurfacePosition p)
    {
        if (p.Altitude is not { } alt || p.PlanetRadius is not { } radius || radius <= 0)
        {
            Reset();
            return null;
        }
        var fromAverage = (p.Flags & StatusBits.AltitudeFromAverageRadius) != 0;
        // The altitude jumps when the game switches between "above the ground" and "above the average radius".
        if (_samples.Count > 0 && (_samples[^1].FromAverage != fromAverage || seconds < _samples[^1].T)) Reset();
        if (_samples.Count > 0)
        {
            var last = _samples[^1];
            // The same numbers again: most likely the file was not rewritten since, so the time would be wrong.
            if (last.Lat == p.Latitude && last.Lon == p.Longitude && last.Alt == alt && seconds - last.T < SameAgain) return Motion;
            if (seconds - last.T < 0.2) _samples.RemoveAt(_samples.Count - 1);
        }
        _samples.Add(new Sample(seconds, p.Latitude, p.Longitude, alt, radius, fromAverage));
        _samples.RemoveAll(s => s.T < seconds - Window);
        Altitude = Altitude is { } a ? Follow(a, alt, FullStep * 10) : alt;

        // A real change of course: the last second's own line has left the long one, the same way, twice running
        // (a bump in the ground flips back at once). Then forget what came before and follow the new line at once.
        var shortFit = Fit(seconds - ShortWindow, null, 4);
        var longFit = _samples[^1].T - _samples[0].T >= MinSpan && _samples.Count >= 3 ? Fit(double.MinValue, Recency, 3) : null;
        var turn = 0;
        if (shortFit is { } sf && longFit is { } lf && Math.Abs(sf.Vz - lf.Vz) > TurnAt) turn = Math.Sign(sf.Vz - lf.Vz);
        var turned = turn != 0 && turn == _lastTurn;
        _lastTurn = turn;
        (double Vz, double Gs)? raw = longFit ?? shortFit;
        if (turned && shortFit is { } now)
        {
            _samples.RemoveAll(s => s.T < seconds - ShortWindow);
            _lastTurn = 0;
            raw = now;
        }
        if (raw is not { } r)
        {
            Motion = null;
            return null;
        }
        var gs = Math.Max(0, r.Gs);
        Motion = Motion is { } m && !turned
            ? new ApproachMotion(Follow(m.VerticalSpeed, r.Vz, FullStep), Follow(m.GroundSpeed, gs, FullStep))
            : new ApproachMotion(r.Vz, gs);
        return Motion;
    }

    /// <summary>Vertical and ground speed: the line through the samples from <paramref name="from"/> on, weighted to the newest when <paramref name="halfLife"/> is set.</summary>
    private (double Vz, double Gs)? Fit(double from, double? halfLife, int minCount)
    {
        var s = _samples.Where(x => x.T >= from).ToList();
        if (s.Count < minCount || s[^1].T - s[0].T < 0.6) return null;
        var along = new double[s.Count];
        for (var i = 1; i < s.Count; i++)
            along[i] = along[i - 1] + GroundDistance(s[i - 1].Lat, s[i - 1].Lon, s[i].Lat, s[i].Lon, s[i].Radius);
        var times = s.Select(x => x.T).ToArray();
        var now = times[^1];
        double[]? w = halfLife is { } h ? [.. times.Select(t => Math.Pow(0.5, (now - t) / h))] : null;
        return (Slope(times, [.. s.Select(x => x.Alt)], w), Slope(times, along, w));
    }

    /// <summary>The slope of the (weighted) least-squares line through (x, y).</summary>
    public static double Slope(double[] x, double[] y, double[]? w = null)
    {
        w ??= [.. x.Select(_ => 1.0)];
        var sw = w.Sum();
        var mx = x.Select((v, i) => v * w[i]).Sum() / sw;
        var my = y.Select((v, i) => v * w[i]).Sum() / sw;
        double num = 0, den = 0;
        for (var i = 0; i < x.Length; i++)
        {
            num += w[i] * (x[i] - mx) * (y[i] - my);
            den += w[i] * (x[i] - mx) * (x[i] - mx);
        }
        return den > 0 ? num / den : 0;
    }

    /// <summary>Metres along the surface between two points (haversine).</summary>
    public static double GroundDistance(double lat1, double lon1, double lat2, double lon2, double radius)
    {
        const double rad = Math.PI / 180;
        var dLat = (lat2 - lat1) * rad;
        var dLon = (lon2 - lon1) * rad;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(lat1 * rad) * Math.Cos(lat2 * rad) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * radius * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}

/// <summary>
/// Learns how much upward thrust a ship has from how hard it has braked a fall: a ship that slows its sink by
/// <c>d</c> m/s² on a planet of <c>g</c> g pushes up with at least <c>g + d/9.81</c> g. That is a floor of what it can
/// do, never a guess above it. A value only counts when two measurements in a row show it (the smaller is kept),
/// so one jolt in the data teaches nothing. Learn only on planets without air: drag would look like thrust.
/// </summary>
public sealed class LiftLearner
{
    /// <summary>Seconds between the two vertical speeds compared.</summary>
    public const double Span = 3;

    /// <summary>No ship is taken to push up harder than this (g).</summary>
    public const double MaxLiftG = 6;

    private (double T, double Vz)? _prev;
    private double? _pending;

    public void Reset()
    {
        _prev = null;
        _pending = null;
    }

    /// <summary>The motion at <paramref name="seconds"/> in flight; returns a lift (g) the ship has surely shown, or null.</summary>
    public double? Observe(double seconds, ApproachMotion motion, double gravityG)
    {
        if (_prev is not { } prev || seconds < prev.T)
        {
            _prev = (seconds, motion.VerticalSpeed);
            return null;
        }
        var dt = seconds - prev.T;
        if (dt < Span) return null;
        _prev = (seconds, motion.VerticalSpeed);
        if (dt > Span * 2 || prev.Vz > -5 || motion.VerticalSpeed > 0)
        {
            _pending = null;
            return null;
        }
        var decel = (motion.VerticalSpeed - prev.Vz) / dt;
        if (decel < 0.2)
        {
            _pending = null;
            return null;
        }
        var lift = Math.Min(MaxLiftG, gravityG + decel / ApproachRules.G0);
        var sure = _pending is { } p ? Math.Min(p, lift) : (double?)null;
        _pending = lift;
        return sure;
    }
}

/// <summary>What has been learned about each ship's lift, saved between runs.</summary>
public sealed class ShipLiftBook
{
    /// <summary>ShipID → the highest lift (g) the ship has surely shown.</summary>
    public Dictionary<long, double> Lift { get; set; } = [];

    /// <summary>The lift to count on for a ship: what it has shown, or the cautious default.</summary>
    public double For(long? shipId) =>
        shipId is { } id && Lift.TryGetValue(id, out var l) ? Math.Max(l, ApproachRules.DefaultLiftG) : ApproachRules.DefaultLiftG;

    public bool Knows(long? shipId) => shipId is { } id && Lift.TryGetValue(id, out var l) && l > ApproachRules.DefaultLiftG;

    /// <summary>Keeps <paramref name="lift"/> if it is more than known; true when it changed.</summary>
    public bool Learn(long shipId, double lift)
    {
        if (Lift.TryGetValue(shipId, out var known) && known >= lift - 0.01) return false;
        Lift[shipId] = Math.Round(lift, 2);
        return true;
    }
}
