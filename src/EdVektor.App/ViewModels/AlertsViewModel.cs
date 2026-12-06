using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Threading;
using EdVektor.App.Navigation;
using EdVektor.App.Overlays;
using EdVektor.App.Services;
using EdVektor.Services.Alerts;
using EdVektor.Services.Ui;
using EdVektor.Voice;

namespace EdVektor.App.ViewModels;

/// <summary>
/// System › Alerts: how the app tells you things. Tabs: Alerts (each kind's toast and voice switch, a Test button,
/// and the log of alerts given), Toasts (how long, how many, which side, with the game or always, size, place, layout
/// and a preview) and Voice (the voice the alerts speak with).
/// </summary>
public sealed class AlertsViewModel : ObservableObject, IPageTabs
{
    public const string AlertsTab = "alerts", ToastsTab = "toasts", AccoladesTab = "accolades", VoiceTab = "voice";
    private readonly SettingsStore _store;
    private readonly AlertService _alerts;
    private readonly OverlayEntry _toastEntry;
    private readonly OverlayManager _overlays;
    private readonly ToastOverlay _preview;
    private PageTabViewModel _tab;
    private Control? _previewControl;

    public AlertsViewModel(VoiceService voice, SettingsStore store, AlertService alerts, OverlayManager overlays, AlertWatcher watcher,
        AccoladeService? accolades = null)
    {
        _store = store;
        _alerts = alerts;
        _overlays = overlays;
        Voice = new VoiceSettingsViewModel(voice, store);
        Tabs =
        [
            new(AlertsTab, "Alerts", "What the app tells you about, as a toast, out loud or both.", Select),
            new(ToastsTab, "Toasts", "The notes that slide in at the edge of the screen: how long, how many, where.", Select),
            new(AccoladesTab, "Accolades", "The gold toast for a record beaten, a rare find or a milestone: where, how long, its chime and voice.", Select),
            new(VoiceTab, "Voice", "The voice the app speaks with: KittenTTS, your own mixes or a Windows voice.", Select),
        ];
        Builder = new CustomAlertBuilderViewModel(alerts, watcher);
        if (accolades is not null) Accolades = new AccoladeToastSettingsViewModel(accolades, overlays);
        FillKinds();
        alerts.CustomListChanged += FillKinds;
        _toastEntry = overlays.Entries.First(e => e.Definition.Key == ToastOverlay.Key);
        Toast = new OverlayItemViewModel(_toastEntry, overlays);
        _preview = new ToastOverlay(alerts.Settings);
        FillPreview();
        _toastEntry.Layout.Changed += () =>
        {
            _previewControl = null;
            OnPropertyChanged(nameof(Preview));
        };

        ClearLogCommand = new RelayCommand(alerts.ClearLog);
        HushCommand = new RelayCommand(alerts.Hush);
        TestStackCommand = new RelayCommand(TestStack);
        MoveCommand = new RelayCommand(() => overlays.ToggleEditing(ToastOverlay.Key));
        overlays.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(OverlayManager.IsEditing)) return;
            OnPropertyChanged(nameof(IsMoving));
            OnPropertyChanged(nameof(MoveButtonText));
        };
        alerts.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(AlertService.Edge)) return;
            OnPropertyChanged(nameof(EdgeText));
            _preview.SettingsChanged();
            _previewControl = null;
            OnPropertyChanged(nameof(Preview));
        };
        alerts.Log.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoLog));
        Voice.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(VoiceSettingsViewModel.Enabled)) OnPropertyChanged(nameof(VoiceOff));
        };

        var saved = store.Current.SectionPages.GetValueOrDefault(nameof(SectionId.Alerts));
        _tab = Tabs.FirstOrDefault(t => t.Key == saved) ?? Tabs[0];
        _tab.IsSelected = true;
        if (IsVoiceTab) Voice.WarmUp();
    }

    public IReadOnlyList<PageTabViewModel> Tabs { get; }
    public VoiceSettingsViewModel Voice { get; }
    public bool IsAlertsTab => _tab.Key == AlertsTab;
    public bool IsToastsTab => _tab.Key == ToastsTab;
    public bool IsVoiceTab => _tab.Key == VoiceTab;
    public bool IsAccoladesTab => _tab.Key == AccoladesTab;

    /// <summary>The accolade toast's settings (the Accolades tab).</summary>
    public AccoladeToastSettingsViewModel? Accolades { get; }

    public void ShowVoiceTab() => Select(Tabs.First(t => t.Key == VoiceTab));

    // ---- Alerts ----

    /// <summary>The built-in alerts, then your own.</summary>
    public ObservableCollection<AlertKindRowViewModel> Kinds { get; } = [];

    /// <summary>Make your own alert (under the two columns).</summary>
    public CustomAlertBuilderViewModel Builder { get; }

    /// <summary>The same alerts in folding groups (Exploration, Navigation ... and your own).</summary>
    public ObservableCollection<AlertGroupViewModel> Groups { get; } = [];

    private void FillKinds()
    {
        Kinds.Clear();
        foreach (var k in AlertKind.All) Kinds.Add(new AlertKindRowViewModel(k, _alerts));
        foreach (var d in _alerts.Settings.Custom)
            Kinds.Add(new AlertKindRowViewModel(d.Kind, _alerts, d, Builder.Edit, RemoveCustom, () => _alerts.Test(Builder.Example(d, out _))));
        Groups.Clear();
        foreach (var g in Kinds.GroupBy(k => k.IsCustom ? "Your own" : k.Kind.Group))
            Groups.Add(new AlertGroupViewModel(g.Key, g, _alerts));
    }

    private void RemoveCustom(CustomAlertDef def)
    {
        _alerts.Settings.Custom.RemoveAll(d => d.Id == def.Id);
        _alerts.Settings.Kinds.Remove(def.Kind.Key);
        Builder.Removed(def.Id);
        _alerts.CustomChanged();
    }

    /// <summary>All alerts on or off.</summary>
    public bool Enabled
    {
        get => _alerts.Settings.Enabled;
        set
        {
            if (_alerts.Settings.Enabled == value) return;
            _alerts.Settings.Enabled = value;
            _store.Save();
            OnPropertyChanged();
        }
    }

    /// <summary>The voice is switched off on the Voice tab: nothing is spoken.</summary>
    public bool VoiceOff => !_alerts.VoiceOn;

    public ObservableCollection<LoggedAlert> Log => _alerts.Log;
    public bool HasNoLog => _alerts.Log.Count == 0;
    public RelayCommand ClearLogCommand { get; }
    public RelayCommand HushCommand { get; }

    // ---- Toasts ----

    /// <summary>The toast overlay: switch, size, opacity, place and layout, as on System › HUD overlays.</summary>
    public OverlayItemViewModel Toast { get; }

    public double Seconds
    {
        get => _alerts.Settings.Seconds;
        set
        {
            value = Math.Round(Math.Clamp(value, AlertSettings.MinSeconds, AlertSettings.MaxSeconds));
            if (value == _alerts.Settings.Seconds) return;
            _alerts.Settings.Seconds = value;
            _alerts.SettingsChanged();
            OnPropertyChanged();
            OnPropertyChanged(nameof(SecondsText));
        }
    }

    public string SecondsText => $"{_alerts.Settings.Seconds:0} s";
    public double MinSeconds => AlertSettings.MinSeconds;
    public double MaxSeconds => AlertSettings.MaxSeconds;

    public double MaxShown
    {
        get => _alerts.Settings.MaxShown;
        set
        {
            var n = (int)Math.Round(Math.Clamp(value, AlertSettings.MinShown, AlertSettings.MaxShownLimit));
            if (n == _alerts.Settings.MaxShown) return;
            _alerts.Settings.MaxShown = n;
            _alerts.SettingsChanged();
            FillPreview();
            OnPropertyChanged();
            OnPropertyChanged(nameof(MaxShownText));
        }
    }

    public string MaxShownText => _alerts.Settings.MaxShown == 1 ? "1 toast" : $"{_alerts.Settings.MaxShown} toasts";
    public double MinShown => AlertSettings.MinShown;
    public double MaxShownLimit => AlertSettings.MaxShownLimit;

    /// <summary>Moves the toast strip (only it); it snaps to the nearest screen edge.</summary>
    public RelayCommand MoveCommand { get; }
    public bool IsMoving => _overlays.IsBeingMoved(_toastEntry);
    public string MoveButtonText => IsMoving ? "Done moving" : "Move";

    /// <summary>"Against the right edge: toasts slide in from the right."</summary>
    public string EdgeText => _alerts.Edge switch
    {
        ScreenEdge.Left => "Against the left edge: toasts slide in from the left.",
        ScreenEdge.Top => "Against the top edge: toasts slide down from the top.",
        ScreenEdge.Bottom => "Against the bottom edge: toasts slide up from the bottom, newest at the bottom.",
        _ => "Against the right edge: toasts slide in from the right.",
    };

    public bool ShowWithoutGame
    {
        get => _alerts.Settings.ShowWithoutGame;
        set
        {
            if (_alerts.Settings.ShowWithoutGame == value) return;
            _alerts.Settings.ShowWithoutGame = value;
            _alerts.SettingsChanged();
            _overlays.Update();
            OnPropertyChanged();
        }
    }

    /// <summary>Three example toasts over the game, one after another, to see them stack.</summary>
    public RelayCommand TestStackCommand { get; }

    /// <summary>The toast strip with example toasts, from the same layout as in the game.</summary>
    public Control? Preview
    {
        get
        {
            if (_previewControl is null && _toastEntry.Layout.Build() is { } c)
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
        _preview.ShowStill(new[] { AlertKind.ValuableBody, AlertKind.BioSignals, AlertKind.NotScoopable }
            .Take(_alerts.Settings.MaxShown).Reverse().Select(k => AlertService.Sample(k, now)));
        _preview.SettingsChanged();
    }

    private void TestStack()
    {
        var kinds = new[] { AlertKind.ValuableBody, AlertKind.BioSignals, AlertKind.NotScoopable };
        for (var i = 0; i < kinds.Length; i++)
        {
            var kind = kinds[i];
            DispatcherTimer.RunOnce(() => _alerts.Test(kind), TimeSpan.FromSeconds(1.6 * i + 0.01));
        }
    }

    private void Select(PageTabViewModel tab)
    {
        if (tab != _tab)
        {
            _tab.IsSelected = false;
            _tab = tab;
            tab.IsSelected = true;
            OnPropertyChanged(nameof(IsAlertsTab));
            OnPropertyChanged(nameof(IsToastsTab));
            OnPropertyChanged(nameof(IsVoiceTab));
            OnPropertyChanged(nameof(IsAccoladesTab));
            _store.Current.SectionPages[nameof(SectionId.Alerts)] = tab.Key;
            _store.Save();
        }
        if (IsVoiceTab) Voice.WarmUp();
    }
}

