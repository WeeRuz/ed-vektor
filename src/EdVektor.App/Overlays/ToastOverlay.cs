using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Threading;
using EdVektor.App.ViewModels;
using EdVektor.Services.Alerts;

namespace EdVektor.App.Overlays;

/// <summary>
/// What the toast overlay shows: the toasts on screen right now. A new toast slides in at the top while the older
/// ones glide down; each stays its full <see cref="AlertSettings.Seconds"/> whatever comes after it, then glides up
/// behind the others and away. When
/// <see cref="AlertSettings.MaxShown"/> are up, a new one waits until one has gone (WeeRuz 2026-11-24). The strip itself has a fixed size (<see cref="AreaWidth"/> × <see cref="AreaHeight"/>) and is
/// see-through, so the window never moves or resizes: only the toasts inside it move.
/// Layout: Overlays/Layouts/toasts.axaml.
/// </summary>
public sealed class ToastOverlay : ObservableObject
{
    public const string Key = "toasts";

    /// <summary>The strip's width before scaling; toasts are as wide as the strip.</summary>
    public const double Width = 360;

    /// <summary>
    /// The room one toast gets in the strip's height: enough for a heading on two lines and a text on three (the
    /// layout wraps long lines, WeeRuz 2026-11-26), so a strip of tall toasts still fits.
    /// </summary>
    public const double RoomPerToast = 132;

    /// <summary>How long gliding away takes (ToastStack's Duration and the layout's Opacity transition are as long).</summary>
    public static readonly TimeSpan FadeTime = TimeSpan.FromMilliseconds(600);

    public static readonly OverlayDefinition Definition = new(Key, "Toasts",
        "Alerts as small notes that slide in at the edge of the screen and fade away after a while.",
        "toasts.axaml", new Point(0.0, 0.12), SnapToEdge: true);

    /// <summary>At most this many toasts wait for room; more are dropped (they are still in the log).</summary>
    public const int MaxWaiting = 10;

    private readonly AlertSettings _settings;
    private readonly Queue<Alert> _waiting = new();

    public ToastOverlay(AlertSettings settings)
    {
        _settings = settings;
    }

    /// <summary>The toasts on screen, oldest first.</summary>
    public ObservableCollection<ToastItem> Toasts { get; } = [];

    public double AreaWidth => Width;
    public double AreaHeight => RoomPerToast * _settings.MaxShown;
    /// <summary>The screen edge the strip sits against: toasts come in from it.</summary>
    public EdVektor.Services.Ui.ScreenEdge Edge => _settings.Edge;

    /// <summary>Kept for layouts made before the strip could be moved: always false now (see <see cref="Edge"/>).</summary>
    public bool FromLeft => false;

    /// <summary>The settings changed (how many, which side): the strip takes its new size.</summary>
    public void SettingsChanged()
    {
        OnPropertyChanged(nameof(AreaHeight));
        OnPropertyChanged(nameof(Edge));
        ShowWaiting();
    }

    /// <summary>Toasts that wait for room.</summary>
    public int WaitingCount => _waiting.Count;

    private int Shown => Toasts.Count(t => !t.IsLeaving);

    /// <summary>Shows a toast for <paramref name="alert"/>. On the UI thread.</summary>
    public void Show(Alert alert)
    {
        if (Shown >= _settings.MaxShown)
        {
            if (_waiting.Count < MaxWaiting) _waiting.Enqueue(alert);
            return;
        }
        var item = new ToastItem(alert);
        Toasts.Add(item);
        DispatcherTimer.RunOnce(() => Leave(item), TimeSpan.FromSeconds(_settings.Seconds));
    }

    /// <summary>Puts toasts up that stay (the preview on System › Alerts › Toasts), newest last.</summary>
    public void ShowStill(IEnumerable<Alert> alerts)
    {
        Clear();
        foreach (var a in alerts) Toasts.Add(new ToastItem(a));
    }

    /// <summary>Takes every toast away at once, the waiting ones too.</summary>
    public void Clear()
    {
        _waiting.Clear();
        Toasts.Clear();
    }

    private void ShowWaiting()
    {
        while (_waiting.Count > 0 && Shown < _settings.MaxShown) Show(_waiting.Dequeue());
    }

    private void Leave(ToastItem item)
    {
        if (item.IsLeaving || !Toasts.Contains(item)) return;
        item.IsLeaving = true;
        DispatcherTimer.RunOnce(() => Toasts.Remove(item), FadeTime + TimeSpan.FromMilliseconds(80));
        // Its place is free as it glides away: a waiting toast comes in now.
        ShowWaiting();
    }
}

/// <summary>One toast as the layout binds it.</summary>
public sealed class ToastItem(Alert alert) : ObservableObject, EdVektor.App.Controls.IStackToast
{
    private bool _leaving;

    public Alert Alert { get; } = alert;

    /// <summary>"EXPLORATION", "NAVIGATION"...</summary>
    public string Caption => Alert.Kind.Group.ToUpperInvariant();
    public string Title => Alert.Title;
    public string Text => Alert.Text;
    public bool HasText => Alert.Text.Length > 0;
    public string Value => Alert.Value ?? "";
    public bool HasValue => Alert.Value is { Length: > 0 };
    public string TimeText => Alert.Time.ToLocalTime().ToString("HH:mm");

    public bool IsInfo => Alert.Tone == AlertTone.Info;
    public bool IsGold => Alert.Tone == AlertTone.Gold;
    public bool IsGood => Alert.Tone == AlertTone.Good;
    public bool IsWarn => Alert.Tone == AlertTone.Warn;
    public bool IsBad => Alert.Tone == AlertTone.Bad;

    /// <summary>Its time is up: ToastStack glides it up and away, and the layout fades it as it goes.</summary>
    public bool IsLeaving
    {
        get => _leaving;
        set
        {
            if (Set(ref _leaving, value)) OnPropertyChanged(nameof(Opacity));
        }
    }

    /// <summary>1 while it shows, 0 as it glides away (the layout animates the change).</summary>
    public double Opacity => _leaving ? 0 : 1;
}
