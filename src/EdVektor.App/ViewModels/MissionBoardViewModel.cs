using System.Collections.ObjectModel;
using System.Globalization;
using EdVektor.App.Services;
using EdVektor.Services.AppMissions;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Accolades › Vektor Mission Board: what is on offer. Daily and weekly missions on the left, time-limited and contracts on
/// the right, each card with Accept and Decline. Says where you are and what that leaves out.
/// </summary>
public sealed class MissionBoardViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly AppMissionService _missions;

    public MissionBoardViewModel(AppMissionService missions, Action openActive)
    {
        _missions = missions;
        OpenActiveCommand = new RelayCommand(openActive);
        missions.Changed += Rebuild;
        missions.Clock += Refresh;
        Rebuild();
    }

    public bool IsLoading => !_missions.IsReady;

    public ObservableCollection<MissionCardViewModel> Daily { get; } = [];
    public ObservableCollection<MissionCardViewModel> Weekly { get; } = [];
    public ObservableCollection<MissionCardViewModel> Timed { get; } = [];
    public ObservableCollection<MissionCardViewModel> Contracts { get; } = [];

    public bool HasNoDaily => Daily.Count == 0;
    public bool HasNoWeekly => Weekly.Count == 0;
    public bool HasNoTimed => Timed.Count == 0;
    public bool HasNoContracts => Contracts.Count == 0;

    public string DailyText { get; private set; } = "";
    public string WeeklyText { get; private set; } = "";
    public string TimedText { get; private set; } = "";
    public string ContractsText { get; private set; } = "";

    public string RegionText { get; private set; } = "";
    public string RegionNote { get; private set; } = "";
    public string TakenText { get; private set; } = "";
    public bool IsFull { get; private set; }

    public RelayCommand OpenActiveCommand { get; }

    private void Rebuild()
    {
        using var _ = Perf.Activity("Vektor Mission Board rebuild");
        var s = _missions.Board.State;
        bool CanAccept() => _missions.Board.CanAccept;
        void Fill(ObservableCollection<MissionCardViewModel> list, MissionTempo tempo)
        {
            list.Clear();
            foreach (var m in s.Offers.Where(o => o.Tempo == tempo).OrderBy(o => o.Difficulty))
                list.Add(new MissionCardViewModel(m, _missions.Accept, _missions.Decline, null, CanAccept));
        }
        Fill(Daily, MissionTempo.Daily);
        Fill(Weekly, MissionTempo.Weekly);
        Fill(Timed, MissionTempo.Timed);
        Fill(Contracts, MissionTempo.Contract);

        var ctx = _missions.Context;
        RegionText = !ctx.Known ? "Where you are is not known yet"
            : ctx.Region == "Deep space" ? $"Deep space · {ctx.DistSol:#,0} ly from Sol"
            : $"{ctx.Region} · {ctx.DistSol:#,0} ly from Sol";
        var left = new List<string>();
        if (!ctx.Populated) left.Add("trade, faction work, bounties and stations wait for populated space");
        if (!ctx.CanSell) left.Add("selling data waits until you are docked somewhere (a carrier counts)");
        if (!ctx.Odyssey) left.Add("on-foot missions need Odyssey");
        RegionNote = left.Count == 0 ? "Everything fits where you are." : "Made up to fit where you are: " + string.Join("; ", left) + ".";
        IsFull = !_missions.Board.CanAccept;
        TakenText = $"{s.Active.Count} of {MissionBoard.MaxActive} taken";

        Refresh();
        foreach (var name in new[]
        {
            nameof(IsLoading), nameof(HasNoDaily), nameof(HasNoWeekly), nameof(HasNoTimed), nameof(HasNoContracts), nameof(RegionText),
            nameof(RegionNote), nameof(TakenText), nameof(IsFull),
        }) OnPropertyChanged(name);
    }

    private void Refresh()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var c in Daily.Concat(Weekly).Concat(Timed).Concat(Contracts)) c.Refresh(now);
        var s = _missions.Board.State;
        DailyText = "New dailies in " + MissionText.Span(MissionBoard.DayEnd(now) - now);
        WeeklyText = "New weeklies in " + MissionText.Span(MissionBoard.WeekStart(now).AddDays(7) - now);
        TimedText = s.NextTimedAt is { } next && Timed.Count < MissionBoard.TimedOffers
            ? (next > now ? "The next one turns up in about " + MissionText.Span(next - now) : "The next one turns up any minute")
            : Timed.Count >= MissionBoard.TimedOffers ? "The board holds two at a time" : "";
        ContractsText = s.ContractRefills.Count > 0
            ? "A new contract in " + MissionText.Span(s.ContractRefills.Min() - now)
            : "Standing work: no clock at all";
        OnPropertyChanged(nameof(DailyText));
        OnPropertyChanged(nameof(WeeklyText));
        OnPropertyChanged(nameof(TimedText));
        OnPropertyChanged(nameof(ContractsText));
    }
}