/// <summary>One kind of alert on System › Alerts: its switches and a Test button.</summary>
public sealed class AlertKindRowViewModel : ObservableObject
{
    private readonly AlertService _alerts;
    private readonly AlertKindSettings _settings;

    public AlertKindRowViewModel(AlertKind kind, AlertService alerts, CustomAlertDef? custom = null,
        Action<CustomAlertDef>? edit = null, Action<CustomAlertDef>? remove = null, Action? test = null)
    {
        Kind = kind;
        _alerts = alerts;
        _settings = alerts.Settings.For(kind);
        Custom = custom;
        TestCommand = new RelayCommand(test ?? (() => alerts.Test(kind)));
        EditCommand = new RelayCommand(() => { if (custom is not null) edit?.Invoke(custom); });
        DeleteCommand = new RelayCommand(() => { if (custom is not null) remove?.Invoke(custom); });
    }

    /// <summary>Your own alert, or null for a built-in one.</summary>
    public CustomAlertDef? Custom { get; }
    public bool IsCustom => Custom is not null;
    public RelayCommand EditCommand { get; }
    public RelayCommand DeleteCommand { get; }

    public AlertKind Kind { get; }
    public string Group => Kind.Group.ToUpperInvariant();
    public string Title => Kind.Title;
    public string Example => Custom is { } c ? (c.Events.Count > 0 ? string.Join(", ", c.Events) + ": " : "") + "“" + c.Text + "”" : Kind.Example;

