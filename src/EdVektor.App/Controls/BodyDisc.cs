using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using EdVektor.Journal;

namespace EdVektor.App.Controls;

public enum DiscKind { Planet, Star, WhiteDwarf, Neutron, BlackHole }

/// <summary>
/// How a body is drawn: a picture made from the scan (kind, class colour, bands for gas giants, a halo for an
/// atmosphere, rings), not a photo.
/// </summary>
/// <param name="Landable">You can land on it: drawn with a blue ring around it.</param>
/// <param name="HighValue">Worth a lot to an explorer: drawn with a gold ring outside everything else.</param>
public sealed record BodyLook(DiscKind Kind, Color Color, Color? Atmosphere, bool Bands, bool Rings, Color RingColor, int Seed, bool Landable = false,
    bool HighValue = false)
{
    /// <summary>What the planet's picture is made from (<see cref="PlanetTexture"/>); null for stars.</summary>
    public PlanetSurface? Surface { get; init; }

    public static BodyLook For(ScannedBody b)
    {
        var seed = b.BodyId * 7919 + (int)(b.Mass * 1000 % 997);
        var rings = b.Rings.Any(r => !r.IsBelt);
        var ringColor = b.Rings.FirstOrDefault(r => !r.IsBelt)?.Class switch
        {
            "Icy" => Color.Parse("#C8DCEB"),
            "Rocky" => Color.Parse("#A8957F"),
            "Metal rich" => Color.Parse("#8C7B70"),
            "Metallic" => Color.Parse("#B9A98A"),
            _ => Color.Parse("#A0A8B0"),
        };
        if (b.IsStar)
        {
            var t = b.StarType!;
            var kind = t switch
            {
                "H" or "SupermassiveBlackHole" => DiscKind.BlackHole,
                "N" => DiscKind.Neutron,
                _ when t.StartsWith('D') => DiscKind.WhiteDwarf,
                _ => DiscKind.Star,
            };
            return new BodyLook(kind, StarColor(t), null, false, rings, ringColor, seed);
        }
        var c = (b.PlanetClass ?? "").ToLowerInvariant();
        var gas = c.Contains("giant");
        Color? atmo = b.Atmosphere.Length > 0 && !gas ? AtmosphereColor(b.Atmosphere) : null;
        return new BodyLook(DiscKind.Planet, PlanetColor(c), atmo, gas, rings, ringColor, seed, b.Landable)
        {
            Surface = SurfaceOf(b, c, PlanetColor(c), atmo, seed),
        };
    }

    /// <summary>The surface of a planet from its scan: its class, the air, how cold or hot it is and its materials.</summary>
    internal static PlanetSurface SurfaceOf(ScannedBody b, string c, Color color, Color? air, int seed)
    {
        var style = c switch
        {
            _ when c.Contains("earthlike") => SurfaceStyle.Earthlike,
            _ when c.Contains("water world") => SurfaceStyle.Water,
            _ when c.Contains("ammonia world") => SurfaceStyle.Ammonia,
            _ when c.Contains("giant") => SurfaceStyle.GasGiant,
            _ when c.Contains("rocky ice") => SurfaceStyle.RockyIce,
            _ when c.Contains("icy") => SurfaceStyle.Icy,
            _ when c.Contains("high metal") => SurfaceStyle.HighMetal,
            _ when c.Contains("metal rich") => SurfaceStyle.MetalRich,
            _ => SurfaceStyle.Rocky,
        };
        var temp = b.TemperatureK ?? 200;
        var pressure = b.PressureAtm ?? 0;
        // Thin air a faint rim, a few atmospheres a thick haze.
        var strength = air is null ? 0 : Math.Clamp(0.25 + Math.Log10(Math.Max(pressure, 1e-4) * 100 + 1) * 0.22, 0.2, 1);
        // Ice at the poles of cold rock: further towards the equator the colder it is. Ice worlds are ice all over.
        var cap = style switch
        {
            SurfaceStyle.Rocky or SurfaceStyle.HighMetal or SurfaceStyle.MetalRich or SurfaceStyle.Earthlike
                => temp < 290 ? Math.Clamp((290 - temp) / 700.0, 0.03, 0.2) : 0,
            SurfaceStyle.RockyIce => 0.16,
            _ => 0,
        };
        if (style == SurfaceStyle.Earthlike) cap = Math.Min(cap, 0.1) + 0.05;
        // Hot rock: the low ground glows.
        var lava = style is SurfaceStyle.Rocky or SurfaceStyle.HighMetal or SurfaceStyle.MetalRich && temp > 700
            ? Math.Clamp((temp - 700) / 1200.0, 0.15, 1) : 0;
        var craters = style is not (SurfaceStyle.Earthlike or SurfaceStyle.Water or SurfaceStyle.Ammonia or SurfaceStyle.GasGiant)
            && pressure < 0.1 && lava < 0.6;
        // The materials that colour the ground most.
        Color? tint = null;
        foreach (var (name, _) in b.Materials.Take(3))
        {
            var n = name.ToLowerInvariant();
            if (n == "sulphur") { tint = Color.Parse("#C9B04A"); break; }
            if (n == "iron") { tint = Color.Parse("#9A5A3C"); break; }
        }
        return new PlanetSurface(style, color, air, strength, cap, lava, craters, tint, seed);
    }

    /// <summary>Colour of a planet class (lower case, as the journal names it).</summary>
    public static Color PlanetColor(string c) => Color.Parse(c switch
    {
        _ when c.Contains("earthlike") => "#3C88C2",
        _ when c.Contains("water world") => "#2A5FC4",
        _ when c.Contains("ammonia world") => "#B49A5E",
        _ when c.Contains("water giant") => "#4C80AE",
        _ when c.Contains("water based life") => "#9DBBD2",
        _ when c.Contains("ammonia based life") => "#C7AE80",
        _ when c.Contains("class i gas") => "#D6C29A",
        _ when c.Contains("class ii gas") => "#EAE0C6",
        _ when c.Contains("class iii gas") => "#6C9CD4",
        _ when c.Contains("class iv gas") => "#B27846",
        _ when c.Contains("class v gas") => "#867868",
        _ when c.Contains("helium") => "#D8E1E7",
        _ when c.Contains("rocky ice") => "#AEBAC3",
        _ when c.Contains("icy") => "#D3E6F3",
        _ when c.Contains("high metal") => "#8B694B",
        _ when c.Contains("metal rich") => "#6A5C54",
        _ when c.Contains("rocky") => "#9A8470",
        _ => "#8E959C",
    });

    /// <summary>Colour of a star type (the journal's StarType).</summary>
    public static Color StarColor(string t) => Color.Parse(t switch
    {
        "H" or "SupermassiveBlackHole" => "#C8977A",
        "N" => "#BDF3FF",
        "TTS" or "AeBe" => "#FFB072",
        "MS" or "S" => "#FF8848",
        "C" or "CN" or "CJ" or "CH" or "CHd" or "CS" => "#FF5A38",
        "L" => "#D94E38",
        "T" => "#B0306A",
        "Y" => "#73305E",
        _ when t.StartsWith('D') => "#E6F2FF",
        _ when t.StartsWith('W') => "#9EC6FF",
        _ => t[0] switch
        {
            'O' => "#9BB2FF",
            'B' => "#AEC2FF",
            'A' => "#D2DEFF",
            'F' => "#FBF8FF",
            'G' => "#FFEFAE",
            'K' => "#FFBE68",
            'M' => "#FF7E4E",
            _ => "#FFE6B0",
        },
    });

    /// <summary>The tint of a planet's air as the game shows it at the limb.</summary>
    private static Color AtmosphereColor(string a)
    {
        a = a.ToLowerInvariant();
        return Color.Parse(
            a.Contains("silicate") ? "#E39A5C"
            : a.Contains("metallic") ? "#C98A6E"
            : a.Contains("sulphur") ? "#E6D88A"
            : a.Contains("ammonia") && a.Contains("oxygen") ? "#A8D8E8"
            : a.Contains("ammonia") ? "#D9C27A"
            : a.Contains("methane") ? "#7FE0C8"
            : a.Contains("oxygen") || a.Contains("nitrogen") ? "#8FC8FF"
            : a.Contains("water") ? "#C4E2FF"
            : a.Contains("carbon dioxide") ? "#9CC2F0"
            : a.Contains("neon") ? "#FF9FB8"
            : a.Contains("argon") ? "#B9A6FF"
            : a.Contains("helium") ? "#E6ECF0"
            : "#A8C4E0");
    }
}

