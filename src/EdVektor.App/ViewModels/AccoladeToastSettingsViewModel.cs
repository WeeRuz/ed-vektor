using Avalonia.Controls;
using Avalonia.Threading;
using EdVektor.App.Overlays;
using EdVektor.App.Services;
using EdVektor.Services.Accolades;
using EdVektor.Services.Ui;

namespace EdVektor.App.ViewModels;

/// <summary>
/// System › Alerts › Accolades: the gold accolade toast. Its own strip (on or off, size, opacity, place, layout), how
/// long and how many, which accolades give one, the chime and the voice, with a preview from the same layout and Test
/// buttons.
/// </summary>
public sealed class AccoladeToastSettingsViewModel : ObservableObject
{
    private readonly AccoladeService _accolades;
    private readonly OverlayManager _overlays;
    private readonly OverlayEntry _entry;
    private readonly AccoladeToastOverlay _preview;
    private Control? _previewControl;

    public AccoladeToastSettingsViewModel(AccoladeService accolades, OverlayManager overlays)
    {
        _accolades = accolades;
        _overlays = overlays;
        _entry = overlays.Entries.First(e => e.Definition.Key == AccoladeToastOverlay.Key);
        Toast = new OverlayItemViewModel(_entry, overlays);
        _preview = new AccoladeToastOverlay(accolades.Settings);
        FillPreview();
        _entry.Layout.Changed += () =>
        {
            _previewControl = null;
            OnPropertyChanged(nameof(Preview));
        };
        MoveCommand = new RelayCommand(() => overlays.ToggleEditing(AccoladeToastOverlay.Key));
        TestRecordCommand = new RelayCommand(() => accolades.Test(AccoladeKind.Record));
        TestFindCommand = new RelayCommand(() => accolades.Test(AccoladeKind.Find));
        TestMilestoneCommand = new RelayCommand(() => accolades.Test(AccoladeKind.Milestone));
        TestMissionCommand = new RelayCommand(() => accolades.Test(AccoladeKind.Mission));
        overlays.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(OverlayManager.IsEditing)) return;
            OnPropertyChanged(nameof(IsMoving));
            OnPropertyChanged(nameof(MoveButtonText));
        };
        accolades.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(AccoladeService.Edge)) return;
            OnPropertyChanged(nameof(EdgeText));
            _preview.SettingsChanged();
        };
    }

    private AccoladeSettings S => _accolades.Settings;

    /// <summary>The strip's switch, size, opacity, place and layout, as on System › HUD overlays.</summary>
    public OverlayItemViewModel Toast { get; }

    public bool Records { get => S.Records; set => Change(S.Records, value, v => S.Records = v); }
    public bool Finds { get => S.Finds; set => Change(S.Finds, value, v => S.Finds = v); }
    public bool Milestones { get => S.Milestones; set => Change(S.Milestones, value, v => S.Milestones = v); }
    public bool Missions { get => S.Missions; set => Change(S.Missions, value, v => S.Missions = v); }
    public bool Voice { get => S.Voice; set => Change(S.Voice, value, v => S.Voice = v); }
    public bool Sound { get => S.Sound; set => Change(S.Sound, value, v => S.Sound = v); }

    public bool ShowWithoutGame
    {
        get => S.ShowWithoutGame;
        set
        {
            if (!Change(S.ShowWithoutGame, value, v => S.ShowWithoutGame = v)) return;
            _overlays.Update();
        }
    }

    public double Volume
    {
        get => S.Volume;
        set
        {
            value = Math.Round(Math.Clamp(value, 0, 1), 2);
            if (!Change(S.Volume, value, v => S.Volume = v)) return;
            OnPropertyChanged(nameof(VolumeText));
        }
    }

    public string VolumeText => $"{S.Volume * 100:0} %";

    public double Seconds
    {
        get => S.Seconds;
        set
        {
            value = Math.Round(Math.Clamp(value, AccoladeSettings.MinSeconds, AccoladeSettings.MaxSeconds));
            if (!Change(S.Seconds, value, v => S.Seconds = v)) return;
            OnPropertyChanged(nameof(SecondsText));
        }
    }

    public string SecondsText => $"{S.Seconds:0} s";
    public double MinSeconds => AccoladeSettings.MinSeconds;
    public double MaxSeconds => AccoladeSettings.MaxSeconds;

    public double MaxShown
    {
        get => S.MaxShown;
        set
        {
            var n = (int)Math.Round(Math.Clamp(value, AccoladeSettings.MinShown, AccoladeSettings.MaxShownLimit));
            if (n == S.MaxShown) return;
            S.MaxShown = n;
            _accolades.SettingsChanged();
            FillPreview();
            OnPropertyChanged();
            OnPropertyChanged(nameof(MaxShownText));
        }
    }

    public string MaxShownText => S.MaxShown == 1 ? "1 toast" : $"{S.MaxShown} toasts";
    public double MinShown => AccoladeSettings.MinShown;
    public double MaxShownLimit => AccoladeSettings.MaxShownLimit;

    public RelayCommand MoveCommand { get; }
    public bool IsMoving => _overlays.IsBeingMoved(_entry);
    public string MoveButtonText => IsMoving ? "Done moving" : "Move";

    public string EdgeText => _accolades.Edge switch
    {
        ScreenEdge.Left => "Against the left edge: accolades slide in from the left.",
        ScreenEdge.Right => "Against the right edge: accolades slide in from the right.",
        ScreenEdge.Bottom => "Against the bottom edge: accolades slide up from the bottom, newest at the bottom.",
        _ => "Against the top edge: accolades slide down from the top.",
    };

    public RelayCommand TestRecordCommand { get; }
    public RelayCommand TestFindCommand { get; }
    public RelayCommand TestMilestoneCommand { get; }
    public RelayCommand TestMissionCommand { get; }

    /// <summary>The accolade strip with example toasts, from the same layout as in the game.</summary>
    public Control? Preview
    {
        get
        {
            if (_previewControl is null && _entry.Layout.Build() is { } c)
            {
                c.DataContext = _preview;
                _previewControl = c;
            }
            return _previewControl;
        }
    }

    private void FillPreview()
    {
        var now = DateTimeOffset.Now;
        _preview.ShowStill(new[] { AccoladeKind.Milestone, AccoladeKind.Find, AccoladeKind.Record }
            .TakeLast(S.MaxShown).Select(k => AccoladeToastOverlay.Sample(k, now)));
        _preview.SettingsChanged();
    }

    private bool Change<T>(T old, T value, Action<T> set, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(old, value)) return false;
        set(value);
        _accolades.SettingsChanged();
        OnPropertyChanged(name);
        return true;
    }
}
