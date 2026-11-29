using System.Diagnostics;
using Avalonia.Controls;
using EdVektor.App.Overlays;

namespace EdVektor.App.ViewModels;

/// <summary>
/// System › HUD overlays. Tabs: Overlay settings (overlays on or off, only with the game in front, moving them, and
/// for each overlay its switch, size, opacity, place, layout file and a live preview) and Contextual settings (where
/// in the game each overlay shows, and whether it hides while it has nothing to show).
/// </summary>
public sealed class OverlaysViewModel : ObservableObject, IPageTabs
{
    public const string SettingsTab = "settings", ContextTab = "contextual";

    private readonly OverlayManager _manager;
    private readonly Services.SettingsStore? _store;
    private PageTabViewModel _tab;

    public OverlaysViewModel(OverlayManager manager, Services.SettingsStore? store = null)
    {
        _manager = manager;
        _store = store;
        Tabs =
        [
            new(SettingsTab, "Overlay settings", "Overlays on or off, their place, size and look.", Select),
            new(ContextTab, "Contextual settings", "Where in the game each overlay shows.", Select),
        ];
        var saved = store?.Current.SectionPages.GetValueOrDefault(nameof(Navigation.SectionId.Overlays));
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;
        Context = new OverlayContextViewModel(manager);
        // The toasts have their own page (System › Alerts › Toasts).
        Items = [.. manager.Entries.Where(e => e.Definition.Key is not (ToastOverlay.Key or AccoladeToastOverlay.Key)).Select(e => new OverlayItemViewModel(e, manager))];
        List = new OverlayListViewModel(manager);
        manager.ListChanged += () =>
        {
            foreach (var i in Items) i.RaiseDocked();
        };
        ToggleEditCommand = new RelayCommand(() =>
        {
            if (!manager.Enabled) manager.Enabled = true;
            manager.IsEditing = !manager.IsEditing;
        });
        manager.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(OverlayManager.Enabled):
                    OnPropertyChanged(nameof(Enabled));
                    foreach (var i in Items) i.Raise();
                    break;
                case nameof(OverlayManager.OnlyWithGame): OnPropertyChanged(nameof(OnlyWithGame)); break;
                case nameof(OverlayManager.IsEditing):
                    OnPropertyChanged(nameof(IsEditing));
                    OnPropertyChanged(nameof(EditButtonText));
                    break;
                case nameof(OverlayManager.StatusText): OnPropertyChanged(nameof(StatusText)); break;
                case nameof(OverlayManager.HotkeysOk): OnPropertyChanged(nameof(HotkeysFailed)); break;
            }
        };
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }
    public bool IsSettingsTab => _tab.Key == SettingsTab;
    public bool IsContextTab => _tab.Key == ContextTab;

    private void Select(PageTabViewModel tab)
    {
        if (tab == _tab) return;
        _tab.IsSelected = false;
        _tab = tab;
        tab.IsSelected = true;
        OnPropertyChanged(nameof(IsSettingsTab));
        OnPropertyChanged(nameof(IsContextTab));
        if (_store is null) return;
        _store.Current.SectionPages[nameof(Navigation.SectionId.Overlays)] = tab.Key;
        _store.Save();
    }

    public IReadOnlyList<OverlayItemViewModel> Items { get; }
    public OverlayListViewModel List { get; }
    public OverlayContextViewModel Context { get; }

    public bool Enabled { get => _manager.Enabled; set => _manager.Enabled = value; }
    public bool OnlyWithGame { get => _manager.OnlyWithGame; set => _manager.OnlyWithGame = value; }
    public bool IsEditing => _manager.IsEditing;
    public string EditButtonText => IsEditing ? "Done moving" : "Move overlays";
    public string StatusText => _manager.StatusText;
    public bool HotkeysFailed => _manager.HotkeysOk == false;
    public RelayCommand ToggleEditCommand { get; }
}

/// <summary>One overlay on the page.</summary>
public sealed class OverlayItemViewModel : ObservableObject
{
    private readonly OverlayEntry _entry;
    private readonly OverlayManager _manager;
    private Control? _preview;

