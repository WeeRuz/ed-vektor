namespace EdVektor.Journal.Tests;

public class SystemAddressTests
{
    [Theory]
    [InlineData(10477373803, 0.0, 0.0, 0.0)] // Sol
    [InlineData(3238296097059, -9530.5, -910.28125, 19808.125)] // Colonia
    public void Finds_the_boxel_a_system_lies_in(long id64, double x, double y, double z)
    {
        var (pos, size) = SystemAddress.Locate(id64);
        Assert.Equal(80, size);
        Assert.InRange(Math.Abs(pos.X - x), 0, size / 2);
        Assert.InRange(Math.Abs(pos.Y - y), 0, size / 2);
        Assert.InRange(Math.Abs(pos.Z - z), 0, size / 2);
    }
}
