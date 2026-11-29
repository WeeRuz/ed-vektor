using System.Globalization;
using System.Text.Json;

namespace EdVektor.Services.AppMissions;

/// <summary>Everything about Vektor Missions that is saved between runs: the board, what you took, what you did.</summary>
public sealed class MissionBoardState
{
    public List<AppMission> Offers { get; set; } = [];
    public List<AppMission> Active { get; set; } = [];
    /// <summary>Completed, failed and abandoned missions, newest first (at most <see cref="MissionBoard.HistorySize"/>).</summary>
    public List<AppMission> History { get; set; } = [];

    /// <summary>The day (UTC, yyyy-MM-dd) the daily offers are for.</summary>
    public string? DailyKey { get; set; }
    /// <summary>The week (its Thursday, yyyy-MM-dd) the weekly offers are for.</summary>
    public string? WeeklyKey { get; set; }
    /// <summary>When the next time-limited mission turns up.</summary>
    public DateTimeOffset? NextTimedAt { get; set; }
    /// <summary>When the empty contract slots fill again.</summary>
    public List<DateTimeOffset> ContractRefills { get; set; } = [];

    /// <summary>The last mission number given out.</summary>
    public int Serial { get; set; }

    /// <summary>All points ever earned from Vektor Missions (the history may have dropped old ones).</summary>
    public long Points { get; set; }
    public int Completed { get; set; }
    public int Failed { get; set; }
    public int Declined { get; set; }

    /// <summary>Days in a row with a daily done, and the last such day.</summary>
    public int Streak { get; set; }
    public string? StreakDay { get; set; }
    public int BestStreak { get; set; }
}

/// <summary>
/// The Vektor Mission Board: makes up daily, weekly, time-limited and contract missions, lets you take them or turn
/// them down, counts journal lines towards what you took, and hands out points when one is done. No UI and no clock of
/// its own: the app calls <see cref="Tick"/> now and then and feeds the journal to <see cref="Observe"/>.
/// </summary>
public sealed class MissionBoard
{
    public const int DailyOffers = 4, WeeklyOffers = 3, TimedOffers = 2, ContractOffers = 4;
    public const int MaxActive = 8;
    public const int HistorySize = 300;
    /// <summary>How long a time-limited mission stays on the board.</summary>
    public static readonly TimeSpan TimedLinger = TimeSpan.FromHours(3);
    /// <summary>How long an empty contract slot stays empty.</summary>
    public static readonly TimeSpan ContractRefill = TimeSpan.FromMinutes(20);

    private static readonly MissionDifficulty[] DailyMix = [MissionDifficulty.Easy, MissionDifficulty.Easy, MissionDifficulty.Medium, MissionDifficulty.Hard];
    private static readonly MissionDifficulty[] WeeklyMix = [MissionDifficulty.Medium, MissionDifficulty.Hard, MissionDifficulty.Elite];

    private readonly Random _rng;
    private Dictionary<string, MissionObjective[]>? _replaySaved;

    public MissionBoard(MissionBoardState? state = null, Random? rng = null)
    {
        State = state ?? new MissionBoardState();
        _rng = rng ?? new Random();
    }

    public MissionBoardState State { get; }

    /// <summary>Time-limited missions that turned up since the last <see cref="TakeNewTimed"/> (for the alert).</summary>
    private readonly List<AppMission> _newTimed = [];

    public List<AppMission> TakeNewTimed()
    {
        var list = _newTimed.ToList();
        _newTimed.Clear();
        return list;
    }
    public MissionWorld World { get; } = new();

    public MissionContext Context(DateTimeOffset now) => World.Context(now);

    // ---- The clock ------------------------------------------------------------------------------------------------