/// <summary>
/// Draws one body: a lit sphere in the colours of its kind, with a glow for stars, bands for gas giants, a halo for an
/// atmosphere and its rings; a target frame when <see cref="IsSelected"/>. <see cref="Diameter"/> is the body's own
/// size; the control is a little larger to leave room for rings and glow.
/// </summary>
public sealed class BodyDisc : Avalonia.Controls.Control
{
    public static readonly StyledProperty<BodyLook?> LookProperty =
        AvaloniaProperty.Register<BodyDisc, BodyLook?>(nameof(Look));

    public static readonly StyledProperty<double> DiameterProperty =
        AvaloniaProperty.Register<BodyDisc, double>(nameof(Diameter), 24);

    public static readonly StyledProperty<bool> IsSelectedProperty =
        AvaloniaProperty.Register<BodyDisc, bool>(nameof(IsSelected));

    /// <summary>Room around the body, as a multiple of its diameter.</summary>
    public static readonly StyledProperty<double> FrameProperty =
        AvaloniaProperty.Register<BodyDisc, double>(nameof(Frame), 1.9);

    static BodyDisc()
    {
        AffectsRender<BodyDisc>(LookProperty, DiameterProperty, IsSelectedProperty);
        AffectsMeasure<BodyDisc>(LookProperty, DiameterProperty, FrameProperty);
    }

