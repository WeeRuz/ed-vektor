using EdHelper.App.Navigation;

namespace EdHelper.App.ViewModels;

/// <summary>Content for a section that is not built yet.</summary>
public sealed class PlaceholderViewModel(NavItemViewModel item)
{
    public NavItemViewModel Item { get; } = item;
}
