using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using EdVektor.Journal;

namespace EdVektor.App.Controls;

/// <summary>
/// The painted galaxy behind the map: a barred spiral worked out from a few numbers (arms, bar, bulge, dust) and noise,
/// laid out in the game's coordinates with Sol between two arms. An illustration of the galaxy's shape, not a chart of
/// its stars, and none of the game's artwork. Painted once per run, in the background.
/// </summary>
public static class GalaxyBackdrop
{
    /// <summary>Half the width of the square the picture covers, ly, centred on the core.</summary>
    public const double HalfSize = 46000;

    /// <summary>The square the picture covers, in map coordinates (x, z).</summary>
    public static Rect World => new(Galaxy.CoreX - HalfSize, Galaxy.CoreZ - HalfSize, 2 * HalfSize, 2 * HalfSize);

    /// <summary>Goes up whenever the painting changes, so an old picture in the cache is not used.</summary>
    private const int Version = 1;
    private const int Size = 1400;

    private static readonly Lazy<Task<Bitmap?>> Painting = new(() => Task.Run(Load));

    /// <summary>The picture: from the cache when it is there, else painted (a few seconds) and kept for next time.</summary>
    public static Task<Bitmap?> Get() => Painting.Value;

    /// <summary>The cached picture, in the app's data folder.</summary>
    private static string CacheFile => Path.Combine(Services.SavedState.Folder, "cache", $"galaxy-v{Version}-{Size}.png");

    private static Bitmap? Load()
    {
        try
        {
            if (File.Exists(CacheFile)) return new Bitmap(CacheFile);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Could not read {CacheFile}, painting it again: {ex.Message}");
        }
        var bitmap = Paint(Size);
        if (bitmap is not null) Keep(bitmap);
        return bitmap;
    }

