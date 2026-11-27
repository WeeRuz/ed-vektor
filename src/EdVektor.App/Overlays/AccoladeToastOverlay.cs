using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Threading;
using EdVektor.App.ViewModels;
using EdVektor.Services.Accolades;

namespace EdVektor.App.Overlays;

/// <summary>
/// The accolade toasts: their own strip, apart from the alert toasts, placed on its own (top of the screen by
/// default) and drawn in gold with a thick frame and a star (WeeRuz 2026-11-27). They move like the alert toasts: a new
/// one slides in from the strip's edge while the older glide aside, each stays its full time, then glides away. When
/// <see cref="AccoladeSettings.MaxShown"/> are up the next one waits. The strip has a fixed size and is see-through.
/// Layout: Overlays/Layouts/accolades.axaml.
/// </summary>
public sealed class AccoladeToastOverlay : ObservableObject
{
    public const string Key = "accolades";
    public const double Width = 420;
    public const double RoomPerToast = 118;
    public const int MaxWaiting = 12;
    public static readonly TimeSpan FadeTime = TimeSpan.FromMilliseconds(600);

    public static readonly OverlayDefinition Definition = new(Key, "Accolade toasts",
        "Gold toasts for a record beaten, a rare find or a milestone reached (Accolades).",
        "accolades.axaml", new Point(0.5, 0.0), SnapToEdge: true, IconKey: "Icon.Accolades");

    private readonly AccoladeSettings _settings;
    private readonly Queue<Accolade> _waiting = new();

    public AccoladeToastOverlay(AccoladeSettings settings) => _settings = settings;

    public ObservableCollection<AccoladeToastItem> Toasts { get; } = [];

    public double AreaWidth => Width;
    public double AreaHeight => RoomPerToast * _settings.MaxShown;
    public EdVektor.Services.Ui.ScreenEdge Edge => _settings.Edge;

    public void SettingsChanged()
    {
        OnPropertyChanged(nameof(AreaHeight));
        OnPropertyChanged(nameof(Edge));
        ShowWaiting();
    }

    private int Shown => Toasts.Count(t => !t.IsLeaving);

    /// <summary>Shows a toast for <paramref name="accolade"/>; false when it has to wait for room. On the UI thread.</summary>
    public bool Show(Accolade accolade)
    {
        if (Shown >= _settings.MaxShown)
        {
            if (_waiting.Count < MaxWaiting) _waiting.Enqueue(accolade);
            return false;
        }
        var item = new AccoladeToastItem(accolade);
        Toasts.Add(item);
        Showing?.Invoke(accolade);
        DispatcherTimer.RunOnce(() => Leave(item), TimeSpan.FromSeconds(_settings.Seconds));
        return true;
    }

    /// <summary>A toast comes up now (a waiting one too): the sound and the voice go with it.</summary>
    public event Action<Accolade>? Showing;

    /// <summary>Toasts that stay (the preview, and the strip while it is moved), newest last.</summary>
    public void ShowStill(IEnumerable<Accolade> accolades)
    {
        Clear();
        foreach (var a in accolades) Toasts.Add(new AccoladeToastItem(a));
    }

    public void Clear()
    {
        _waiting.Clear();
        Toasts.Clear();
    }

    private void ShowWaiting()
    {
        while (_waiting.Count > 0 && Shown < _settings.MaxShown) Show(_waiting.Dequeue());
    }

    private void Leave(AccoladeToastItem item)
    {
        if (item.IsLeaving || !Toasts.Contains(item)) return;
        item.IsLeaving = true;
        DispatcherTimer.RunOnce(() => Toasts.Remove(item), FadeTime + TimeSpan.FromMilliseconds(80));
        ShowWaiting();
    }

    /// <summary>Examples of each kind, for the preview, Move and the Test buttons.</summary>
    public static Accolade Sample(AccoladeKind kind, DateTimeOffset now) => kind switch
    {
        AccoladeKind.Record => new(kind, "record:sample", "Largest icy body", "Synuefe AB-C d1-2 A 3", "21,480 km", "was 19,912 km", 0,
            AccoladePoints.Record, now),
        AccoladeKind.Find => new(kind, "find:sample", "Earth-like world at a neutron star", "Synuefe AB-C d1-2 B 1", null, null, 0,
            AccoladePoints.Find, now),
        AccoladeKind.Mission => new(kind, "mission:sample", "Operation Silent Tide", "Weekly · Hard · Cartography", null, null, 3,
            150, now),
        _ => new(kind, "milestone:sample", "1,000 jumps", "Jumps · tier II of V", null, null, 2, AccoladePoints.Milestone(2), now),
    };
}

/// <summary>One accolade toast as the layout binds it.</summary>
public sealed class AccoladeToastItem(Accolade accolade) : ObservableObject, EdVektor.App.Controls.IStackToast
{
    private bool _leaving;

    public Accolade Accolade { get; } = accolade;
    /// <summary>"NEW RECORD", "RARE FIND", "MILESTONE · TIER II".</summary>
    public string Caption => Accolade.Kind == AccoladeKind.Milestone && Accolade.Tier > 0
        ? "MILESTONE · TIER " + Milestones.Roman(Accolade.Tier) : Accolade.Caption;
    public string Title => Accolade.Title;
    public string Detail => Accolade.Detail;
    public bool HasDetail => Accolade.Detail.Length > 0;
    public string Value => Accolade.Value ?? "";
    public bool HasValue => Accolade.Value is { Length: > 0 };
    public string Was => Accolade.Was ?? "";
    public bool HasWas => Accolade.Was is { Length: > 0 };
    /// <summary>"+50".</summary>
    public string PointsText => "+" + Accolade.Points;
    public bool IsRecord => Accolade.Kind == AccoladeKind.Record;
    public bool IsFind => Accolade.Kind == AccoladeKind.Find;
    public bool IsMilestone => Accolade.Kind == AccoladeKind.Milestone;
    public bool IsMission => Accolade.Kind == AccoladeKind.Mission;

    public bool IsLeaving
    {
        get => _leaving;
        set
        {
            if (Set(ref _leaving, value)) OnPropertyChanged(nameof(Opacity));
        }
    }

    public double Opacity => _leaving ? 0 : 1;
}
