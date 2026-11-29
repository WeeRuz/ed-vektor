using System.Globalization;
using Avalonia;
using Avalonia.Media;
using EdVektor.Services.AppMissions;

namespace EdVektor.App.ViewModels;

/// <summary>The colour and glyph of each Vektor Mission category, shared by the board and the active page.</summary>
public static class MissionLook
{
    private static readonly Dictionary<MissionCategory, IBrush> Brushes = new()
    {
        [MissionCategory.Exploration] = Solid("#3DD9EB"),
        [MissionCategory.Cartography] = Solid("#C792FF"),
        [MissionCategory.Exobiology] = Solid("#5BE39A"),
        [MissionCategory.Stellar] = Solid("#FFB27A"),
        [MissionCategory.Travel] = Solid("#7AA7FF"),
        [MissionCategory.Surface] = Solid("#D9A066"),
        [MissionCategory.DataSales] = Solid("#E8C25A"),
        [MissionCategory.Commerce] = Solid("#FF7A1A"),
    };

    private static readonly Dictionary<MissionCategory, IBrush> Tints =
        Brushes.ToDictionary(kv => kv.Key, kv => (IBrush)new SolidColorBrush(((ISolidColorBrush)kv.Value).Color, 0.12).ToImmutable());

    private static IBrush Solid(string hex) => new SolidColorBrush(Color.Parse(hex)).ToImmutable();

    public static IBrush Brush(MissionCategory c) => Brushes[c];

    /// <summary>The category colour, faint, for a card's background band.</summary>
    public static IBrush Tint(MissionCategory c) => Tints[c];

    public static Geometry? Icon(MissionCategory c)
    {
        var key = c switch
        {
            MissionCategory.Exploration => "Icon.Exploration",
            MissionCategory.Cartography => "Icon.Cartographic",
            MissionCategory.Exobiology => "Icon.Exobiology",
            MissionCategory.Stellar => "Icon.Scoop",
            MissionCategory.Travel => "Icon.Navigation",
            MissionCategory.Surface => "Icon.Body",
            MissionCategory.DataSales => "Icon.Credits",
            _ => "Icon.Market",
        };
        return Application.Current?.TryGetResource(key, null, out var g) == true ? g as Geometry : null;
    }
}

/// <summary>One objective of a mission card: its line and, once taken, how far along.</summary>
public sealed class MissionObjectiveRow(MissionObjective o)
{
    public string Text => o.Text;
    public double Fraction => o.Fraction;
    public string ProgressText => MissionText.Progress(o);
    public bool IsDone => o.IsDone;
    public bool IsNotDone => !o.IsDone;
}