    private static void Keep(Bitmap bitmap)
    {
        try
        {
            var dir = Path.GetDirectoryName(CacheFile)!;
            Directory.CreateDirectory(dir);
            // Older versions of the picture are no use any more.
            foreach (var old in Directory.EnumerateFiles(dir, "galaxy-v*.png").Where(f => f != CacheFile)) File.Delete(old);
            var tmp = CacheFile + ".tmp";
            using (var file = File.Create(tmp)) bitmap.Save(file, PngBitmapEncoderOptions.Default);
            File.Move(tmp, CacheFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Could not save {CacheFile}: {ex.Message}");
        }
    }

    private static Bitmap? Paint(int size)
    {
        try
        {
            var pixels = Pixels(size);
            var bitmap = new WriteableBitmap(new PixelSize(size, size), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (var fb = bitmap.Lock())
            {
                for (var row = 0; row < size; row++)
                    System.Runtime.InteropServices.Marshal.Copy(pixels, row * size * 4, fb.Address + row * fb.RowBytes, size * 4);
            }
            return bitmap;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Could not paint the galaxy: {ex.Message}");
            return null;
        }
    }

    /// <summary>BGRA pixels, premultiplied, top row furthest from Sol (the core is up, as in the game's map).</summary>
    internal static byte[] Pixels(int size)
    {
        var px = new byte[size * size * 4];
        var pitch = Math.Tan(16 * Math.PI / 180);
        var sinPitch = Math.Sin(Math.Atan(pitch));
        const double r0 = 4000;
        // Sol (straight below the core) sits half way between two arms.
        var phiSol = -Math.PI / 2 - Math.Log(25900 / r0) / pitch;
        (double Phase, double Strength)[] arms =
        [
            (phiSol + Math.PI / 4, 1.0),
            (phiSol + 3 * Math.PI / 4, 0.35),
            (phiSol + 5 * Math.PI / 4, 1.0),
            (phiSol + 7 * Math.PI / 4, 0.35),
            (phiSol - 0.10, 0.30), // a spur by Sol
        ];
        var barAngle = (-90 + 27) * Math.PI / 180;
        var (cb, sb) = (Math.Cos(barAngle), Math.Sin(barAngle));
        var noise = new Noise(7);

        Parallel.For(0, size, row =>
        {
            var rng = new Random(row * 7919 + 13);
            var z = HalfSize - 2 * HalfSize * (row + 0.5) / size;
            for (var col = 0; col < size; col++)
            {
                var x = -HalfSize + 2 * HalfSize * (col + 0.5) / size;
                var r = Math.Sqrt(x * x + z * z) + 1;
                var th = Math.Atan2(z, x);
                var phi = th - Math.Log(Math.Max(r, r0 * 0.3) / r0) / pitch;
                var warp = (noise.Fbm(x, z, 9000, 3, 5) - 0.5) * 0.9;
                double arm = 0, dust = 0;
                var w = 1500 + r * 0.035;
                foreach (var (phase, strength) in arms)
                {
                    var d = Wrap(phi + warp - phase);
                    var across = d * r * sinPitch;
                    arm += strength * Math.Exp(-Sq(across / w));
                    dust += strength * Math.Exp(-Sq((across + w * 0.55) / (w * 0.35)));
                }
                var u = x * cb + z * sb;
                var v = -x * sb + z * cb;
                var bar = Math.Exp(-Sq(u / 12000) - Sq(v / 2600));
                var bulge = Math.Exp(-Sq(r / 3800));
                var disc = Math.Exp(-r / 12000);
                var edge = 1 / (1 + Math.Exp((r - 41000) / 2500));
                var clump = noise.Fbm(x, z, 2500, 11, 5);
                var fine = noise.Fbm(x, z, 600, 21, 4);
                var armLight = arm * (0.35 + 1.1 * clump * clump) * edge * (0.6 + 0.8 * Math.Exp(-r / 30000));
                var cool = 0.55 * disc * edge * (0.6 + 0.6 * clump) + 1.4 * armLight * (0.7 + 0.6 * fine);
                cool *= 1 - 0.55 * Math.Clamp(dust * (0.4 + clump), 0, 1);
                var warm = 2.6 * bulge + 1.3 * bar + 0.35 * disc;
                // Ice blue arms, a pale gold core.
                var cr = cool * 0.55 + warm * 1.0;
                var cg = cool * 0.80 + warm * 0.86;
                var cbl = cool * 1.00 + warm * 0.66;
                if (arm > 0.45 && noise.Fbm(x, z, 180, 31, 3) > 0.72)
                {
                    cr += 0.3 * edge; cg += 0.45 * edge; cbl += 0.5 * edge;
                }
                var star = rng.NextDouble() > 0.9975 ? rng.NextDouble() * 0.25 : 0;
                var i = (row * size + col) * 4;
                px[i + 2] = Tone(cr, 5, star);
                px[i + 1] = Tone(cg, 8, star);
                px[i + 0] = Tone(cbl, 12, star);
                px[i + 3] = 255;
            }
        });
        return px;
    }

    private static byte Tone(double light, int background, double star)
    {
        var v = Math.Pow(1 - Math.Exp(-light * 1.25), 1.1);
        var bg = background / 255.0;
        v = bg + v * (1 - bg) + star;
        return (byte)Math.Clamp(v * 255, 0, 255);
    }

    private static double Sq(double v) => v * v;

    private static double Wrap(double a)
    {
        a %= 2 * Math.PI;
        if (a > Math.PI) a -= 2 * Math.PI;
        else if (a < -Math.PI) a += 2 * Math.PI;
        return a;
    }

    /// <summary>Smooth value noise on a repeating 256 × 256 lattice.</summary>
    private sealed class Noise
    {
        // One lattice per seed, made up front: looking them up must not lock while every core paints.
        private readonly double[][] _lattices = new double[64][];

        public Noise(int seed)
        {
            for (var s = 0; s < _lattices.Length; s++)
            {
                var rng = new Random(seed * 1000 + s);
                var g = new double[256 * 256];
                for (var i = 0; i < g.Length; i++) g[i] = rng.NextDouble();
                _lattices[s] = g;
            }
        }

        private double[] Lattice(int seed) => _lattices[seed & 63];

        private double Value(double x, double z, double scale, int seed)
        {
            var g = Lattice(seed);
            var u = x / scale;
            var v = z / scale;
            var i = (int)Math.Floor(u);
            var j = (int)Math.Floor(v);
            var fu = u - i;
            var fv = v - j;
            fu = fu * fu * (3 - 2 * fu);
            fv = fv * fv * (3 - 2 * fv);
            int i0 = i & 255, j0 = j & 255, i1 = (i + 1) & 255, j1 = (j + 1) & 255;
            double a = g[i0 * 256 + j0], b = g[i1 * 256 + j0], c = g[i0 * 256 + j1], d = g[i1 * 256 + j1];
            return a + (b - a) * fu + (c - a) * fv + (a - b - c + d) * fu * fv;
        }

        public double Fbm(double x, double z, double scale, int seed, int octaves)
        {
            double sum = 0, amp = 0.5, total = 0;
            for (var o = 0; o < octaves; o++)
            {
                sum += amp * Value(x, z, scale / (1 << o), seed + o);
                total += amp;
                amp *= 0.5;
            }
            return sum / total;
        }
    }
}
