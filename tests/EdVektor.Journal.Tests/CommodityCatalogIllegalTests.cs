using EdVektor.Journal;
using Xunit;

namespace EdVektor.Journal.Tests;

public class CommodityCatalogIllegalTests
{
    [Theory]
    [InlineData("basicnarcotics", true)]
    [InlineData("Slaves", true)]
    [InlineData("imperialslaves", true)]
    [InlineData("battleweapons", true)]
    [InlineData("combatstabilisers", true)]
    [InlineData("onionheadc", true)]
    [InlineData("kamitracigars", true)]
    [InlineData("reactivearmour", false)]
    [InlineData("gold", false)]
    [InlineData("basicmedicines", false)]
    public void Goods_illegal_in_some_systems_are_known(string symbol, bool illegal) =>
        Assert.Equal(illegal, CommodityCatalog.IsIllegalSomewhere(symbol));

    [Fact]
    public void By_the_shown_name_too()
    {
        Assert.True(CommodityCatalog.IsIllegalSomewhereByName("Narcotics"));
        Assert.False(CommodityCatalog.IsIllegalSomewhereByName("Polymers"));
    }
}