/// <summary>
/// An Vektor Mission as a card: on the board (with Accept and Decline) or taken (with progress, the clock and Abandon).
/// The time text moves on with the clock (<see cref="Refresh"/>).
/// </summary>
public sealed class MissionCardViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private bool _confirming;

    public MissionCardViewModel(AppMission m, Action<AppMission>? accept, Action<AppMission>? decline, Action<AppMission>? abandon,
        Func<bool>? canAccept = null)
    {
        Mission = m;
        Objectives = [.. m.Objectives.Select(o => new MissionObjectiveRow(o))];
        Pips = [.. Enumerable.Range(0, 4).Select(i => i <= (int)m.Difficulty)];
        AcceptCommand = new RelayCommand(() => accept?.Invoke(m));
        DeclineCommand = new RelayCommand(() => decline?.Invoke(m));
        AbandonCommand = new RelayCommand(() =>
        {
            // Two presses, so a slip of the mouse does not throw away a mission (no dialogs in this app).
            if (!_confirming)
            {
                _confirming = true;
                OnPropertyChanged(nameof(AbandonText));
                Avalonia.Threading.DispatcherTimer.RunOnce(() =>
                {
                    _confirming = false;
                    OnPropertyChanged(nameof(AbandonText));
                }, TimeSpan.FromSeconds(4));
                return;
            }
            abandon?.Invoke(m);
        });
        _canAccept = canAccept;
        Refresh(DateTimeOffset.UtcNow);
    }

    private readonly Func<bool>? _canAccept;

    public AppMission Mission { get; }
    public string Id => Mission.Id;
    public string Title => Mission.Title;
    public string Issuer => Mission.Issuer;
    public string Briefing => Mission.Briefing;
    public string CategoryText => MissionText.Name(Mission.Category).ToUpperInvariant();
    public IBrush CategoryBrush => MissionLook.Brush(Mission.Category);
    public IBrush CategoryTint => MissionLook.Tint(Mission.Category);
    public Geometry? CategoryIcon => MissionLook.Icon(Mission.Category);
    public string DifficultyText => Mission.Difficulty.ToString().ToUpperInvariant();
    public bool IsElite => Mission.Difficulty == MissionDifficulty.Elite;
    public string TempoText => MissionText.Name(Mission.Tempo).ToUpperInvariant();
    public IReadOnlyList<bool> Pips { get; }
    public IReadOnlyList<MissionObjectiveRow> Objectives { get; }
    public bool IsMulti => Objectives.Count > 1;
    public string PointsText => "+" + Mission.Points.ToString("#,0", Inv);
    public string NeedsText => Mission.Needs switch
    {
        MissionNeeds.Odyssey => "On foot (Odyssey)",
        MissionNeeds.SellPoint => "Needs somewhere to sell",
        MissionNeeds.Populated => "Populated space",
        _ => "",
    };
    public bool HasNeeds => NeedsText.Length > 0;

    public double Fraction => Mission.Fraction;
    public string PercentText => (Mission.Fraction * 100).ToString("0", Inv) + "%";

    /// <summary>"Leaves the board in 2h 40m", "4h 12m left", "No clock".</summary>
    public string TimeText { get; private set; } = "";
    /// <summary>Less than an hour left on a taken mission (or less than half an hour on the board).</summary>
    public bool IsUrgent { get; private set; }

    public bool CanAccept => _canAccept?.Invoke() ?? true;
    public string AcceptTip => CanAccept ? "Take it: progress counts from now" : $"You have {MissionBoard.MaxActive} missions already; finish or abandon one first";
    public string AbandonText => _confirming ? "Sure? Abandon" : "Abandon";

    public RelayCommand AcceptCommand { get; }
    public RelayCommand DeclineCommand { get; }
    public RelayCommand AbandonCommand { get; }

    public void Refresh(DateTimeOffset now)
    {
        var m = Mission;
        string text;
        bool urgent;
        if (m.State == MissionState.Offered)
        {
            var leaves = m.OfferEnds is { } end ? end - now : (TimeSpan?)null;
            text = m.Tempo switch
            {
                MissionTempo.Timed => $"{MissionText.Span(m.Window ?? TimeSpan.Zero)} to do it once taken · leaves the board in {MissionText.Span(leaves ?? TimeSpan.Zero)}",
                MissionTempo.Contract => "No clock: take your time",
                _ => $"Done by the end of the {(m.Tempo == MissionTempo.Daily ? "day" : "week")}: {MissionText.Span(leaves ?? TimeSpan.Zero)}",
            };
            urgent = leaves is { } l && l < TimeSpan.FromMinutes(30);
        }
        else if (m.Deadline is { } d)
        {
            var left = d - now;
            text = MissionText.Span(left) + " left";
            urgent = left < TimeSpan.FromHours(1);
        }
        else
        {
            text = "No clock";
            urgent = false;
        }
        if (text == TimeText && urgent == IsUrgent) return;
        TimeText = text;
        IsUrgent = urgent;
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(IsUrgent));
    }
}

/// <summary>A finished mission in the history.</summary>
public sealed class MissionHistoryRow(AppMission m)
{
    public string Title => m.Title;
    public string Detail => $"{MissionText.Name(m.Tempo)} · {m.Difficulty} · {MissionText.Name(m.Category)}";
    public string Objectives => string.Join(" · ", m.Objectives.Select(o => o.Text));
    public IBrush CategoryBrush => MissionLook.Brush(m.Category);
    public Geometry? CategoryIcon => MissionLook.Icon(m.Category);
    public bool IsCompleted => m.State == MissionState.Completed;
    public bool IsFailed => m.State == MissionState.Failed;
    public bool IsAbandoned => m.State == MissionState.Abandoned;
    public string StateText => m.State switch
    {
        MissionState.Completed => "DONE",
        MissionState.Failed => "OUT OF TIME",
        _ => "ABANDONED",
    };
    public string PointsText => m.State == MissionState.Completed
        ? "+" + m.TotalPoints.ToString("#,0", CultureInfo.InvariantCulture) + (m.Bonus > 0 ? $" (incl. {m.Bonus} streak)" : "")
        : "—";
    public string WhenText => (m.EndedAt ?? m.OfferedAt).ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}

/// <summary>Completed missions of one category, with a bar.</summary>
public sealed record MissionCategoryRow(string Name, int Count, double Fraction, IBrush Brush, Geometry? Icon)
{
    public string CountText => Count.ToString("#,0", CultureInfo.InvariantCulture);
}