    /// <summary>The day a time falls in (UTC).</summary>
    public static string DayKey(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static DateTimeOffset DayEnd(DateTimeOffset t) => new DateTimeOffset(t.UtcDateTime.Date, TimeSpan.Zero).AddDays(1);

    /// <summary>The start of the game's week: Thursday 07:00 UTC, on or before <paramref name="t"/>.</summary>
    public static DateTimeOffset WeekStart(DateTimeOffset t)
    {
        var u = t.UtcDateTime;
        var start = u.Date.AddHours(7).AddDays(-(((int)u.DayOfWeek - (int)DayOfWeek.Thursday + 7) % 7));
        if (start > u) start = start.AddDays(-7);
        return new DateTimeOffset(start, TimeSpan.Zero);
    }

    /// <summary>
    /// Moves the board on to <paramref name="now"/>: offers that ran out leave, taken missions past their deadline
    /// fail, a new day or week brings new offers, time-limited missions turn up, contract slots fill. True when
    /// anything changed.
    /// </summary>
    public bool Tick(DateTimeOffset now)
    {
        var ctx = Context(now);
        var changed = State.Offers.RemoveAll(o => o.OfferEnds is { } end && end <= now) > 0;

        foreach (var m in State.Active.Where(m => m.Deadline is { } d && d <= now).ToList())
        {
            State.Active.Remove(m);
            m.State = MissionState.Failed;
            m.EndedAt = m.Deadline;
            State.Failed++;
            AddHistory(m);
            changed = true;
        }

        var day = DayKey(now);
        if (State.DailyKey != day)
        {
            State.DailyKey = day;
            State.Offers.RemoveAll(o => o.Tempo == MissionTempo.Daily);
            var dayRng = Seeded("daily:" + day);
            foreach (var d in DailyMix) Offer(MissionTempo.Daily, d, ctx, now, dayRng, DayEnd(now));
            changed = true;
        }

        var weekStart = WeekStart(now);
        var week = DayKey(weekStart);
        if (State.WeeklyKey != week)
        {
            State.WeeklyKey = week;
            State.Offers.RemoveAll(o => o.Tempo == MissionTempo.Weekly);
            var weekRng = Seeded("weekly:" + week);
            foreach (var d in WeeklyMix) Offer(MissionTempo.Weekly, d, ctx, now, weekRng, weekStart.AddDays(7));
            changed = true;
        }

        if (State.NextTimedAt is null)
        {
            State.NextTimedAt = now + Minutes(10, 40);
            changed = true;
        }
        else if (now >= State.NextTimedAt)
        {
            if (State.Offers.Count(o => o.Tempo == MissionTempo.Timed) < TimedOffers)
            {
                var d = (MissionDifficulty)_rng.Next(0, 4);
                if (Offer(MissionTempo.Timed, d, ctx, now, _rng, now + TimedLinger) is { } timed) _newTimed.Add(timed);
            }
            State.NextTimedAt = now + Minutes(60, 180);
            changed = true;
        }

        changed |= State.ContractRefills.RemoveAll(t => t <= now) > 0;
        var contracts = State.Offers.Count(o => o.Tempo == MissionTempo.Contract);
        for (var i = contracts + State.ContractRefills.Count; i < ContractOffers; i++)
        {
            // One easier contract, the rest harder: a contract has no clock, so it can ask for more.
            var d = contracts == 0 && i == 0 ? MissionDifficulty.Medium : (MissionDifficulty)_rng.Next(1, 4);
            Offer(MissionTempo.Contract, d, ctx, now, _rng, null);
            changed = true;
        }
        return changed;
    }

    private TimeSpan Minutes(int from, int to) => TimeSpan.FromMinutes(_rng.Next(from, to + 1));

    /// <summary>A random source that gives the same daily or weekly board for the same day or week.</summary>
    private static Random Seeded(string key)
    {
        var h = 2166136261u;
        foreach (var c in key) h = (h ^ c) * 16777619u;
        return new Random((int)h);
    }

    private AppMission? Offer(MissionTempo tempo, MissionDifficulty d, MissionContext ctx, DateTimeOffset now, Random rng, DateTimeOffset? ends)
    {
        var avoid = State.Offers.Concat(State.Active).Select(m => m.Template).ToHashSet();
        var m = MissionGenerator.Make(tempo, d, ctx, rng, now, avoid, NextId());
        if (m is null) return null;
        m.OfferEnds = ends;
        State.Offers.Add(m);
        return m;
    }

    private string NextId() => "VK-" + (++State.Serial).ToString("0000", CultureInfo.InvariantCulture);

    // ---- Taking and turning down ----------------------------------------------------------------------------------

    public bool CanAccept => State.Active.Count < MaxActive;

    /// <summary>Takes an offer: the clock starts (a time-limited one's own, a daily's or weekly's until its end).</summary>
    public AppMission? Accept(string id, DateTimeOffset now)
    {
        if (!CanAccept || State.Offers.FirstOrDefault(o => o.Id == id) is not { } m) return null;
        State.Offers.Remove(m);
        m.State = MissionState.Active;
        m.AcceptedAt = now;
        m.Deadline = m.Tempo switch
        {
            MissionTempo.Timed => now + (m.Window ?? MissionGenerator.TimedWindow(m.Difficulty)),
            MissionTempo.Contract => null,
            _ => m.OfferEnds,
        };
        if (World.DistSol is { } dist)
            foreach (var o in m.Objectives.Where(o => o.Kind is ObjectiveKind.Outward or ObjectiveKind.Homeward)) o.Base = dist;
        if (m.Tempo == MissionTempo.Contract) State.ContractRefills.Add(now + ContractRefill);
        State.Active.Add(m);
        return m;
    }

    /// <summary>Turns an offer down. A daily or weekly stays gone for its day or week; a contract slot fills again later.</summary>
    public bool Decline(string id, DateTimeOffset now)
    {
        if (State.Offers.FirstOrDefault(o => o.Id == id) is not { } m) return false;
        State.Offers.Remove(m);
        State.Declined++;
        if (m.Tempo == MissionTempo.Contract) State.ContractRefills.Add(now + ContractRefill);
        return true;
    }

    /// <summary>Gives up a taken mission: no points.</summary>
    public bool Abandon(string id, DateTimeOffset now)
    {
        if (State.Active.FirstOrDefault(o => o.Id == id) is not { } m) return false;
        State.Active.Remove(m);
        m.State = MissionState.Abandoned;
        m.EndedAt = now;
        AddHistory(m);
        return true;
    }

    private void AddHistory(AppMission m)
    {
        State.History.Insert(0, m);
        if (State.History.Count > HistorySize) State.History.RemoveRange(HistorySize, State.History.Count - HistorySize);
    }

    // ---- The journal ----------------------------------------------------------------------------------------------

    /// <summary>
    /// Counts a journal line towards what you took (only lines from when you took it until its deadline count).
    /// Returns the missions it completed; <paramref name="progressed"/> says whether any progress was made.
    /// </summary>
    public List<AppMission> Observe(string ev, DateTimeOffset ts, JsonElement e, out bool progressed)
    {
        World.Observe(ev, ts, e);
        progressed = false;
        List<AppMission>? done = null;
        foreach (var m in State.Active)
        {
            if (m.AcceptedAt is not { } from || ts < from || m.Deadline is { } until && ts > until) continue;
            foreach (var o in m.Objectives) progressed |= MissionCounter.Count(o, ev, e, World);
            if (m.IsDone) (done ??= []).Add(m);
        }
        if (done is null) return [];
        foreach (var m in done) Complete(m, ts);
        return done;
    }

    public bool Wants(string ev) => MissionCounter.Events.Contains(ev);

    private void Complete(AppMission m, DateTimeOffset ts)
    {
        State.Active.Remove(m);
        m.State = MissionState.Completed;
        m.EndedAt = ts;
        if (m.Tempo == MissionTempo.Daily)
        {
            var day = DayKey(ts);
            if (State.StreakDay != day)
            {
                State.Streak = State.StreakDay == DayKey(ts.AddDays(-1)) ? State.Streak + 1 : 1;
                State.StreakDay = day;
                State.BestStreak = Math.Max(State.BestStreak, State.Streak);
                m.Bonus = StreakBonus(State.Streak);
            }
        }
        State.Points += m.TotalPoints;
        State.Completed++;
        AddHistory(m);
    }

    /// <summary>The first daily done on a day in a streak adds 5 points per day in a row before it, up to 30.</summary>
    public static int StreakBonus(int streak) => 5 * Math.Clamp(streak - 1, 0, 6);

    /// <summary>The streak as it stands now: 0 when the last daily was done before yesterday.</summary>
    public int StreakNow(DateTimeOffset now) =>
        State.StreakDay == DayKey(now) || State.StreakDay == DayKey(now.AddDays(-1)) ? State.Streak : 0;

    /// <summary>
    /// The journal is read again from the start: what you took is counted afresh from it (play while the app was
    /// closed counts too). Call <see cref="EndReplay"/> after; progress never goes down from what was saved.
    /// </summary>
    public void BeginReplay()
    {
        _replaySaved = State.Active.ToDictionary(m => m.Id, m => m.Objectives.Select(o => o.Copy()).ToArray());
        foreach (var o in State.Active.SelectMany(m => m.Objectives))
        {
            o.Progress = 0;
            o.Seen.Clear();
        }
    }

    public void EndReplay()
    {
        if (_replaySaved is null) return;
        foreach (var m in State.Active)
        {
            if (!_replaySaved.TryGetValue(m.Id, out var saved) || saved.Length != m.Objectives.Count) continue;
            for (var i = 0; i < saved.Length; i++)
                if (saved[i].Progress > m.Objectives[i].Progress) m.Objectives[i] = saved[i];
        }
        _replaySaved = null;
    }
}