    public BodyLook? Look { get => GetValue(LookProperty); set => SetValue(LookProperty, value); }
    public double Diameter { get => GetValue(DiameterProperty); set => SetValue(DiameterProperty, value); }
    public bool IsSelected { get => GetValue(IsSelectedProperty); set => SetValue(IsSelectedProperty, value); }
    public double Frame { get => GetValue(FrameProperty); set => SetValue(FrameProperty, value); }

    protected override Size MeasureOverride(Size availableSize)
    {
        var s = Diameter * Frame;
        // A gold ring can reach further than the frame leaves room for (small discs in lists): make room for it.
        if (Look is { HighValue: true } look && look.Kind == DiscKind.Planet) s = Math.Max(s, 2 * OuterRadius(look, Diameter / 2) + 2);
        return new Size(s, s);
    }

    /// <summary>Screen pixels per unit, so a planet's picture is made sharp on high DPI screens.</summary>
    private double _scaling = 1;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
    }

    public override void Render(DrawingContext ctx)
    {
        if (Look is not { } look) return;
        var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var r = Math.Min(Diameter / 2, Math.Min(Bounds.Width, Bounds.Height) / 2);
        if (r <= 0) return;

        switch (look.Kind)
        {
            case DiscKind.BlackHole: DrawBlackHole(ctx, c, r, look); break;
            case DiscKind.Neutron or DiscKind.WhiteDwarf: DrawJetStar(ctx, c, r, look, Math.Max(Bounds.Width, Bounds.Height) / 2); break;
            case DiscKind.Star: DrawStar(ctx, c, r, look); break;
            default: DrawPlanet(ctx, c, r, look); break;
        }

        if (IsSelected) DrawTargetFrame(ctx, c, Math.Min(Bounds.Width, Bounds.Height) / 2 - 1);
    }

    // ---- Stars ------------------------------------------------------------------------------

    private static void DrawStar(DrawingContext ctx, Point c, double r, BodyLook look)
    {
        // Corona, then the photosphere: white-hot in the middle, the star's colour at the limb.
        const double glow = 1.75;
        ctx.DrawEllipse(Radial(0.5, 0.5, 0.5, (0, WithA(look.Color, 0)), (1 / glow, WithA(look.Color, 150)),
                (0.62, WithA(look.Color, 60)), (1, WithA(look.Color, 0))),
            null, c, r * glow, r * glow);
        if (look.Rings) DrawRings(ctx, c, r, look.RingColor, front: false);
        ctx.DrawEllipse(Radial(0.45, 0.42, 0.62, (0, Colors.White), (0.45, Mix(look.Color, Colors.White, 0.55)),
                (1, Shade(look.Color, 0.82))),
            null, c, r, r);
        if (look.Rings) DrawRings(ctx, c, r, look.RingColor, front: true);
    }

    /// <summary>The blue-violet of the jets of neutron stars and white dwarfs.</summary>
    private static readonly Color JetColor = Color.Parse("#7E8CFF");

    /// <summary>
    /// Neutron stars and white dwarfs: a small hot core with two jets. As in the game the jets are narrow cones that start
    /// at a point in the star and widen. A white dwarf keeps its wide glow; a neutron star's glow is tight.
    /// </summary>
    private static void DrawJetStar(DrawingContext ctx, Point c, double r, BodyLook look, double reach)
    {
        var neutron = look.Kind == DiscKind.Neutron;
        var glow = neutron ? 0.9 : 2.4;
        var core = r * (neutron ? 0.22 : 0.4);
        ctx.DrawEllipse(Radial(0.5, 0.5, 0.5, (0, WithA(look.Color, neutron ? 220 : 170)), (0.3, WithA(look.Color, neutron ? 80 : 110)),
                (0.62, WithA(look.Color, neutron ? 20 : 45)), (1, WithA(look.Color, 0))),
            null, c, r * glow, r * glow);
        DrawJets(ctx, c, Math.Max(reach, r * 1.2), Math.Max(1, r * 0.06));
        ctx.DrawEllipse(Radial(0.45, 0.45, 0.6, (0, Colors.White), (0.7, Mix(look.Color, Colors.White, 0.6)), (1, look.Color)),
            null, c, core, core);
    }

    /// <summary>Two cones from the centre, 5 degrees wide on each side, brightest at the star, a faint wider haze around them.</summary>
    private static void DrawJets(DrawingContext ctx, Point c, double length, double width0)
    {
        var tilt = Matrix.CreateTranslation(-c.X, -c.Y) * Matrix.CreateRotation(Math.PI / 12) * Matrix.CreateTranslation(c.X, c.Y);
        using (ctx.PushTransform(tilt))
        {
            foreach (var up in new[] { true, false })
            {
                Cone(ctx, c, length, 9, width0, up, 45);
                Cone(ctx, c, length, 5, width0 * 0.5, up, 210);
            }
        }
    }

    private static void Cone(DrawingContext ctx, Point c, double length, double halfDegrees, double width0, bool up, int alpha)
    {
        var half = Math.Tan(halfDegrees * Math.PI / 180) * length;
        var dir = up ? -1 : 1;
        var g = new StreamGeometry();
        using (var gc = g.Open())
        {
            gc.BeginFigure(new Point(c.X - width0, c.Y), true);
            gc.LineTo(new Point(c.X - half - width0, c.Y + dir * length));
            gc.LineTo(new Point(c.X + half + width0, c.Y + dir * length));
            gc.LineTo(new Point(c.X + width0, c.Y));
            gc.EndFigure(true);
        }
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0.5, up ? 1 : 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0.5, up ? 0 : 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(WithA(Mix(JetColor, Colors.White, 0.5), alpha), 0),
                new GradientStop(WithA(JetColor, alpha * 2 / 3), 0.25),
                new GradientStop(WithA(JetColor, alpha / 4), 0.7),
                new GradientStop(WithA(JetColor, 0), 1),
            },
        };
        ctx.DrawGeometry(brush, null, g);
    }

    /// <summary>
    /// A black hole as the game shows it: no accretion disc, only bent light. A black shadow, the stars behind it pulled
    /// into short arcs around its edge, a darkened zone, a thin Einstein ring and a faint haze; a lensed band of light
    /// crosses it.
    /// </summary>
    private static void DrawBlackHole(DrawingContext ctx, Point c, double r, BodyLook look)
    {
        var shadow = r * 0.62;
        var ring = r * 1.35;
        var tint = look.Color;
        // Haze of bent starlight, out past the ring.
        ctx.DrawEllipse(Radial(0.5, 0.5, 0.5, (0.3, WithA(tint, 60)), (0.6, WithA(tint, 45)), (0.75, WithA(tint, 25)), (1, WithA(tint, 0))),
            null, c, r * 2.2, r * 2.2);
        // Inside the ring the sky is darker.
        ctx.DrawEllipse(Radial(0.5, 0.5, 0.5, (0, WithA(Color.Parse("#050608"), 230)), (0.8, WithA(Color.Parse("#0A0B0E"), 170)),
                (1, WithA(Color.Parse("#0A0B0E"), 0))),
            null, c, ring, ring);
        // A band of the galaxy, lensed into a streak across the middle.
        var band = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(WithA(Color.Parse("#E06A5A"), 0), 0), new GradientStop(WithA(Color.Parse("#E06A5A"), 140), 0.5),
                new GradientStop(WithA(Color.Parse("#E06A5A"), 0), 1),
            },
        };
        ctx.DrawEllipse(band, null, c, ring * 0.95, Math.Max(0.6, r * 0.025));
        // The Einstein ring: a soft glow and a thin line.
        ctx.DrawEllipse(null, new Pen(new SolidColorBrush(WithA(tint, 50)), Math.Max(1.5, r * 0.12)), c, ring, ring);
        ctx.DrawEllipse(null, new Pen(new SolidColorBrush(WithA(Mix(tint, Colors.White, 0.4), 130)), Math.Max(0.8, r * 0.015)), c, ring, ring);
        // Stars behind it, pulled into arcs hugging the shadow.
        if (r >= 10)
        {
            var rnd = new Random(look.Seed);
            var n = (int)Math.Clamp(r * 0.9, 8, 90);
            for (var i = 0; i < n; i++)
            {
                var a = rnd.NextDouble() * Math.PI * 2;
                var d = shadow * (1.02 + Math.Pow(rnd.NextDouble(), 3) * 0.4);
                var len = (0.04 + rnd.NextDouble() * 0.12) * (shadow * 1.6 / d);
                var alpha = (int)(50 + rnd.NextDouble() * 130);
                var g = new StreamGeometry();
                using (var gc = g.Open())
                {
                    gc.BeginFigure(new Point(c.X + d * Math.Cos(a), c.Y + d * Math.Sin(a)), false);
                    gc.ArcTo(new Point(c.X + d * Math.Cos(a + len), c.Y + d * Math.Sin(a + len)), new Size(d, d), 0, false, SweepDirection.Clockwise);
                    gc.EndFigure(false);
                }
                ctx.DrawGeometry(null, new Pen(new SolidColorBrush(WithA(Mix(tint, Colors.White, 0.7), alpha)), Math.Max(0.7, r * 0.012),
                    lineCap: PenLineCap.Round), g);
            }
        }
        // The shadow itself.
        ctx.DrawEllipse(new SolidColorBrush(Color.Parse("#000000")), null, c, shadow, shadow);
    }

    // ---- Planets ----------------------------------------------------------------------------

    /// <summary>How far from the centre a planet's drawing reaches: its air, or its landable ring.</summary>
    public static double OuterRadius(BodyLook look, double r)
    {
        var reach = InnerReach(look, r);
        return look.HighValue ? GoldRadius(reach, r) + GoldWidth(r) / 2 : reach;
    }

    /// <summary>How far the planet reaches without its gold ring.</summary>
    private static double InnerReach(BodyLook look, double r)
    {
        if (look.Landable)
            return r + (look.Atmosphere is null ? Math.Max(2.5, r * 0.2) : Math.Max(3.5, r * 0.3)) + Math.Clamp(r * 0.09, 1.3, 3) / 2;
        return look.Atmosphere is null ? r : r * 1.1;
    }

    private static double GoldWidth(double r) => Math.Clamp(r * 0.12, 1.6, 3.5);
    private static double GoldRadius(double reach, double r) => reach + Math.Max(2.5, r * 0.15) + GoldWidth(r) / 2;

    private static readonly IBrush GoldGlow = new SolidColorBrush(Color.FromArgb(70, 0xE8, 0xC2, 0x5A));
    private static readonly IBrush Gold = new SolidColorBrush(Color.FromArgb(0xF2, 0xE8, 0xC2, 0x5A));

    private void DrawPlanet(DrawingContext ctx, Point c, double r, BodyLook look)
    {
        if (look.Atmosphere is { } atmo)
            ctx.DrawEllipse(Radial(0.5, 0.5, 0.5, (0.78, WithA(atmo, 0)), (0.84, WithA(atmo, 140)), (1, WithA(atmo, 0))),
                null, c, r * 1.22, r * 1.22);

        if (look.Rings) DrawRings(ctx, c, r, look.RingColor, front: false);

        var picture = look.Surface is { } surface ? PlanetTexture.Get(surface, PlanetTexture.SizeFor(r * 2 * _scaling), InvalidateVisual) : null;
        if (picture is not null)
            ctx.DrawImage(picture, new Rect(c.X - r, c.Y - r, r * 2, r * 2));
        else
        {
        var disc = new EllipseGeometry(new Rect(c.X - r, c.Y - r, r * 2, r * 2));
        using (ctx.PushGeometryClip(disc))
        {
            ctx.DrawEllipse(new SolidColorBrush(look.Color), null, c, r, r);
            if (look.Bands) DrawBands(ctx, c, r, look);
            else DrawSurface(ctx, c, r, look);
            // Light from the upper left; the night side falls off to near black.
            ctx.DrawEllipse(Radial(0.32, 0.28, 0.95, (0, WithA(Colors.White, 70)), (0.35, WithA(Colors.White, 0)),
                    (0.7, WithA(Colors.Black, 90)), (1, WithA(Colors.Black, 230))),
                null, c, r, r);
        }
        }

        if (look.Atmosphere is { } a2)
            ctx.DrawEllipse(null, new Pen(new SolidColorBrush(WithA(a2, 110)), Math.Max(0.8, r * 0.05)), c, r, r);

        if (look.Rings) DrawRings(ctx, c, r, look.RingColor, front: true);

        // Landable: a clear blue ring just outside the body (and its air).
        if (look.Landable)
        {
            var gap = look.Atmosphere is null ? Math.Max(2.5, r * 0.2) : Math.Max(3.5, r * 0.3);
            ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Color.Parse("#E64DA6FF")), Math.Clamp(r * 0.09, 1.3, 3)), c, r + gap, r + gap);
        }

        // High value: a gold ring outside everything, with a soft glow, so it is seen at a glance in every view.
        if (look.HighValue)
        {
            var gr = GoldRadius(InnerReach(look, r), r);
            var w = GoldWidth(r);
            ctx.DrawEllipse(null, new Pen(GoldGlow, w * 2.6), c, gr, gr);
            ctx.DrawEllipse(null, new Pen(Gold, w), c, gr, gr);
        }
    }

    /// <summary>Gas giants: soft horizontal bands, slightly different for every body.</summary>
    private static void DrawBands(DrawingContext ctx, Point c, double r, BodyLook look)
    {
        var rnd = new Random(look.Seed);
        var y = c.Y - r;
        while (y < c.Y + r)
        {
            var h = r * (0.08 + rnd.NextDouble() * 0.22);
            var tone = rnd.NextDouble() < 0.5 ? Shade(look.Color, 0.78 + rnd.NextDouble() * 0.12) : Mix(look.Color, Colors.White, 0.12 + rnd.NextDouble() * 0.2);
            ctx.DrawRectangle(new SolidColorBrush(WithA(tone, 150)), null, new Rect(c.X - r, y, r * 2, h));
            y += h + r * rnd.NextDouble() * 0.12;
        }
    }

    /// <summary>Solid bodies: a few soft patches so they do not look like flat discs.</summary>
    private static void DrawSurface(DrawingContext ctx, Point c, double r, BodyLook look)
    {
        var rnd = new Random(look.Seed);
        for (var i = 0; i < 5; i++)
        {
            var px = c.X + (rnd.NextDouble() - 0.5) * r * 1.6;
            var py = c.Y + (rnd.NextDouble() - 0.5) * r * 1.6;
            var pr = r * (0.2 + rnd.NextDouble() * 0.35);
            var tone = rnd.NextDouble() < 0.6 ? Shade(look.Color, 0.75) : Mix(look.Color, Colors.White, 0.25);
            ctx.DrawEllipse(Radial(0.5, 0.5, 0.5, (0, WithA(tone, 120)), (1, WithA(tone, 0))), null, new Point(px, py), pr, pr * 0.8);
        }
    }

    /// <summary>The ring system, tilted. The back half is drawn before the body, the front half after.</summary>
    private static void DrawRings(DrawingContext ctx, Point c, double r, Color color, bool front)
    {
        var m = Matrix.CreateTranslation(-c.X, -c.Y) * Matrix.CreateRotation(-Math.PI / 10) * Matrix.CreateTranslation(c.X, c.Y);
        using var t = ctx.PushTransform(m);
        using var clip = ctx.PushClip(front
            ? new Rect(c.X - r * 3, c.Y, r * 6, r * 3)
            : new Rect(c.X - r * 3, c.Y - r * 3, r * 6, r * 3));
        ctx.DrawEllipse(null, new Pen(new SolidColorBrush(WithA(color, 120)), r * 0.28), c, r * 1.62, r * 0.42);
        ctx.DrawEllipse(null, new Pen(new SolidColorBrush(WithA(color, 200)), Math.Max(0.7, r * 0.06)), c, r * 1.78, r * 0.47);
        ctx.DrawEllipse(null, new Pen(new SolidColorBrush(WithA(color, 90)), Math.Max(0.5, r * 0.04)), c, r * 1.42, r * 0.36);
    }

    // ---- Selection --------------------------------------------------------------------------

    /// <summary>Four corner brackets, like the app's logo.</summary>
    private void DrawTargetFrame(DrawingContext ctx, Point c, double h)
    {
        IBrush brush = this.TryFindResource("AccentBrush", out var b) && b is IBrush ib ? ib : Brushes.Cyan;
        var pen = new Pen(brush, 1.4, lineCap: PenLineCap.Square);
        var k = Math.Max(5, h * 0.32);
        foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
        {
            var corner = new Point(c.X + sx * h, c.Y + sy * h);
            ctx.DrawLine(pen, corner, new Point(corner.X - sx * k, corner.Y));
            ctx.DrawLine(pen, corner, new Point(corner.X, corner.Y - sy * k));
        }
    }

    // ---- Helpers ----------------------------------------------------------------------------

    private static RadialGradientBrush Radial(double cx, double cy, double radius, params (double Offset, Color Color)[] stops)
    {
        var brush = new RadialGradientBrush
        {
            Center = new RelativePoint(cx, cy, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(cx, cy, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(radius, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(radius, RelativeUnit.Relative),
        };
        foreach (var (o, col) in stops) brush.GradientStops.Add(new GradientStop(col, o));
        return brush;
    }

    private static Color WithA(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);
    private static Color WithA(Color c, int a) => WithA(c, (byte)Math.Clamp(a, 0, 255));

    private static Color Shade(Color c, double k) =>
        Color.FromRgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));

    private static Color Mix(Color a, Color b, double t) =>
        Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}