    public OverlayItemViewModel(OverlayEntry entry, OverlayManager manager)
    {
        _entry = entry;
        _manager = manager;
        ResetPlaceCommand = new RelayCommand(entry.ResetPlace);
        EditLayoutCommand = new RelayCommand(EditLayout);
        UseBuiltInCommand = new RelayCommand(entry.Layout.UseBuiltIn);
        OpenFolderCommand = new RelayCommand(() => Open(OverlayLayout.UserFolder, folder: true));
        entry.Layout.Changed += () =>
        {
            _preview = null;
            Raise();
        };
        entry.LookChanged += () =>
        {
            OverlayLook.ApplyBackground(_preview, Opacity);
            OnPropertyChanged(nameof(Scale));
            OnPropertyChanged(nameof(ScaleText));
            OnPropertyChanged(nameof(Opacity));
            OnPropertyChanged(nameof(OpacityText));
        };
    }

    public string Key => _entry.Definition.Key;
    public string Title => _entry.Definition.Title;
    public string Description => _entry.Definition.Description;
    public Avalonia.Media.Geometry? Icon =>
        Avalonia.Application.Current?.TryGetResource(_entry.Definition.IconKey, null, out var g) == true ? g as Avalonia.Media.Geometry : null;

    public bool Enabled
    {
        get => _entry.Settings.Enabled;
        set
        {
            if (_entry.Settings.Enabled == value) return;
            _entry.Settings.Enabled = value;
            _manager.SaveSoon();
            _manager.Update();
            OnPropertyChanged();
            if (_entry.IsDocked) _manager.RaiseListChanged();
        }
    }

    /// <summary>It can go into the overlay list (every overlay but the toasts).</summary>
    public bool CanDock => _entry.CanDock;

    /// <summary>In the overlay list (true) or placed on its own.</summary>
    public bool Docked
    {
        get => _entry.IsDocked;
        set => _manager.SetDocked(_entry, value);
    }

    public bool OnOwn => !_entry.IsDocked;

    internal void RaiseDocked()
    {
        OnPropertyChanged(nameof(Docked));
        OnPropertyChanged(nameof(OnOwn));
    }

    public double Scale { get => _entry.Settings.Scale; set => _entry.SetScale(value); }
    public string ScaleText => $"{_entry.Settings.Scale * 100:0} %";
    public double MinScale => OverlayItemSettings.MinScale;
    public double MaxScale => OverlayItemSettings.MaxScale;

    public double Opacity { get => _entry.Settings.Opacity; set => _entry.SetOpacity(value); }
    public string OpacityText => $"{_entry.Settings.Opacity * 100:0} %";
    public double MinOpacity => OverlayItemSettings.MinOpacity;

    /// <summary>The overlay as it looks in the game, with the same data, built from the same layout.</summary>
    public Control? Preview
    {
        get
        {
            if (_preview is null && _entry.Layout.Build() is { } c)
            {
                c.DataContext = _entry.Data;
                _preview = c;
                OverlayLook.ApplyBackground(c, Opacity);
            }
            return _preview;
        }
    }

    public bool IsCustom => _entry.Layout.IsCustom;
    public string LayoutText => IsCustom
        ? "Your own layout: " + _entry.Layout.UserFile
        : "The built-in layout. Edit layout makes a copy of your own and opens it; save it and the overlay changes at once.";
    public string? Error => _entry.Layout.Error;
    public bool HasError => Error is not null;
    public string ErrorText => "The layout file has an error, so the last layout that worked is shown: " + Error;

    public RelayCommand ResetPlaceCommand { get; }
    public RelayCommand EditLayoutCommand { get; }
    public RelayCommand UseBuiltInCommand { get; }
    public RelayCommand OpenFolderCommand { get; }

    private void EditLayout()
    {
        try
        {
            Open(_entry.Layout.EnsureUserFile(), folder: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Could not make the overlay layout file: " + ex.Message);
        }
        Raise();
    }

    private static void Open(string path, bool folder)
    {
        try
        {
            if (folder) Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Could not open {path}: {ex.Message}");
        }
    }

    internal void Raise()
    {
        foreach (var n in new[] { nameof(Enabled), nameof(Preview), nameof(IsCustom), nameof(LayoutText), nameof(Error), nameof(HasError), nameof(ErrorText) })
            OnPropertyChanged(n);
    }
}

/// <summary>The overlay list on System › HUD overlays: its overlays in order, its size, opacity and place, and a preview.</summary>
public sealed class OverlayListViewModel : ObservableObject
{
    private readonly OverlayManager _manager;
    private Control? _preview;

