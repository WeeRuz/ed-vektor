namespace EdVektor.Journal;

/// <summary>What a landmark on the galaxy map is.</summary>
public enum LandmarkKind { Core, Hub, Frontier, Capital, Nebula }

/// <summary>A well-known place, shown on the galaxy map.</summary>
public sealed record Landmark(string Name, string System, double X, double Y, double Z, LandmarkKind Kind, string Note);

/// <summary>The galaxy's shape and the places everybody knows, in the game's coordinates (ly, Sol at 0,0,0).</summary>
public static class Galaxy
{
    /// <summary>Sagittarius A*, the black hole at the centre.</summary>
    public const double CoreX = 25.21875, CoreY = -20.90625, CoreZ = 25899.96875;

    /// <summary>The galaxy's disc reaches about this far from the core.</summary>
    public const double Radius = 45000;

    /// <summary>Boxel sectors are cubes of this size, starting at <see cref="SectorOriginX"/>, <see cref="SectorOriginZ"/>.</summary>
    public const double SectorSize = 1280;
    public const double SectorOriginX = -49985, SectorOriginY = -40985, SectorOriginZ = -24105;

    /// <summary>
    /// Famous places. Only facts (a name and where it is); nothing taken from another tool's data set.
    /// </summary>
    public static readonly IReadOnlyList<Landmark> Landmarks =
    [
        new("Sol", "Sol", 0, 0, 0, LandmarkKind.Hub, "Earth, the home of humanity"),
        new("Shinrarta Dezhra", "Shinrarta Dezhra", 55.71875, 17.59375, 27.15625, LandmarkKind.Hub, "The Pilots Federation's home, Jameson Memorial"),
        new("Achenar", "Achenar", 67.5, -119.46875, 24.84375, LandmarkKind.Capital, "Capital of the Empire"),
        new("Alioth", "Alioth", -33.65625, 72.46875, -20.65625, LandmarkKind.Capital, "Capital of the Alliance"),
        new("Pleiades", "Maia", -81.78125, -149.4375, -343.375, LandmarkKind.Nebula, "The Seven Sisters, Maia in the Pleiades nebula"),
        new("Colonia", "Colonia", -9530.5, -910.28125, 19808.125, LandmarkKind.Hub, "The colony 22,000 ly from Sol"),
        new("Sagittarius A*", "Sagittarius A*", CoreX, CoreY, CoreZ, LandmarkKind.Core, "The black hole at the heart of the galaxy"),
        new("Beagle Point", "Beagle Point", -1111.5625, -134.21875, 65269.75, LandmarkKind.Frontier, "Far side of the galaxy, 65,000 ly from Sol"),
    ];

    public static double DistanceFromSol(double x, double y, double z) => Math.Sqrt(x * x + y * y + z * z);

    public static double DistanceFromCore(double x, double y, double z) =>
        Math.Sqrt((x - CoreX) * (x - CoreX) + (y - CoreY) * (y - CoreY) + (z - CoreZ) * (z - CoreZ));
}