    public bool Toast
    {
        get => _settings.Toast;
        set
        {
            if (_settings.Toast == value) return;
            _settings.Toast = value;
            _alerts.SettingsChanged();
            OnPropertyChanged();
        }
    }

    public bool Voice
    {
        get => _settings.Voice;
        set
        {
            if (_settings.Voice == value) return;
            _settings.Voice = value;
            _alerts.SettingsChanged();
            OnPropertyChanged();
        }
    }

    public RelayCommand TestCommand { get; }
}

/// <summary>One folding group of the alert list. Open or folded is kept between runs.</summary>
public sealed class AlertGroupViewModel : ObservableObject
{
    private readonly AlertService _alerts;
    private bool _open;

    public AlertGroupViewModel(string name, IEnumerable<AlertKindRowViewModel> items, AlertService alerts)
    {
        Name = name;
        Items = [.. items];
        _alerts = alerts;
        _open = alerts.Settings.OpenGroups.Contains(name, StringComparer.OrdinalIgnoreCase);
        ToggleCommand = new RelayCommand(() => IsOpen = !IsOpen);
    }

    public string Name { get; }
    public string Heading => Name.ToUpperInvariant();
    public IReadOnlyList<AlertKindRowViewModel> Items { get; }
    public string Count => Items.Count == 1 ? "1 alert" : Items.Count + " alerts";
    public RelayCommand ToggleCommand { get; }
    public string Chevron => _open ? "▾" : "▸";

    public bool IsOpen
    {
        get => _open;
        set
        {
            if (_open == value) return;
            _open = value;
            var list = _alerts.Settings.OpenGroups;
            list.RemoveAll(g => string.Equals(g, Name, StringComparison.OrdinalIgnoreCase));
            if (value) list.Add(Name);
            OnPropertyChanged();
            OnPropertyChanged(nameof(Chevron));
            _alerts.SettingsChanged();
        }
    }
}
