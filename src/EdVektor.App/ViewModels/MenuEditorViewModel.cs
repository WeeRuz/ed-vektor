using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Media;
using EdVektor.App.Navigation;
using EdVektor.Services.Ui;

namespace EdVektor.App.ViewModels;

/// <summary>
/// System › Menu editor: lay the menu out yourself. Move pages up and down and between groups, put the groups in
/// order, rename them, give them an icon, make new ones and remove empty ones. Every change applies at once and is
/// saved to menu.json (next to settings.json), so the file can be handed on; Reset goes back to the default menu.
/// </summary>
public sealed class MenuEditorViewModel : ObservableObject
{
    private readonly MainViewModel _shell;
    private bool _building;
    private bool _committing;
    private bool _confirmingReset;

    public MenuEditorViewModel(MainViewModel shell)
    {
        _shell = shell;
        Icons = [.. Sections.GroupIcons.Select(k => new IconChoice(k))];
        NewGroupCommand = new RelayCommand(NewGroup);
        ResetCommand = new RelayCommand(() =>
        {
            if (!ConfirmingReset) { ConfirmingReset = true; return; }
            ConfirmingReset = false;
            _shell.SetMenu(null);
        });
        KeepCommand = new RelayCommand(() => ConfirmingReset = false);
        OpenFolderCommand = new RelayCommand(OpenFolder);
        Build();
        // A change made here is already on screen: only the arrows and counts need a look. A change from elsewhere
        // (Reset) builds the list again.
        shell.MenuChanged += () => { if (_committing) Refresh(); else Build(); };
    }

    public ObservableCollection<MenuEditGroup> Groups { get; } = [];
    public IReadOnlyList<IconChoice> Icons { get; }
    public RelayCommand NewGroupCommand { get; }
    public RelayCommand ResetCommand { get; }
    public RelayCommand KeepCommand { get; }
    public RelayCommand OpenFolderCommand { get; }

    public string MenuPath => _shell.MenuPath;

    /// <summary>You have a menu of your own (menu.json is there); without one the default menu is used.</summary>
    public bool IsCustom => File.Exists(_shell.MenuPath);
    public string StateText => IsCustom ? "Your own menu, saved in menu.json." : "The default menu. Change anything and it is saved as your own.";
    public string CountText => $"{Groups.Count(g => g.Pages.Count > 0)} groups, {Groups.Sum(g => g.Pages.Count)} pages";

    /// <summary>Reset was pressed once: it asks once more.</summary>
    public bool ConfirmingReset
    {
        get => _confirmingReset;
        private set
        {
            if (Set(ref _confirmingReset, value)) OnPropertyChanged(nameof(NotConfirmingReset));
        }
    }
    public bool NotConfirmingReset => !ConfirmingReset;

    /// <summary>The groups and pages as the menu has them now.</summary>
    private void Build()
    {
        _building = true;
        try
        {
            Groups.Clear();
            foreach (var g in _shell.Menu) Groups.Add(new MenuEditGroup(this, g));
        }
        finally
        {
            _building = false;
        }
        Refresh();
    }

    /// <summary>Which arrows can be used, and the counts and state at the top.</summary>
    private void Refresh()
    {
        for (var i = 0; i < Groups.Count; i++) Groups[i].Place(i, Groups.Count);
        OnPropertyChanged(nameof(IsCustom));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(CountText));
    }

    /// <summary>Applies and saves the menu as the editor has it.</summary>
    internal void Commit()
    {
        if (_building) return;
        ConfirmingReset = false;
        _committing = true;
        try
        {
            _shell.SetMenu([.. Groups.Select(g => g.ToEntry())]);
        }
        finally
        {
            _committing = false;
        }
    }

    internal bool IsBuilding => _building;

    internal void MoveGroup(MenuEditGroup group, int delta)
    {
        var i = Groups.IndexOf(group);
        var j = i + delta;
        if (i < 0 || j < 0 || j >= Groups.Count) return;
        Groups.Move(i, j);
        Commit();
    }

    internal void RemoveGroup(MenuEditGroup group)
    {
        if (group.Pages.Count > 0) return;
        Groups.Remove(group);
        Commit();
    }

    /// <summary>
    /// One step up or down. At the top of a group a page goes to the bottom of the group above, at the bottom to the
    /// top of the group below.
    /// </summary>
    internal void MovePage(MenuEditPage page, int delta)
    {
        var gi = Groups.IndexOf(page.Owner);
        if (gi < 0) return;
        var pages = page.Owner.Pages;
        var pi = pages.IndexOf(page);
        if (pi + delta >= 0 && pi + delta < pages.Count) pages.Move(pi, pi + delta);
        else if (delta < 0 && gi > 0) { pages.RemoveAt(pi); Groups[gi - 1].Pages.Add(page); }
        else if (delta > 0 && gi < Groups.Count - 1) { pages.RemoveAt(pi); Groups[gi + 1].Pages.Insert(0, page); }
        else return;
        Commit();
    }

    /// <summary>Moves a page to the bottom of another group.</summary>
    internal void MovePage(MenuEditPage page, MenuEditGroup to)
    {
        if (to == page.Owner || !Groups.Contains(to)) return;
        page.Owner.Pages.Remove(page);
        to.Pages.Add(page);
        Commit();
    }

    /// <summary>A name no other group has (a number added if needed).</summary>
    internal string UniqueName(string name, MenuEditGroup? except)
    {
        bool Taken(string n) => Groups.Any(g => g != except && string.Equals(g.Name, n, StringComparison.OrdinalIgnoreCase));
        if (!Taken(name)) return name;
        for (var n = 2; ; n++)
        {
            var suffix = " " + n;
            var candidate = (name.Length + suffix.Length > MenuOrder.MaxName ? name[..(MenuOrder.MaxName - suffix.Length)].TrimEnd() : name) + suffix;
            if (!Taken(candidate)) return candidate;
        }
    }

    private void NewGroup()
    {
        Groups.Add(new MenuEditGroup(this, new MenuGroupEntry { Name = UniqueName("New group", null), Icon = "Icon.Pin" }));
        Commit();
    }

    private void OpenFolder()
    {
        var folder = Path.GetDirectoryName(_shell.MenuPath)!;
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Could not open {folder}: {ex.Message}");
        }
    }
}

