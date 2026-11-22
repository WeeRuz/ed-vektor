using Avalonia.Media;

namespace EdVektor.App.ViewModels;

/// <summary>A place on the galaxy map that can be pointed at, selected and flown to.</summary>
/// <param name="System">The system to plot to, when <paramref name="Name"/> is not one (a GEC point of interest).</param>
/// <param name="GecId">The EDAstro GEC entry this is, if any.</param>
public sealed record MapTarget(string Name, long? Address, double X, double Y, double Z, string? System = null, int? GecId = null)
{
    /// <summary>What to paste into the game's galaxy map.</summary>
    public string SystemName => System ?? Name;
}

/// <summary>A leg of your travels between two places (x, z: the map's plane).</summary>
/// <param name="Color">Index into <see cref="GalaxyScene.Palette"/>.</param>
/// <param name="Dashed">A carrier jump.</param>
public readonly record struct MapSegment(double X1, double Z1, double X2, double Z2, int Color, bool Dashed);

/// <summary>A system you have been to.</summary>
public sealed record MapDot(MapTarget Target, int Color);

public enum MapMarkKind { Landmark, Pin, Destination, Poi }

/// <summary>A named place drawn with a symbol and its name.</summary>
public sealed record MapMark(MapTarget Target, MapMarkKind Kind, string Label, string Note);

/// <summary>Everything the galaxy map draws, made by the page from the journal, the route and the filters.</summary>
public sealed class GalaxyScene
{
    public static readonly GalaxyScene Empty = new();

    /// <summary>The colours the path and dots use, by index.</summary>
    public IReadOnlyList<Color> Palette { get; init; } = [];
    public IReadOnlyList<MapSegment> Segments { get; init; } = [];
    public IReadOnlyList<MapDot> Dots { get; init; } = [];

    /// <summary>The current route, origin first.</summary>
    public IReadOnlyList<MapTarget> Route { get; init; } = [];

    /// <summary>Where you are on the route (stops before it are flown).</summary>
    public int RouteIndex { get; init; }
    public IReadOnlyList<MapMark> Marks { get; init; } = [];
    public MapTarget? You { get; init; }
    public MapTarget? Selected { get; init; }
    public bool SectorGrid { get; init; }

    /// <summary>The galaxy's named regions, when that layer is on.</summary>
    public Journal.GalaxyRegions? Regions { get; init; }

    /// <summary>How bright the painted galaxy is, 0 to 1.</summary>
    public double GalaxyOpacity { get; init; } = 1;
}

/// <summary>
/// Where the galaxy map looks: the centre (x, z in ly) and the zoom (screen pixels per ly). The map moves it as you drag
/// and zoom; the page moves it with <see cref="FlyTo"/> and <see cref="Frame"/>.
/// </summary>
public sealed class GalaxyCamera
{
    public const double MinScale = 0.002, MaxScale = 60;

    public double CenterX { get; private set; }
    public double CenterZ { get; private set; } = Journal.Galaxy.CoreZ;
    public double Scale { get; private set; } = 0.008;

    /// <summary>The camera moved (dragged, zoomed or flown).</summary>
    public event Action? Moved;

    /// <summary>The page asks the map to fly somewhere: a centre and a zoom, or a box to fit (min x, min z, max x, max z).</summary>
    public event Action<CameraRequest>? Requested;

    public void Set(double x, double z, double scale)
    {
        if (!double.IsFinite(x) || !double.IsFinite(z) || !double.IsFinite(scale) || scale <= 0) return;
        CenterX = x;
        CenterZ = z;
        Scale = Math.Clamp(scale, MinScale, MaxScale);
        Moved?.Invoke();
    }

    /// <summary>Flies to a place; keeps the zoom unless one is given.</summary>
    public void FlyTo(double x, double z, double? scale = null) => Requested?.Invoke(new CameraRequest(x, z, x, z, scale));

    /// <summary>Flies to show the box, with a margin.</summary>
    public void Frame(double minX, double minZ, double maxX, double maxZ) => Requested?.Invoke(new CameraRequest(minX, minZ, maxX, maxZ, null));
}

public sealed record CameraRequest(double MinX, double MinZ, double MaxX, double MaxZ, double? Scale)
{
    public bool IsPoint => MinX == MaxX && MinZ == MaxZ;
}