/// <summary>A sparse field of faint stars behind a body picture. The same field every time for the same seed.</summary>
public sealed class StarField : Avalonia.Controls.Control
{
    public static readonly StyledProperty<int> SeedProperty = AvaloniaProperty.Register<StarField, int>(nameof(Seed), 7);

    static StarField() => AffectsRender<StarField>(SeedProperty);

    public int Seed { get => GetValue(SeedProperty); set => SetValue(SeedProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        var rnd = new Random(Seed);
        var n = (int)(Bounds.Width * Bounds.Height / 900);
        for (var i = 0; i < n; i++)
        {
            var x = rnd.NextDouble() * Bounds.Width;
            var y = rnd.NextDouble() * Bounds.Height;
            var a = (byte)(40 + rnd.Next(150));
            var s = rnd.NextDouble() < 0.08 ? 1.3 : 0.7;
            ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(a, 220, 235, 255)), null, new Point(x, y), s, s);
        }
    }
}

/// <summary>
/// The part of an orbit ring that one strip column draws. The ring runs from the middle of one column to the middle of
/// another (twin planets, or stars that circle each other) and passes behind the columns between them.
/// </summary>
/// <param name="Left">Where the ring's left end is, measured from this column's left edge (negative: further left).</param>
/// <param name="Width">From the left end to the right end.</param>
/// <param name="Height">Half the ring's height, as a part of the column's drawing height.</param>
/// <param name="Hole">This column's body is an end of the ring: leave a gap round it.</param>
public sealed record RingSlice(double Left, double Width, double Height, bool Hole);