/// <summary>An icon a group can have.</summary>
public sealed class IconChoice(string key)
{
    public string Key { get; } = key;
    public Geometry? Glyph { get; } = Application.Current?.TryGetResource(key, null, out var g) == true ? g as Geometry : null;
    public string Label { get; } = key.StartsWith("Icon.", StringComparison.Ordinal) ? key[5..] : key;
}

/// <summary>One group in the menu editor.</summary>
public sealed class MenuEditGroup : ObservableObject
{
    private readonly MenuEditorViewModel _editor;
    private string _name;
    private IconChoice? _icon;
    private bool _canUp;
    private bool _canDown;

    public MenuEditGroup(MenuEditorViewModel editor, MenuGroupEntry entry)
    {
        _editor = editor;
        _name = entry.Name;
        _icon = editor.Icons.FirstOrDefault(i => i.Key == entry.Icon) ?? editor.Icons.FirstOrDefault(i => i.Key == "Icon.Settings");
        foreach (var p in entry.Pages)
            if (Enum.TryParse<SectionId>(p, out var id) && Sections.All.FirstOrDefault(s => s.Id == id) is { } section)
                Pages.Add(new MenuEditPage(editor, this, section));
        Pages.CollectionChanged += (_, _) =>
        {
            foreach (var page in Pages) page.Owner = this;
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(CountText));
        };
        UpCommand = new RelayCommand(() => editor.MoveGroup(this, -1));
        DownCommand = new RelayCommand(() => editor.MoveGroup(this, 1));
        RemoveCommand = new RelayCommand(() => editor.RemoveGroup(this));
    }

    public ObservableCollection<MenuEditPage> Pages { get; } = [];
    public IReadOnlyList<IconChoice> Icons => _editor.Icons;
    public RelayCommand UpCommand { get; }
    public RelayCommand DownCommand { get; }
    public RelayCommand RemoveCommand { get; }

    /// <summary>The group's name; a typed one is cleaned, and an empty one keeps the old name.</summary>
    public string Name
    {
        get => _name;
        set
        {
            var clean = MenuOrder.CleanName(value);
            if (clean.Length == 0 || clean == _name)
            {
                OnPropertyChanged();
                return;
            }
            _name = _editor.UniqueName(clean, this);
            OnPropertyChanged();
            _editor.Commit();
        }
    }

    public IconChoice? Icon
    {
        get => _icon;
        set
        {
            if (value is null || !Set(ref _icon, value)) return;
            _editor.Commit();
        }
    }

    public bool IsEmpty => Pages.Count == 0;
    public string CountText => Pages.Count switch { 0 => "Empty: not in the menu", 1 => "1 page", var n => $"{n} pages" };
    public bool CanUp { get => _canUp; private set => Set(ref _canUp, value); }
    public bool CanDown { get => _canDown; private set => Set(ref _canDown, value); }

    internal void Place(int index, int count)
    {
        CanUp = index > 0;
        CanDown = index < count - 1;
        for (var i = 0; i < Pages.Count; i++) Pages[i].Place(index == 0 && i == 0, index == count - 1 && i == Pages.Count - 1);
    }

    public MenuGroupEntry ToEntry() => new() { Name = _name, Icon = _icon?.Key, Pages = [.. Pages.Select(p => p.Section.Id.ToString())] };
}

/// <summary>One page in the menu editor.</summary>
public sealed class MenuEditPage : ObservableObject
{
    private readonly MenuEditorViewModel _editor;
    private MenuEditGroup _owner;
    private bool _canUp;
    private bool _canDown;

    public MenuEditPage(MenuEditorViewModel editor, MenuEditGroup owner, Section section)
    {
        _editor = editor;
        _owner = owner;
        Section = section;
        Icon = Application.Current?.TryGetResource(section.IconKey, null, out var g) == true ? g as Geometry : null;
        UpCommand = new RelayCommand(() => editor.MovePage(this, -1));
        DownCommand = new RelayCommand(() => editor.MovePage(this, 1));
    }

    public Section Section { get; }
    public MenuEditGroup Owner
    {
        get => _owner;
        internal set
        {
            if (Set(ref _owner, value)) OnPropertyChanged(nameof(Group));
        }
    }
    public string Title => Section.Title;
    public string Summary => Section.Summary;
    public Geometry? Icon { get; }
    public RelayCommand UpCommand { get; }
    public RelayCommand DownCommand { get; }
    public bool CanUp { get => _canUp; private set => Set(ref _canUp, value); }
    public bool CanDown { get => _canDown; private set => Set(ref _canDown, value); }

    /// <summary>The groups it can be moved to (the "Group" picker).</summary>
    public ObservableCollection<MenuEditGroup> Groups => _editor.Groups;

    /// <summary>The group it is in; picking another moves it to the bottom of that group.</summary>
    public MenuEditGroup? Group
    {
        get => Owner;
        set
        {
            if (value is null || value == Owner || _editor.IsBuilding) return;
            _editor.MovePage(this, value);
        }
    }

    internal void Place(bool first, bool last)
    {
        CanUp = !first;
        CanDown = !last;
    }
}