    public OverlayListViewModel(OverlayManager manager)
    {
        _manager = manager;
        ResetPlaceCommand = new RelayCommand(manager.List.ResetPlace);
        MoveCommand = new RelayCommand(() => manager.ToggleEditing(OverlayList.Key));
        manager.ListChanged += Refresh;
        foreach (var e in manager.Entries) e.Layout.Changed += () => { if (e.IsDocked) Refresh(); };
        manager.List.LookChanged += () =>
        {
            OverlayLook.ApplyBackgroundToChildren(_preview as Panel, Opacity);
            OnPropertyChanged(nameof(Scale));
            OnPropertyChanged(nameof(ScaleText));
            OnPropertyChanged(nameof(Opacity));
            OnPropertyChanged(nameof(OpacityText));
        };
        manager.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(OverlayManager.IsEditing)) OnPropertyChanged(nameof(MoveText));
        };
        Refresh();
    }

    public System.Collections.ObjectModel.ObservableCollection<OverlayListRow> Rows { get; } = [];
    public bool HasRows => Rows.Count > 0;
    public bool IsEmpty => Rows.Count == 0;

    public double Scale { get => _manager.List.Settings.Scale; set => _manager.List.SetScale(value); }
    public string ScaleText => $"{_manager.List.Settings.Scale * 100:0} %";
    public double MinScale => OverlayItemSettings.MinScale;
    public double MaxScale => OverlayItemSettings.MaxScale;

    public double Opacity { get => _manager.List.Settings.Opacity; set => _manager.List.SetOpacity(value); }
    public string OpacityText => $"{_manager.List.Settings.Opacity * 100:0} %";
    public double MinOpacity => OverlayItemSettings.MinOpacity;

    public string MoveText => _manager.IsEditing ? "Done moving" : "Move the list";

    /// <summary>The list as it looks in the game: the overlays in it that are on, one under the other.</summary>
    public Control? Preview => _preview ??= BuildPreview();

    private Control BuildPreview()
    {
        var panel = _manager.List.BuildPanel(all: true);
        OverlayLook.ApplyBackgroundToChildren(panel, Opacity);
        return panel;
    }

    public RelayCommand ResetPlaceCommand { get; }
    public RelayCommand MoveCommand { get; }

    private void Refresh()
    {
        Rows.Clear();
        var members = _manager.List.Members;
        for (var i = 0; i < members.Count; i++)
            Rows.Add(new OverlayListRow(members[i], _manager, first: i == 0, last: i == members.Count - 1));
        _preview = null;
        OnPropertyChanged(nameof(Preview));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(IsEmpty));
    }
}

/// <summary>One overlay in the overlay list, with buttons to move it up or down or take it out.</summary>
public sealed class OverlayListRow
{
    public OverlayListRow(OverlayEntry entry, OverlayManager manager, bool first, bool last)
    {
        Title = entry.Definition.Title;
        IsOff = !entry.Settings.Enabled;
        Icon = Avalonia.Application.Current?.TryGetResource(entry.Definition.IconKey, null, out var g) == true ? g as Avalonia.Media.Geometry : null;
        CanUp = !first;
        CanDown = !last;
        UpCommand = new RelayCommand(() => manager.MoveInList(entry, -1));
        DownCommand = new RelayCommand(() => manager.MoveInList(entry, +1));
        TakeOutCommand = new RelayCommand(() => manager.SetDocked(entry, false));
    }

    public string Title { get; }
    public bool IsOff { get; }
    public Avalonia.Media.Geometry? Icon { get; }
    public bool CanUp { get; }
    public bool CanDown { get; }

    // The top one has no up, the last no down: the button keeps its place, unseen, so the rows line up.
    public double UpOpacity => CanUp ? 1 : 0;
    public double DownOpacity => CanDown ? 1 : 0;
    public RelayCommand UpCommand { get; }
    public RelayCommand DownCommand { get; }
    public RelayCommand TakeOutCommand { get; }
}

/// <summary>
/// System › HUD overlays › Contextual settings: a row per overlay with a switch for every place or screen the game
/// tells the app it is on (Status.json), and whether it hides while it has nothing to show. Where you are now is lit.
/// </summary>
public sealed class OverlayContextViewModel : ObservableObject
{
    private readonly OverlayManager _manager;

