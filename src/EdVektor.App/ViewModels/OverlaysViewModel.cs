using System.Diagnostics;
using Avalonia.Controls;
using EdVektor.App.Overlays;

namespace EdVektor.App.ViewModels;

/// <summary>
/// System › HUD overlays: overlays on or off, only with the game in front, moving them, and for each overlay its
/// switch, size, opacity, place, layout file and a live preview.
/// </summary>
public sealed class OverlaysViewModel : ObservableObject
{
    private readonly OverlayManager _manager;

    public OverlaysViewModel(OverlayManager manager)
    {
        _manager = manager;
        // The toasts have their own page (System › Alerts › Toasts).
        Items = [.. manager.Entries.Where(e => e.Definition.Key != ToastOverlay.Key).Select(e => new OverlayItemViewModel(e, manager))];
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

    public IReadOnlyList<OverlayItemViewModel> Items { get; }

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
        }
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
