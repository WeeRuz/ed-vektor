using EdVektor.Services.Ui;

namespace EdVektor.Services.Tests;

public class MenuOrderTests
{
    private static List<MenuGroupEntry> Defaults() =>
    [
        new() { Name = "Cockpit", Icon = "Icon.Dashboard", Pages = ["Dashboard", "Navigation"] },
        new() { Name = "Scanners", Icon = "Icon.Exploration", Pages = ["Exploration", "Body"] },
        new() { Name = "System", Icon = "Icon.Settings", Pages = ["Settings"] },
    ];

    [Fact]
    public void NoSavedMenuGivesTheDefault()
    {
        var menu = MenuOrder.Resolve(null, Defaults());
        Assert.True(MenuOrder.IsDefault(menu, Defaults()));
        Assert.True(MenuOrder.IsDefault(MenuOrder.Resolve(new MenuFile(), Defaults()), Defaults()));
    }

    [Fact]
    public void SavedOrderAndNewGroupsAreKept()
    {
        var saved = new MenuFile
        {
            Groups =
            [
                new() { Name = "Explorer", Icon = "Icon.Pin", Pages = ["Body", "Exploration", "Navigation"] },
                new() { Name = "Cockpit", Pages = ["Dashboard"] },
                new() { Name = "Spare", Icon = "Icon.Pin", Pages = [] },
                new() { Name = "System", Icon = "Icon.Settings", Pages = ["Settings"] },
            ],
        };
        var menu = MenuOrder.Resolve(saved, Defaults());
        Assert.Equal(["Explorer", "Cockpit", "Spare", "System"], menu.Select(g => g.Name));
        Assert.Equal(["Body", "Exploration", "Navigation"], menu[0].Pages);
        Assert.Equal("Icon.Dashboard", menu[1].Icon); // no icon saved: the default group's
        Assert.Empty(menu[2].Pages);
        Assert.False(MenuOrder.IsDefault(menu, Defaults()));
    }

    [Fact]
    public void UnknownAndDoubledPagesGoAndMissingOnesComeBack()
    {
        var saved = new MenuFile
        {
            Groups =
            [
                new() { Name = "Mine", Icon = "Icon.Pin", Pages = ["Body", "Gone", "Body", "Dashboard"] },
            ],
        };
        var menu = MenuOrder.Resolve(saved, Defaults());
        Assert.Equal(["Body", "Dashboard"], menu[0].Pages);
        // The rest land in their default groups, added at the end.
        Assert.Equal(["Mine", "Cockpit", "Scanners", "System"], menu.Select(g => g.Name));
        Assert.Equal(["Navigation"], menu[1].Pages);
        Assert.Equal(["Exploration"], menu[2].Pages);
        Assert.Equal(["Settings"], menu[3].Pages);
        Assert.Equal(5, menu.Sum(g => g.Pages.Count));
    }

    [Fact]
    public void MissingPageJoinsItsGroupWhenItStillExists()
    {
        var saved = new MenuFile
        {
            Groups =
            [
                new() { Name = "system", Pages = [] },
                new() { Name = "All", Pages = ["Dashboard", "Navigation", "Exploration", "Body"] },
            ],
        };
        var menu = MenuOrder.Resolve(saved, Defaults());
        Assert.Equal(["Settings"], menu[0].Pages);
        Assert.Equal(2, menu.Count);
    }

    [Theory]
    [InlineData("  Trade   & <b>industry</b> ", "Trade & bindustry/b")]
    [InlineData("Utforskning åäö 🚀", "Utforskning åäö 🚀")]
    [InlineData("a‮b​c{0}`\\", "abc0")]
    [InlineData("   ", "")]
    [InlineData("A name that is much too long for the menu", "A name that is much too")]
    public void NamesAreCleaned(string typed, string clean) => Assert.Equal(clean, MenuOrder.CleanName(typed));

    [Fact]
    public void EmptyNameBecomesGroup()
    {
        var menu = MenuOrder.Resolve(new MenuFile { Groups = [new() { Name = "<>", Pages = ["Dashboard"] }] }, Defaults());
        Assert.Equal("Group", menu[0].Name);
    }

    [Fact]
    public void SavesAndLoads()
    {
        var path = Path.Combine(Path.GetTempPath(), "edv-menu-" + Guid.NewGuid() + ".json");
        try
        {
            var menu = MenuOrder.Resolve(null, Defaults());
            menu[0].Pages.Reverse();
            MenuOrder.Save(path, menu);
            Assert.Contains("\"groups\"", File.ReadAllText(path));
            var back = MenuOrder.Resolve(MenuOrder.Load(path), Defaults());
            Assert.Equal(["Navigation", "Dashboard"], back[0].Pages);
            File.WriteAllText(path, "{ not json");
            Assert.Null(MenuOrder.Load(path));
            MenuOrder.Delete(path);
            Assert.False(File.Exists(path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