    public OverlayContextViewModel(OverlayManager manager)
    {
        _manager = manager;
        Modes = [.. EdVektor.Journal.GameModes.All.Select(m => new OverlayModeHeader(m, manager))];
        Rows = [.. manager.Entries.Where(e => e.Definition.IsContextual).Select(e => new OverlayContextRow(e, manager))];
        ResetAllCommand = new RelayCommand(() =>
        {
            foreach (var e in manager.Entries) e.ResetContext();
        });
        manager.ContextChanged += Refresh;
        manager.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(OverlayManager.Mode)) Refresh();
        };
    }

    public IReadOnlyList<OverlayModeHeader> Modes { get; }
    public IReadOnlyList<OverlayContextRow> Rows { get; }
    public RelayCommand ResetAllCommand { get; }

    /// <summary>"Supercruise", or why it is not known.</summary>
    public string ModeText => _manager.ModeText;
    public bool IsModeKnown => _manager.Mode is not null;

    private void Refresh()
    {
        OnPropertyChanged(nameof(ModeText));
        OnPropertyChanged(nameof(IsModeKnown));
        foreach (var m in Modes) m.Refresh();
        foreach (var r in Rows) r.Refresh();
    }
}

/// <summary>A column: one place or screen in the game.</summary>
public sealed class OverlayModeHeader(EdVektor.Journal.GameMode mode, OverlayManager manager) : ObservableObject
{
    public EdVektor.Journal.GameMode Mode => mode;
    public string Label => EdVektor.Journal.GameModes.Label(mode);

    /// <summary>You are here now.</summary>
    public bool IsCurrent => manager.Mode == mode;

    internal void Refresh() => OnPropertyChanged(nameof(IsCurrent));
}

/// <summary>One overlay's row: a switch per place or screen, and Hide when empty.</summary>
public sealed class OverlayContextRow : ObservableObject
{
    private readonly OverlayEntry _entry;
    private readonly OverlayManager _manager;

    public OverlayContextRow(OverlayEntry entry, OverlayManager manager)
    {
        _entry = entry;
        _manager = manager;
        Cells = [.. EdVektor.Journal.GameModes.All.Select(m => new OverlayContextCell(entry, m, manager))];
        ResetCommand = new RelayCommand(entry.ResetContext);
    }

    public string Title => _entry.Definition.Title;
    public Avalonia.Media.Geometry? Icon =>
        Avalonia.Application.Current?.TryGetResource(_entry.Definition.IconKey, null, out var g) == true ? g as Avalonia.Media.Geometry : null;

    public IReadOnlyList<OverlayContextCell> Cells { get; }

    public bool CanHideWhenEmpty => _entry.CanHideWhenEmpty;
    public bool HideWhenEmpty { get => _entry.HidesWhenEmpty; set => _entry.HidesWhenEmpty = value; }

    /// <summary>Switched off on Overlay settings: the switches here wait until it is on.</summary>
    public bool IsOff => !_entry.Settings.Enabled;
    public double RowOpacity => IsOff ? 0.45 : 1;

    /// <summary>"Showing now", "Hidden here", "Nothing to show", "Off".</summary>
    public string NowText =>
        IsOff ? "Off"
        : _manager.Mode is { } m && !_entry.ShowsIn(m) ? "Hidden here"
        : _entry.HidesWhenEmpty && _entry.IsEmpty ? "Nothing to show"
        : _manager.Mode is null ? "Game not running"
        : "Showing now";

    public bool IsShowingNow => NowText == "Showing now";

    public RelayCommand ResetCommand { get; }

    internal void Refresh()
    {
        foreach (var c in Cells) c.Refresh();
        foreach (var n in new[] { nameof(HideWhenEmpty), nameof(IsOff), nameof(RowOpacity), nameof(NowText), nameof(IsShowingNow) }) OnPropertyChanged(n);
    }
}

/// <summary>One switch: the overlay shows in this place or screen.</summary>
public sealed class OverlayContextCell(OverlayEntry entry, EdVektor.Journal.GameMode mode, OverlayManager manager) : ObservableObject
{
    public bool IsOn { get => entry.ShowsIn(mode); set => entry.SetShowsIn(mode, value); }

    /// <summary>You are here now: the column is lit.</summary>
    public bool IsCurrent => manager.Mode == mode;

    public string Tip => $"{entry.Definition.Title} in {EdVektor.Journal.GameModes.Label(mode)}";

    internal void Refresh()
    {
        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(IsCurrent));
    }
}