/// <summary>
/// Orbit rings behind a strip column: twin planets, and stars that circle each other. The line stops 5 px short of
/// the bodies at its ends and passes behind the ones between.
/// </summary>
public sealed class OrbitRings : Avalonia.Controls.Control
{
    public static readonly StyledProperty<IReadOnlyList<RingSlice>?> RingsProperty =
        AvaloniaProperty.Register<OrbitRings, IReadOnlyList<RingSlice>?>(nameof(Rings));
    public static readonly StyledProperty<double> ExtendLeftProperty = AvaloniaProperty.Register<OrbitRings, double>(nameof(ExtendLeft));
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<OrbitRings, IBrush?>(nameof(Stroke));
    public static readonly StyledProperty<BodyLook?> LookProperty = AvaloniaProperty.Register<OrbitRings, BodyLook?>(nameof(Look));
    public static readonly StyledProperty<double> DiameterProperty = AvaloniaProperty.Register<OrbitRings, double>(nameof(Diameter));

    /// <summary>The line stops this far short of a body's edge.</summary>
    private const double Gap = 5;

    static OrbitRings() => AffectsRender<OrbitRings>(RingsProperty, ExtendLeftProperty, StrokeProperty, LookProperty, DiameterProperty);

    public IReadOnlyList<RingSlice>? Rings { get => GetValue(RingsProperty); set => SetValue(RingsProperty, value); }

