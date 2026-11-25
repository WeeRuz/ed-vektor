using EdVektor.Journal.Exo;

namespace EdVektor.Journal;

/// <summary>A border between two regions (x, z in ly).</summary>
public readonly record struct RegionBorder(double X1, double Z1, double X2, double Z2);

/// <summary>Where a region's name goes: the spot deepest inside it, and how wide the region is there.</summary>
public sealed record RegionLabel(int Index, string Name, double X, double Z, double Room);

/// <summary>
/// The galaxy's 42 named regions (the codex regions), as borders and name spots for the galaxy map. The region map is
/// klightspeed's EliteDangerousRegionMap (MIT, see THIRD-PARTY-NOTICES.md), already bundled in edexo-db.json: a grid of
/// 2048 × 2048 cells of 4096/83 ly.
/// </summary>
public sealed class GalaxyRegions
{
    public const double OriginX = -49985, OriginZ = -24105;
    public const double Cell = 4096.0 / 83.0;
    private const int N = 2048;

    private static readonly Lazy<Task<GalaxyRegions?>> Loading = new(() => Task.Run(Build));

    private readonly byte[] _grid;

    private GalaxyRegions(byte[] grid, IReadOnlyList<string?> names)
    {
        _grid = grid;
        Names = names;
        Borders = BuildBorders(grid);
        Labels = BuildLabels(grid, names);
    }

    public IReadOnlyList<string?> Names { get; }
    public IReadOnlyList<RegionBorder> Borders { get; }
    public IReadOnlyList<RegionLabel> Labels { get; }

    /// <summary>The map, worked out once in the background (null when the data is missing).</summary>
    public static Task<GalaxyRegions?> Get() => Loading.Value;

    private static GalaxyRegions? Build()
    {
        try
        {
            var db = ExoDb.Instance;
            return db.RegionRows.Count == 0 ? null : FromRows(db.RegionRows, db.RegionNames);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Could not read the region map: {ex.Message}");
            return null;
        }
    }

    /// <summary>Builds the map from run-length rows (bottom row, lowest z, first).</summary>
    public static GalaxyRegions FromRows(IReadOnlyList<List<(int Run, int Region)>> rows, IReadOnlyList<string?> names)
    {
        var grid = new byte[N * N];
        for (var z = 0; z < Math.Min(N, rows.Count); z++)
        {
            var x = 0;
            foreach (var (run, region) in rows[z])
            {
                for (var i = 0; i < run && x < N; i++, x++) grid[z * N + x] = (byte)region;
            }
        }
        return new GalaxyRegions(grid, names);
    }

    /// <summary>The region at a place, or null outside the map.</summary>
    public int? IndexAt(double x, double z)
    {
        var px = (int)Math.Floor((x - OriginX) / Cell);
        var pz = (int)Math.Floor((z - OriginZ) / Cell);
        if (px is < 0 or >= N || pz is < 0 or >= N) return null;
        var r = _grid[pz * N + px];
        return r > 0 ? r : null;
    }

    public string? NameAt(double x, double z) => IndexAt(x, z) is { } i && i < Names.Count ? Names[i] : null;

    private static double Wx(int px) => OriginX + px * Cell;
    private static double Wz(int pz) => OriginZ + pz * Cell;

    /// <summary>Lines between cells of different regions (outer space counts as a region), merged into long runs.</summary>
    private static List<RegionBorder> BuildBorders(byte[] g)
    {
        var borders = new List<RegionBorder>();
        // Vertical lines: between x-1 and x, merged up the rows.
        for (var x = 1; x < N; x++)
        {
            var start = -1;
            for (var z = 0; z <= N; z++)
            {
                var edge = z < N && g[z * N + x - 1] != g[z * N + x];
                if (edge && start < 0) start = z;
                else if (!edge && start >= 0)
                {
                    borders.Add(new RegionBorder(Wx(x), Wz(start), Wx(x), Wz(z)));
                    start = -1;
                }
            }
        }
        // Horizontal lines: between z-1 and z, merged along the row.
        for (var z = 1; z < N; z++)
        {
            var start = -1;
            for (var x = 0; x <= N; x++)
            {
                var edge = x < N && g[(z - 1) * N + x] != g[z * N + x];
                if (edge && start < 0) start = x;
                else if (!edge && start >= 0)
                {
                    borders.Add(new RegionBorder(Wx(start), Wz(z), Wx(x), Wz(z)));
                    start = -1;
                }
            }
        }
        return borders;
    }

    /// <summary>For each region, the cell furthest from its edge (a chamfer distance), so the name sits well inside.</summary>
    private static List<RegionLabel> BuildLabels(byte[] g, IReadOnlyList<string?> names)
    {
        const int big = int.MaxValue / 4;
        var d = new int[N * N];
        for (var i = 0; i < d.Length; i++) d[i] = g[i] == 0 ? 0 : big;
        bool Edge(int x, int z) => x == 0 || z == 0 || x == N - 1 || z == N - 1;
        // Forward and backward passes, 3-4 chamfer; a cell next to another region counts as distance 0 too.
        for (var z = 0; z < N; z++)
            for (var x = 0; x < N; x++)
            {
                var i = z * N + x;
                if (d[i] == 0) continue;
                if (Edge(x, z)) { d[i] = 0; continue; }
                var r = g[i];
                if (g[i - 1] != r || g[i - N] != r || g[i + 1] != r || g[i + N] != r) { d[i] = 0; continue; }
                d[i] = Math.Min(d[i], Math.Min(Math.Min(d[i - 1] + 3, d[i - N] + 3), Math.Min(d[i - N - 1] + 4, d[i - N + 1] + 4)));
            }
        for (var z = N - 2; z >= 1; z--)
            for (var x = N - 2; x >= 1; x--)
            {
                var i = z * N + x;
                if (d[i] == 0) continue;
                d[i] = Math.Min(d[i], Math.Min(Math.Min(d[i + 1] + 3, d[i + N] + 3), Math.Min(d[i + N + 1] + 4, d[i + N - 1] + 4)));
            }
        var best = new Dictionary<int, (int Dist, int Cell)>();
        for (var i = 0; i < d.Length; i++)
        {
            var r = g[i];
            if (r == 0) continue;
            if (!best.TryGetValue(r, out var b) || d[i] > b.Dist) best[r] = (d[i], i);
        }
        return best
            .Where(b => b.Key < names.Count && names[b.Key] is not null)
            .Select(b => new RegionLabel(b.Key, names[b.Key]!, Wx(b.Value.Cell % N) + Cell / 2, Wz(b.Value.Cell / N) + Cell / 2,
                b.Value.Dist / 3.0 * Cell))
            .ToList();
    }
}
