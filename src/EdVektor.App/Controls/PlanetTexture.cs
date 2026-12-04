using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using EdVektor.App.Services;

namespace EdVektor.App.Controls;

/// <summary>What kind of surface a planet gets (from its class).</summary>
public enum SurfaceStyle { Rocky, RockyIce, Icy, HighMetal, MetalRich, Earthlike, Water, Ammonia, GasGiant }

/// <summary>
/// Everything a planet's picture is made from: its kind of surface, colours, air, heat and ice. Two bodies with the same
/// surface get the same picture, so it is made once and kept.
/// </summary>
/// <param name="Air">The colour of its air, null without one.</param>
/// <param name="AirStrength">0..1: how thick the air is (thin atmospheres a faint rim, thick ones a hazy limb).</param>
/// <param name="Cap">0..1: how far the polar ice reaches towards the equator (0: no ice).</param>
/// <param name="Lava">0..1: how much of the low ground glows (hot bodies).</param>
/// <param name="Craters">Airless or nearly so: the surface is cratered.</param>
/// <param name="Tint">The colour its materials lend the ground (sulphur yellows it, iron reddens it).</param>
public sealed record PlanetSurface(SurfaceStyle Style, Color Base, Color? Air, double AirStrength, double Cap, double Lava,
    bool Craters, Color? Tint, int Seed);

/// <summary>
/// Makes the picture of a planet's surface: a lit sphere with terrain, craters, polar ice, oceans and clouds, bands for
/// gas giants and the glow of its air at the limb, from 3D noise so it wraps the sphere without seams. Pictures are made
/// on a background thread, kept per surface and size, and drawn as an image, so a view full of planets costs nothing
/// once they are made. Until a picture is ready the disc draws its plain look.
/// </summary>
public static class PlanetTexture
{
    /// <summary>Picture sizes in pixels; a disc uses the smallest at least as large as it is on screen.</summary>
    private static readonly int[] Sizes = [24, 48, 96, 160, 240, 336, 448];

    private const int MaxKept = 600;

    private static readonly ConcurrentDictionary<(PlanetSurface, int), Bitmap> Made = new();
    private static readonly ConcurrentDictionary<(PlanetSurface, int), List<Action>> Waiting = new();

    /// <summary>The picture size for a disc of <paramref name="pixels"/> on screen.</summary>
    public static int SizeFor(double pixels)
    {
        foreach (var s in Sizes)
            if (s >= pixels) return s;
        return Sizes[^1];
    }

    /// <summary>
    /// The picture of <paramref name="surface"/> at <paramref name="size"/> pixels, or null while it is being made;
    /// <paramref name="ready"/> is called on the UI thread once it is.
    /// </summary>
    public static Bitmap? Get(PlanetSurface surface, int size, Action ready)
    {
        var key = (surface, size);
        if (Made.TryGetValue(key, out var bitmap)) return bitmap;
        var first = false;
        var list = Waiting.GetOrAdd(key, _ =>
        {
            first = true;
            return [];
        });
        lock (list) list.Add(ready);
        if (first) Task.Run(() => Make(key));
        return null;
    }

    private static void Make((PlanetSurface Surface, int Size) key)
    {
        Bitmap? bitmap = null;
        try
        {
            using (Perf.Activity("PlanetTexture"))
                bitmap = Render(key.Surface, key.Size);
        }
        catch (Exception)
        {
            // A picture that cannot be made leaves the plain look.
        }
        if (bitmap is not null)
        {
            if (Made.Count > MaxKept) Made.Clear();
            Made[key] = bitmap;
        }
        if (!Waiting.TryRemove(key, out var list)) return;
        Action[] calls;
        lock (list) calls = [.. list];
        if (bitmap is null) return;
        Dispatcher.UIThread.Post(() =>
        {
            foreach (var call in calls) call();
        }, DispatcherPriority.Background);
    }

    // ---- The picture --------------------------------------------------------------------------

    /// <summary>The light comes from the upper left and a little in front.</summary>
    private static readonly (double X, double Y, double Z) Light = Normalize(-0.62, 0.48, 0.62);

