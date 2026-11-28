using Avalonia;
using Avalonia.Media;
using EdVektor.App.Navigation;

namespace EdVektor.App.ViewModels;

/// <summary>One section as shown in the menu and in the quick switcher.</summary>
public sealed class NavItemViewModel : ObservableObject
{
    private bool _isSelected;
    private bool _isHighlighted;
    private string _group;

    public NavItemViewModel(Section section, Action<NavItemViewModel> select)
    {
        Section = section;
        _group = section.Group;
        SelectCommand = new RelayCommand(() => select(this));
        Icon = Application.Current?.TryGetResource(section.IconKey, null, out var g) == true ? g as Geometry : null;
    }

    public Section Section { get; }
    public string Title => Section.Title;
    /// <summary>The menu group it is in now (System › Menu editor can move it).</summary>
    public string Group { get => _group; set => Set(ref _group, value); }
    public string Summary => Section.Summary;
    public Geometry? Icon { get; }
    public RelayCommand SelectCommand { get; }

    /// <summary>The section that is open.</summary>
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    /// <summary>The row the keyboard points at in the quick switcher.</summary>
    public bool IsHighlighted { get => _isHighlighted; set => Set(ref _isHighlighted, value); }
}

/// <summary>A menu group (Cockpit, Exploration, ...) and its sections.</summary>
public sealed class NavGroupViewModel : ObservableObject
{
    private bool _isActive;

    public NavGroupViewModel(string title, string iconKey, IReadOnlyList<NavItemViewModel> items, Action<NavGroupViewModel> select)
    {
        Title = title;
        Items = items;
        LastItem = items[0];
        Icon = Application.Current?.TryGetResource(iconKey, null, out var g) == true ? g as Geometry : null;
        SelectCommand = new RelayCommand(() => select(this));
    }

    public string Title { get; }

    /// <summary>The group title as the menu shows it: in capitals, like a panel label.</summary>
    public string Label => Title.ToUpperInvariant();

    public Geometry? Icon { get; }
    public IReadOnlyList<NavItemViewModel> Items { get; }
    public RelayCommand SelectCommand { get; }

    /// <summary>The section last opened in this group; choosing the group opens it again.</summary>
    public NavItemViewModel LastItem { get; set; }

    /// <summary>The open section belongs to this group.</summary>
    public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }
}