    /// <summary>The gap before this column (left margin) that the ring also has to cross.</summary>
    public double ExtendLeft { get => GetValue(ExtendLeftProperty); set => SetValue(ExtendLeftProperty, value); }

    /// <summary>The line's brush: the same as the orbit line through the strip.</summary>
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    /// <summary>The body in this column, so the line breaks off before it.</summary>
    public BodyLook? Look { get => GetValue(LookProperty); set => SetValue(LookProperty, value); }
    public double Diameter { get => GetValue(DiameterProperty); set => SetValue(DiameterProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        if (Rings is not { Count: > 0 } rings) return;
        var w = Bounds.Width;
        var h = Bounds.Height;
        var area = new RectangleGeometry(new Rect(-ExtendLeft, 0, w + ExtendLeft, h));
        var p = new Point(w / 2, h / 2);
        var r = Diameter / 2;
        var hole = (Look is { } look ? BodyDisc.OuterRadius(look, r) : r) + Gap;
        Geometry withHole = new CombinedGeometry(GeometryCombineMode.Exclude, area,
            new EllipseGeometry(new Rect(p.X - hole, p.Y - hole, hole * 2, hole * 2)));
        var pen = new Pen(Stroke ?? Brushes.Gray, 1);
        foreach (var ring in rings)
            using (ctx.PushGeometryClip(ring.Hole ? withHole : area))
                ctx.DrawGeometry(null, pen, Ring(new Point(ring.Left + ring.Width / 2, h / 2), ring.Width / 2, h * ring.Height));
    }

    /// <summary>
    /// A squarish ellipse (a superellipse), so that the line runs nearly straight into the middle of each body
    /// instead of curving round its edge.
    /// </summary>
    internal static StreamGeometry Ring(Point c, double rx, double ry)
    {
        const double n = 3;
        var g = new StreamGeometry();
        using var gc = g.Open();
        for (var i = 0; i <= 180; i++)
        {
            var t = i * Math.PI / 90;
            double Pow(double v) => Math.Sign(v) * Math.Pow(Math.Abs(v), 2 / n);
            var pt = new Point(c.X + rx * Pow(Math.Cos(t)), c.Y + ry * Pow(Math.Sin(t)));
            if (i == 0) gc.BeginFigure(pt, false);
            else gc.LineTo(pt);
        }
        gc.EndFigure(true);
        return g;
    }
}

/// <summary>
/// The rings down the side of the rows view: from one row's star to another's, for stars that circle each other.
/// Drawn under the rows; it reads where the rows ended up from <see cref="Rows"/>.
/// </summary>
public sealed class StarRowRings : Avalonia.Controls.Control
{
    public static readonly StyledProperty<ItemsControl?> RowsProperty = AvaloniaProperty.Register<StarRowRings, ItemsControl?>(nameof(Rows));
    public static readonly StyledProperty<IReadOnlyList<EdVektor.App.ViewModels.RowRing>?> RingsProperty =
        AvaloniaProperty.Register<StarRowRings, IReadOnlyList<EdVektor.App.ViewModels.RowRing>?>(nameof(Rings));
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<StarRowRings, IBrush?>(nameof(Stroke));

