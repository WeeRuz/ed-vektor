using Avalonia;
using Avalonia.Media;
using EdHelper.App.Navigation;

namespace EdHelper.App.ViewModels;

/// <summary>One section as shown in the menu and in the quick switcher.</summary>
public sealed class NavItemViewModel : ObservableObject
{
    private bool _isSelected;
    private bool _isHighlighted;

    public NavItemViewModel(Section section, Action<NavItemViewModel> select)
    {
        Section = section;
        SelectCommand = new RelayCommand(() => select(this));
        Icon = Application.Current?.TryGetResource(section.IconKey, null, out var g) == true ? g as Geometry : null;
    }

    public Section Section { get; }
    public string Title => Section.Title;
    public string Group => Section.Group;
    public string Summary => Section.Summary;
    public Geometry? Icon { get; }
    public RelayCommand SelectCommand { get; }

    /// <summary>The section that is open.</summary>
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    /// <summary>The row the keyboard points at in the quick switcher.</summary>
    public bool IsHighlighted { get => _isHighlighted; set => Set(ref _isHighlighted, value); }
}

public sealed record NavGroupViewModel(string Title, IReadOnlyList<NavItemViewModel> Items)
{
    /// <summary>The group title as the menu shows it: in capitals, like a panel label.</summary>
    public string Label => Title.ToUpperInvariant();
}
