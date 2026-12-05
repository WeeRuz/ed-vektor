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
/// guess), then what the ship's own brakings say (<see cref="ShipBrakeBook"/>).</para>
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

    /// <summary>The braking the safe line counts on (m/s²) for a ship that can brake <paramref name="capacity"/> m/s² here.</summary>
    public static double Brake(double capacity) => Math.Max(MinBrake, capacity * Margin);

    /// <summary>The fastest sink (m/s) from which the ship still stops, with the margin, before the ground.</summary>
    public static double SafeSink(double altitude, double gravityG, double liftG) =>
        SafeSink(altitude, (liftG - gravityG) * G0);

    /// <summary>The fastest safe sink (m/s) for a ship that can brake <paramref name="capacity"/> m/s² here.</summary>
    public static double SafeSink(double altitude, double capacity) =>
        Math.Min(MaxSafeSink, Math.Sqrt(2 * Brake(capacity) * Math.Max(0, altitude)));

    /// <summary>
    /// The safe path down from <paramref name="altitude"/> in flight, keeping <paramref name="groundSpeed"/>: points
    /// (metres ahead, metres up), from where you are to the ground. It steepens nowhere and flattens out at the end.
    /// </summary>
    public static IReadOnlyList<(double X, double H)> SafePath(double altitude, double groundSpeed, double gravityG, double liftG) =>
        SafePath(altitude, groundSpeed, (liftG - gravityG) * G0);

    /// <summary>The safe path for a ship that can brake <paramref name="capacity"/> m/s² here.</summary>
    public static IReadOnlyList<(double X, double H)> SafePath(double altitude, double groundSpeed, double capacity)
    {
        var gs = Math.Max(MinGroundSpeed, groundSpeed);
        var pts = new List<(double, double)> { (0, altitude) };
        double x = 0, h = altitude;
        for (var i = 0; i < 400 && h > 0.5; i++)
        {
            var sink = Math.Max(0.5, SafeSink(h, capacity));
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
        // The motion shown stays until the new samples give one, so the overlay does not start "measuring" again.
        if (_samples.Count > 0 && (_samples[^1].FromAverage != fromAverage || seconds < _samples[^1].T))
        {
            _samples.Clear();
            _lastTurn = 0;
            Altitude = null;
        }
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
        if (raw is not { } r) return Motion;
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
/// Sees how hard the ship brakes a fall: the drop in sink rate per second (m/s²) over <see cref="Span"/> seconds.
/// A value only counts when two measurements in a row show it (the smaller is kept), so one jolt in the data teaches
/// nothing. What it returns goes in the ship's <see cref="ShipBrakeBook"/>.
/// </summary>
public sealed class LiftLearner
{
    /// <summary>Seconds between the two vertical speeds compared.</summary>
    public const double Span = 3;

    /// <summary>No braking above this (m/s²) is believed.</summary>
    public const double MaxDecel = 6 * ApproachRules.G0;

    private (double T, double Vz, double Angle)? _prev;
    private (double Decel, double Angle)? _pending;

    public void Reset()
    {
        _prev = null;
        _pending = null;
    }

    /// <summary>
    /// The motion at <paramref name="seconds"/> in flight; returns braking (m/s²) the ship has surely shown, with the
    /// angle of the path as that braking began, or null.
    /// </summary>
    public (double Decel, double Angle)? Observe(double seconds, ApproachMotion motion)
    {
        if (_prev is not { } prev || seconds < prev.T)
        {
            _prev = (seconds, motion.VerticalSpeed, motion.DescentAngle);
            return null;
        }
        var dt = seconds - prev.T;
        if (dt < Span) return null;
        _prev = (seconds, motion.VerticalSpeed, motion.DescentAngle);
        if (dt > Span * 2 || prev.Vz > -5 || motion.VerticalSpeed > 0)
        {
            _pending = null;
            return null;
        }
        var decel = Math.Min(MaxDecel, (motion.VerticalSpeed - prev.Vz) / dt);
        if (decel < 0.2)
        {
            _pending = null;
            return null;
        }
        (double, double)? sure = _pending is { } p ? (Math.Min(p.Decel, decel), p.Angle) : null;
        _pending = (decel, prev.Angle);
        return sure;
    }
}

/// <summary>
/// One braking the ship has shown: on a planet of <paramref name="G"/> g with <paramref name="Atm"/> atm of air,
/// <paramref name="Decel"/> m/s², with the path <paramref name="Angle"/>° below the horizon as the braking began
/// (a steep dive brakes differently from a flat one: other thrusters push, other drag).
/// </summary>
public sealed record BrakeSeen(double G, double Atm, double Decel, double Angle = 45);

/// <summary>
/// What a ship can brake, worked out from its <see cref="ShipBrakeBook"/>: <see cref="LiftG"/> is its upward thrust
/// in g, <see cref="AirG"/> the extra braking a whole atmosphere of air gives (drag), in g per atm.
/// </summary>
public sealed record ShipBrakeModel(double LiftG, double AirG, int Count)
{
    /// <summary>What the brakings themselves showed, before the cautious floor (<see cref="LiftG"/> is never below the default).</summary>
    public double ShownLiftG { get; init; } = ApproachRules.DefaultLiftG;

    public static readonly ShipBrakeModel Default = new(ApproachRules.DefaultLiftG, 0, 0);

    /// <summary>Only this share of the drag is counted on: drag depends on speed and shape we cannot see.</summary>
    public const double AirShare = 0.5;

    /// <summary>The braking (m/s²) the ship can do on a planet of <paramref name="gravityG"/> with <paramref name="atm"/> of air.</summary>
    public double Capacity(double gravityG, double? atm) =>
        (LiftG - gravityG + AirShare * AirG * Math.Max(0, atm ?? 0)) * ApproachRules.G0;

    public bool IsLearned => Count > 0;
}

/// <summary>
/// Every braking each ship has shown, a table per ShipID (WeeRuz 2026-12-05: "it should make tables of what fits"),
/// saved between runs. From the table a straight line works out the ship's thrust and how much air helps:
/// braking + gravity = lift + air·pressure (all in g). With brakings at only one air pressure the air cannot be told
/// from the thrust: then air is taken to give nothing and brakings in air count only <see cref="ThinAirShare"/>
/// (some of them was drag). Brakings in thick air (over <see cref="MaxAtm"/>) are not kept. For each sort of planet
/// (gravity to 0.1 g, air to 0.05 atm, angle to 15°) only the hardest braking is kept: a gentle one says little
/// about what the ship can do. Brakings at an angle like the one you fly now count most (<see cref="AngleWidth"/>).
/// </summary>
public sealed class ShipBrakeBook
{
    public const double MaxAtm = 1.0;
    public const double ThinAirShare = 0.75;
    public const int MaxRows = 80;

    /// <summary>A braking this many degrees off the angle you fly now counts about a third as much.</summary>
    public const double AngleWidth = 20;

    /// <summary>ShipID → its brakings.</summary>
    public Dictionary<long, List<BrakeSeen>> Ships { get; set; } = [];

    /// <summary>Adds a braking; true when the table changed.</summary>
    public bool Add(long shipId, BrakeSeen seen)
    {
        if (seen.Atm > MaxAtm || seen.Decel <= 0) return false;
        if (!Ships.TryGetValue(shipId, out var rows)) Ships[shipId] = rows = [];
        var same = rows.FindIndex(r => Math.Abs(r.G - seen.G) < 0.05 && Math.Abs(r.Atm - seen.Atm) < 0.025 && Math.Abs(r.Angle - seen.Angle) < 7.5);
        var row = seen with
        {
            G = Math.Round(seen.G, 2), Atm = Math.Round(seen.Atm, 3), Decel = Math.Round(seen.Decel, 2), Angle = Math.Round(seen.Angle),
        };
        if (same >= 0)
        {
            if (rows[same].Decel >= row.Decel) return false;
            rows[same] = row;
            return true;
        }
        rows.Add(row);
        if (rows.Count > MaxRows) rows.RemoveAt(0);
        return true;
    }

    /// <summary>What the ship can brake, the brakings at an angle near <paramref name="angle"/> counting most.</summary>
    public ShipBrakeModel For(long? shipId, double? angle = null) =>
        shipId is { } id && Ships.TryGetValue(id, out var rows) && rows.Count > 0 ? Fit(rows, angle) : ShipBrakeModel.Default;

    /// <summary>The ship's thrust and the air's help from its brakings; never less thrust than the cautious default.</summary>
    public static ShipBrakeModel Fit(IReadOnlyList<BrakeSeen> rows, double? angle = null)
    {
        double Y(BrakeSeen r) => r.Decel / ApproachRules.G0 + r.G;
        var w = rows.Select(r => angle is { } a ? Math.Exp(-Math.Pow((r.Angle - a) / AngleWidth, 2)) + 0.05 : 1.0).ToArray();
        double Mean(Func<BrakeSeen, double> f) => rows.Select((r, i) => f(r) * w[i]).Sum() / w.Sum();
        double lift, air = 0;
        var atms = rows.Select(r => r.Atm).ToList();
        if (atms.Max() - atms.Min() >= 0.05 && rows.Count >= 2)
        {
            var x = atms.ToArray();
            var y = rows.Select(Y).ToArray();
            air = ApproachTracker.Slope(x, y, w);
            if (air < 0) air = 0;
            lift = Mean(Y) - air * Mean(r => r.Atm);
        }
        else
            lift = Mean(r => r.Atm > 0 ? r.G + ThinAirShare * r.Decel / ApproachRules.G0 : Y(r));
        return new ShipBrakeModel(Math.Clamp(lift, ApproachRules.DefaultLiftG, 6), Math.Min(air, 20), rows.Count)
        {
            ShownLiftG = Math.Clamp(lift, 0, 6),
        };
    }
}