    /// <summary>Where a star's disc sits in its row: the middle of the star slot, half way down the disc button.</summary>
    public static readonly StyledProperty<Point> StarCentreProperty = AvaloniaProperty.Register<StarRowRings, Point>(nameof(StarCentre));

    /// <summary>The line stops this far short of a star's edge.</summary>
    private const double Gap = 5;

    static StarRowRings()
    {
        AffectsRender<StarRowRings>(RingsProperty, StrokeProperty, StarCentreProperty);
        RowsProperty.Changed.AddClassHandler<StarRowRings>((c, e) =>
        {
            if (e.OldValue is ItemsControl old) old.LayoutUpdated -= c.OnRowsLaidOut;
            if (e.NewValue is ItemsControl now) now.LayoutUpdated += c.OnRowsLaidOut;
        });
    }

    public ItemsControl? Rows { get => GetValue(RowsProperty); set => SetValue(RowsProperty, value); }
    public IReadOnlyList<EdVektor.App.ViewModels.RowRing>? Rings { get => GetValue(RingsProperty); set => SetValue(RingsProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Point StarCentre { get => GetValue(StarCentreProperty); set => SetValue(StarCentreProperty, value); }

    private void OnRowsLaidOut(object? sender, EventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext ctx)
    {
        if (Rings is not { Count: > 0 } rings || Rows is not { } items) return;
        var pen = new Pen(Stroke ?? Brushes.Gray, 1);
        foreach (var ring in rings)
        {
            if (Centre(items, ring.From) is not { } top || Centre(items, ring.To) is not { } bottom) continue;
            Geometry clip = new RectangleGeometry(new Rect(Bounds.Size));
            foreach (var i in new[] { ring.From, ring.To })
                if (Centre(items, i) is { } p && items.ContainerFromIndex(i)?.DataContext is EdVektor.App.ViewModels.StripRow { Star: { } star })
                {
                    var r = star.StripDiameter / 2;
                    var hole = BodyDisc.OuterRadius(star.Look, r) + Gap;
                    clip = new CombinedGeometry(GeometryCombineMode.Exclude, clip,
                        new EllipseGeometry(new Rect(p.X - hole, p.Y - hole, hole * 2, hole * 2)));
                }
            var c = new Point(top.X, (top.Y + bottom.Y) / 2);
            using (ctx.PushGeometryClip(clip))
                ctx.DrawGeometry(null, pen, OrbitRings.Ring(c, ring.Width * 100, (bottom.Y - top.Y) / 2));
        }
    }

    private Point? Centre(ItemsControl items, int index) =>
        items.ContainerFromIndex(index) is { } row ? row.TranslatePoint(StarCentre, this) : null;
}
