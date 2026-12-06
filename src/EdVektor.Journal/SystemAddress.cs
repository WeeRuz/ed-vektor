namespace EdVektor.Journal;

/// <summary>
/// What a system address (id64) says about where the system is: the sector and the boxel it lies in. Good enough to
/// find systems near one that no database knows yet (to within the boxel: 10 ly for mass code a, 1 280 ly for h).
/// </summary>
public static class SystemAddress
{
    private const double SectorSize = 1280;
    private static readonly (double X, double Y, double Z) Origin = (-49985, -40985, -24105);

    /// <summary>The middle of the system's boxel, and the boxel's size (ly).</summary>
    public static ((double X, double Y, double Z) Position, double BoxelSize) Locate(long id64)
    {
        var v = (ulong)id64;
        var massCode = (int)(v & 7);
        v >>= 3;
        var bits = 7 - massCode;
        ulong Take(int n)
        {
            var x = v & ((1UL << n) - 1);
            v >>= n;
            return x;
        }
        var bz = Take(bits); var sz = Take(7);
        var by = Take(bits); var sy = Take(6);
        var bx = Take(bits); var sx = Take(7);
        var cube = 10.0 * (1 << massCode);
        double Axis(double origin, ulong sector, ulong boxel) => origin + sector * SectorSize + boxel * cube + cube / 2;
        return ((Axis(Origin.X, sx, bx), Axis(Origin.Y, sy, by), Axis(Origin.Z, sz, bz)), cube);
    }
}