    internal static WriteableBitmap Render(PlanetSurface s, int size)
    {
        var heights = new double[size * size];
        var colours = new (double R, double G, double B)[size * size];
        var clouds = new double[size * size];
        var rnd = new Random(s.Seed);
        // Each body gets its own turn of the sphere and its own patch of the noise.
        var tilt = (rnd.NextDouble() - 0.5) * 0.5;
        var spin = rnd.NextDouble() * Math.PI * 2;
        var (ox, oy, oz) = (rnd.NextDouble() * 100, rnd.NextDouble() * 100, rnd.NextDouble() * 100);
        var craters = s.Craters ? Craters(rnd, s.Style is SurfaceStyle.Icy ? 22 : 34) : [];
        var detail = size >= 96 ? 6 : size >= 48 ? 5 : 4;

        var half = size / 2.0;
        for (var py = 0; py < size; py++)
        for (var px = 0; px < size; px++)
        {
            var u = (px + 0.5 - half) / half;
            var v = (half - py - 0.5) / half;
            var d2 = u * u + v * v;
            if (d2 > 1.0) continue;
            var z = Math.Sqrt(1 - d2);
            // Into the body's own frame: turned round its axis, the axis leaning a little.
            var (x1, y1, z1) = RotY(u, v, z, spin);
            var (x, y, w) = RotZ(x1, y1, z1, tilt);
            var i = py * size + px;
            var (h, col, cloud) = Surface(s, x, y, w, ox, oy, oz, craters, detail);
            heights[i] = h;
            colours[i] = col;
            clouds[i] = cloud;
        }

        var bitmap = new WriteableBitmap(new PixelSize(size, size), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var fb = bitmap.Lock();
        var row = new byte[size * 4];
        var bump = s.Style switch
        {
            SurfaceStyle.GasGiant or SurfaceStyle.Water => 0.0,
            SurfaceStyle.Earthlike or SurfaceStyle.Ammonia => 0.6,
            _ => 1.6,
        } * size / 160.0;
        var air = s.Air is { } a ? (a.R / 255.0, a.G / 255.0, a.B / 255.0) : (0.0, 0.0, 0.0);
        for (var py = 0; py < size; py++)
        {
            Array.Clear(row);
            for (var px = 0; px < size; px++)
            {
                var u = (px + 0.5 - half) / half;
                var v = (half - py - 0.5) / half;
                var dist = Math.Sqrt(u * u + v * v);
                // A soft edge one pixel wide.
                var cover = Math.Clamp((1 - dist) * half + 0.5, 0, 1);
                if (cover <= 0) continue;
                var z = Math.Sqrt(Math.Max(0, 1 - u * u - v * v));
                var i = py * size + px;

                // The slope of the ground tilts the normal: craters and ridges catch the light.
                var hx = Height(heights, size, px + 1, py, i) - Height(heights, size, px - 1, py, i);
                var hy = Height(heights, size, px, py - 1, i) - Height(heights, size, px, py + 1, i);
                var (nx, ny, nz) = Normalize(u - hx * bump, v - hy * bump, z + 1e-3);
                var lit = nx * Light.X + ny * Light.Y + nz * Light.Z;
                var smooth = u * Light.X + v * Light.Y + z * Light.Z;
                // Day side lit, a soft terminator, the night side nearly black.
                var day = Math.Clamp(lit * 0.9 + 0.12, 0, 1.15);
                var dusk = SmoothStep(-0.18, 0.25, smooth);
                var shade = 0.025 + day * dusk;

                var (r, g, b) = colours[i];
                // Clouds sit above the ground: no bump, their own light.
                var c = clouds[i];
                if (c > 0)
                {
                    var cl = 0.025 + Math.Clamp(smooth * 0.95 + 0.1, 0, 1.1) * dusk;
                    r = r * shade * (1 - c) + 0.94 * cl * c;
                    g = g * shade * (1 - c) + 0.95 * cl * c;
                    b = b * shade * (1 - c) + 0.97 * cl * c;
                }
                else
                {
                    r *= shade;
                    g *= shade;
                    b *= shade;
                }
                // Lava glows by itself, day or night.
                if (s.Lava > 0 && heights[i] < -0.3)
                {
                    var glow = Math.Clamp((-heights[i] - 0.3) * 3, 0, 1) * s.Lava * 0.8;
                    r += 0.85 * glow;
                    g += 0.26 * glow;
                    b += 0.04 * glow;
                }
                // Water shines where the light falls on it.
                if (s.Style is SurfaceStyle.Water or SurfaceStyle.Earthlike && heights[i] <= 0 && c < 0.3)
                {
                    var hl = Normalize(Light.X, Light.Y, Light.Z + 1);
                    var spec = Math.Pow(Math.Max(0, nx * hl.X + ny * hl.Y + nz * hl.Z), 40) * 0.5;
                    r += spec;
                    g += spec;
                    b += spec;
                }
                // The air: a haze that thickens towards the limb, lit on the day side.
                if (s.Air is not null)
                {
                    var limb = Math.Pow(1 - z, 2.2) * (0.35 + s.AirStrength * 0.9);
                    var lightAir = Math.Clamp(smooth + 0.35, 0, 1.2);
                    var k = Math.Clamp(limb * lightAir, 0, 0.9);
                    r = r * (1 - k * 0.6) + air.Item1 * k;
                    g = g * (1 - k * 0.6) + air.Item2 * k;
                    b = b * (1 - k * 0.6) + air.Item3 * k;
                }

                var alpha = cover;
                var o = px * 4;
                row[o] = (byte)(Math.Clamp(b, 0, 1) * 255 * alpha);
                row[o + 1] = (byte)(Math.Clamp(g, 0, 1) * 255 * alpha);
                row[o + 2] = (byte)(Math.Clamp(r, 0, 1) * 255 * alpha);
                row[o + 3] = (byte)(alpha * 255);
            }
            System.Runtime.InteropServices.Marshal.Copy(row, 0, fb.Address + py * fb.RowBytes, row.Length);
        }
        return bitmap;
    }

    private static double Height(double[] h, int size, int x, int y, int fallback)
    {
        x = Math.Clamp(x, 0, size - 1);
        y = Math.Clamp(y, 0, size - 1);
        return h[y * size + x];
    }

    /// <summary>The ground at one point of the sphere: its height (-1..1), colour (0..1) and cloud cover (0..1).</summary>
    private static (double H, (double R, double G, double B) Col, double Cloud) Surface(PlanetSurface s, double x, double y, double z,
        double ox, double oy, double oz, (double X, double Y, double Z, double R, double Depth)[] craters, int detail)
    {
        var baseC = (s.Base.R / 255.0, s.Base.G / 255.0, s.Base.B / 255.0);
        if (s.Tint is { } t) baseC = Lerp(baseC, (t.R / 255.0, t.G / 255.0, t.B / 255.0), 0.18);
        var lat = y;

        if (s.Style == SurfaceStyle.GasGiant)
        {
            // Bands across the latitudes, pulled about by the weather.
            var warp = Fbm(x * 2 + ox, y * 2 + oy, z * 2 + oz, 4) * 0.35;
            var swirl = Fbm(x * 6 + ox, y * 10 + oy, z * 6 + oz, 3) * 0.12;
            var band = Math.Sin((lat + warp * 0.25 + swirl) * (9 + s.Seed % 5)) * 0.5 + Fbm(lat * 14 + ox, oy, oz, 2) * 0.5;
            var light = Lerp(baseC, (1.0, 1.0, 1.0), 0.25);
            var dark = Mul(baseC, 0.68);
            return (0, Lerp(dark, light, Math.Clamp(band * 0.5 + 0.5, 0, 1)), 0);
        }

        var f = s.Style is SurfaceStyle.Earthlike or SurfaceStyle.Water ? 1.6 : 2.2;
        var h = Fbm(x * f + ox, y * f + oy, z * f + oz, detail);
        // Fine mottling: the light and dark patches of the ground.
        var mottle = Fbm(x * 9 + oy, y * 9 + oz, z * 9 + ox, Math.Max(2, detail - 2));
        foreach (var c in craters)
        {
            var dx = x - c.X;
            var dy = y - c.Y;
            var dz = z - c.Z;
            var dd = Math.Sqrt(dx * dx + dy * dy + dz * dz) / c.R;
            if (dd >= 1.25) continue;
            // A bowl with a raised rim.
            h += dd < 1 ? -c.Depth * (1 - dd * dd) + c.Depth * 0.5 * Math.Pow(dd, 6) : c.Depth * 0.5 * (1.25 - dd) * 4;
        }

        (double, double, double) col;
        var cloud = 0.0;
        switch (s.Style)
        {
            case SurfaceStyle.Earthlike:
            {
                if (h < 0)
                    col = Lerp((0.05, 0.16, 0.38), (0.12, 0.38, 0.62), Math.Clamp(1 + h * 3, 0, 1));
                else
                {
                    var green = (0.20, 0.36, 0.16);
                    var dry = (0.55, 0.47, 0.32);
                    col = Lerp(green, dry, Math.Clamp(mottle * 0.8 + 0.5 - Math.Abs(lat) * 0.3 + h, 0, 1));
                }
                cloud = Clouds(x, y, z, ox, oy, oz, 0.1);
                break;
            }
            case SurfaceStyle.Water:
                col = Lerp(Mul(baseC, 0.55), Lerp(baseC, (0.6, 0.8, 0.95), 0.25), Math.Clamp(h * 0.8 + 0.6, 0, 1));
                h = Math.Min(h, 0);
                cloud = Clouds(x, y, z, ox, oy, oz, 0.0);
                break;
            case SurfaceStyle.Ammonia:
            {
                var swirl = Fbm(x * 3 + ox, y * 5 + oy, z * 3 + oz, 4);
                col = Lerp(Mul(baseC, 0.7), Lerp(baseC, (0.95, 0.88, 0.7), 0.35), Math.Clamp(swirl * 0.9 + 0.5, 0, 1));
                h *= 0.4;
                break;
            }
            case SurfaceStyle.Icy:
            {
                // Bright ice cut by dark cracks.
                var crack = 1 - Math.Abs(Fbm(x * 4 + oz, y * 4 + ox, z * 4 + oy, 3));
                var lines = Math.Pow(Math.Clamp(crack, 0, 1), 22);
                var ice = Lerp(Lerp(baseC, (0.72, 0.8, 0.9), 0.35), (1.0, 1.0, 1.0), Math.Clamp(mottle * 0.5 + 0.4, 0, 1));
                col = Lerp(ice, Lerp(baseC, (0.45, 0.55, 0.7), 0.6), lines * 0.55);
                break;
            }
            case SurfaceStyle.RockyIce:
            {
                var rock = Mul(baseC, 0.62);
                var ice = Lerp(baseC, (0.95, 0.97, 1.0), 0.6);
                col = Lerp(rock, ice, SmoothStep(-0.1, 0.25, h + mottle * 0.4));
                break;
            }
            default:
            {
                // Rock and metal: low ground darker, high ground and dusty patches lighter, pale specks here and there.
                var dark = Mul(baseC, s.Style == SurfaceStyle.MetalRich ? 0.55 : 0.62);
                var light = Lerp(baseC, (1.0, 0.96, 0.9), s.Style == SurfaceStyle.MetalRich ? 0.12 : 0.22);
                col = Lerp(dark, light, Math.Clamp(h * 0.9 + mottle * 0.7 + 0.5, 0, 1));
                // Broad dark plains, and pale dusty specks gathered in a few places.
                var plains = Fbm(x * 3.5 + oz, y * 3.5 + ox, z * 3.5 + oy, 3);
                col = Mul(col, 1 - SmoothStep(0.05, 0.45, plains) * 0.25);
                var speck = Fbm(x * 22 + ox, y * 22 + oy, z * 22 + oz, 2);
                var where = SmoothStep(0.1, 0.5, Fbm(x * 4 + oy, y * 4 + oz, z * 4 + ox, 2));
                if (speck > 0.5) col = Lerp(col, Lerp(baseC, (1.0, 0.88, 0.75), 0.5), Math.Clamp((speck - 0.5) * 4, 0, 0.7) * where);
                if (s.Lava > 0) col = Mul(col, 1 - s.Lava * 0.55);
                break;
            }
        }

        // Polar ice, with a ragged edge.
        if (s.Cap > 0)
        {
            var edge = 1 - s.Cap + Fbm(x * 5 + oy, y * 5 + ox, z * 5 + oz, 3) * 0.12 + h * 0.06;
            var ice = SmoothStep(edge - 0.015, edge + 0.015, Math.Abs(lat));
            if (ice > 0)
            {
                col = Lerp(col, Lerp((0.74, 0.8, 0.86), (0.92, 0.94, 0.96), Math.Clamp(mottle * 0.6 + 0.5, 0, 1)), ice);
                h = h * (1 - ice) + ice * 0.1;
                if (s.Style == SurfaceStyle.Earthlike) cloud *= 1 - ice;
            }
        }
        return (h, col, cloud);
    }

    private static double Clouds(double x, double y, double z, double ox, double oy, double oz, double more)
    {
        var c = Fbm(x * 2.5 + oz, y * 4 + ox, z * 2.5 + oy, 5);
        return Math.Clamp((c + more - 0.05) * 2.2, 0, 0.92);
    }

    /// <summary>Craters scattered over the sphere: many small ones, a few large.</summary>
    private static (double X, double Y, double Z, double R, double Depth)[] Craters(Random rnd, int count)
    {
        var list = new (double, double, double, double, double)[count];
        for (var i = 0; i < count; i++)
        {
            var (x, y, z) = Normalize(rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1);
            var r = 0.04 + Math.Pow(rnd.NextDouble(), 3) * 0.22;
            list[i] = (x, y, z, r, 0.12 + rnd.NextDouble() * 0.1);
        }
        return list;
    }

    // ---- Noise --------------------------------------------------------------------------------

    private static readonly byte[] Perm = MakePerm();

    private static byte[] MakePerm()
    {
        var p = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
        new Random(1337).Shuffle(p);
        return [.. p, .. p];
    }

    /// <summary>Fractal noise: <paramref name="octaves"/> layers, each finer and fainter. About -1..1.</summary>
    internal static double Fbm(double x, double y, double z, int octaves)
    {
        double sum = 0, amp = 0.55, norm = 0;
        for (var o = 0; o < octaves; o++)
        {
            sum += amp * Perlin(x, y, z);
            norm += amp;
            x *= 2.03;
            y *= 2.03;
            z *= 2.03;
            amp *= 0.52;
        }
        return sum / norm * 1.6;
    }

    /// <summary>Gradient noise in 3D (Perlin's improved noise), about -1..1.</summary>
    private static double Perlin(double x, double y, double z)
    {
        var xf = Math.Floor(x);
        var yf = Math.Floor(y);
        var zf = Math.Floor(z);
        int xi = (int)xf & 255, yi = (int)yf & 255, zi = (int)zf & 255;
        x -= xf;
        y -= yf;
        z -= zf;
        double u = Fade(x), v = Fade(y), w = Fade(z);
        var p = Perm;
        int a = p[xi] + yi, aa = p[a] + zi, ab = p[a + 1] + zi, b = p[xi + 1] + yi, ba = p[b] + zi, bb = p[b + 1] + zi;
        return Lerp(w,
            Lerp(v, Lerp(u, Grad(p[aa], x, y, z), Grad(p[ba], x - 1, y, z)), Lerp(u, Grad(p[ab], x, y - 1, z), Grad(p[bb], x - 1, y - 1, z))),
            Lerp(v, Lerp(u, Grad(p[aa + 1], x, y, z - 1), Grad(p[ba + 1], x - 1, y, z - 1)),
                Lerp(u, Grad(p[ab + 1], x, y - 1, z - 1), Grad(p[bb + 1], x - 1, y - 1, z - 1))));
    }

    private static double Fade(double t) => t * t * t * (t * (t * 6 - 15) + 10);
    private static double Lerp(double t, double a, double b) => a + t * (b - a);

    private static double Grad(int hash, double x, double y, double z)
    {
        var h = hash & 15;
        var u = h < 8 ? x : y;
        var v = h < 4 ? y : h is 12 or 14 ? x : z;
        return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v);
    }

    // ---- Small helpers ------------------------------------------------------------------------

    private static (double X, double Y, double Z) Normalize(double x, double y, double z)
    {
        var l = Math.Sqrt(x * x + y * y + z * z);
        return l == 0 ? (0, 0, 1) : (x / l, y / l, z / l);
    }

    private static (double, double, double) RotY(double x, double y, double z, double a) =>
        (x * Math.Cos(a) + z * Math.Sin(a), y, -x * Math.Sin(a) + z * Math.Cos(a));

    private static (double, double, double) RotZ(double x, double y, double z, double a) =>
        (x * Math.Cos(a) - y * Math.Sin(a), x * Math.Sin(a) + y * Math.Cos(a), z);

    private static double SmoothStep(double a, double b, double x)
    {
        var t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static (double, double, double) Lerp((double R, double G, double B) a, (double R, double G, double B) b, double t) =>
        (a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);

    private static (double, double, double) Mul((double R, double G, double B) a, double k) => (a.R * k, a.G * k, a.B * k);
}
