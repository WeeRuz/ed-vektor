using EdVektor.Journal;
using EdVektor.Services.Spansh;

namespace EdVektor.Services.Boxels;

/// <summary>A boxel the finder found near you.</summary>
public sealed class FinderBoxel
{
    /// <summary>"Dryeia Prao DB-U d4".</summary>
    public string Name { get; set; } = "";
    /// <summary>Distance to its nearest logged system inside the radius, ly.</summary>
    public double Distance { get; set; }
    /// <summary>The highest logged number plus one: at least this many systems exist.</summary>
    public int Size { get; set; }
    /// <summary>The whole boxel was asked about, not only the part inside the radius.</summary>
    public bool Exact { get; set; }

    public string Key => Name.ToLowerInvariant();
}

/// <summary>A size the finder found, and when (kept a day).</summary>
public sealed record FinderSize(int Size, DateTimeOffset Asked);

/// <summary>A search and how far it has come; saved, so a stopped search can go on (even after a restart).</summary>
public sealed class FinderSearch
{
    public double[] Centre { get; set; } = [0, 0, 0];
    /// <summary>Where it was searched from ("Dryeia Prao DB-U d4-18").</summary>
    public string From { get; set; } = "";
    public double Radius { get; set; }
    public DateTimeOffset Started { get; set; }
    /// <summary>The next page of the radius search to read; null once it is read.</summary>
    public int? NextPage { get; set; } = 0;
    public long SystemsRead { get; set; }
    /// <summary>Size checks (requests) made.</summary>
    public int Checks { get; set; }
    /// <summary>The boxels found, nearest first.</summary>
    public List<FinderBoxel> Boxels { get; set; } = [];
    /// <summary>The search ran to its end (not stopped or paused).</summary>
    public bool Finished { get; set; }
    /// <summary>What it ended with.</summary>
    public string Note { get; set; } = "";

    public int CheckedCount => Boxels.Count(b => b.Exact);
}

/// <summary>
/// The boxel finder: which boxels have systems logged within a radius of you, and how big each is. Slow on purpose
/// (one Spansh request at a time, a pause between them, at most <see cref="MaxChecks"/> size checks a run), sizes are
/// kept a day, and only one search runs at a time. Stopping keeps what was found; <see cref="RunAsync"/> on the same
/// search goes on where it stopped.
/// </summary>
/// <remarks>
/// 1. Spansh lists the logged systems within the radius, nearest first, 500 a page. Every procedural name puts its
///    boxel in the list with the highest number seen. 2. The boxels are checked nearest first, one request each, for the
///    highest logged number of the whole boxel. Only what commanders have logged is known: a size is a lower bound.
/// </remarks>
public sealed class BoxelFinder(BoxelLookup lookup, TimeProvider? time = null)
{
    /// <summary>The pause between two requests.</summary>
    public static readonly TimeSpan Spacing = TimeSpan.FromSeconds(2);
    /// <summary>The waits before asking again when Spansh does not answer; then the search pauses.</summary>
    public static readonly TimeSpan[] RetryWaits = [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(90)];
    public const int MaxCandidates = 300;
    public const int MaxChecks = 150;
    public const double MaxRadius = 1000;
    public static readonly TimeSpan SizeTtl = TimeSpan.FromDays(1);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private int _running;
    private DateTimeOffset _lastRequest = DateTimeOffset.MinValue;

    /// <summary>How the waits are made; tests skip them.</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    public bool IsRunning => Volatile.Read(ref _running) == 1;

    /// <summary>A new search from <paramref name="centre"/>.</summary>
    public static FinderSearch NewSearch((double X, double Y, double Z) centre, string from, double radius, DateTimeOffset now) => new()
    {
        Centre = [centre.X, centre.Y, centre.Z],
        From = from,
        Radius = Math.Clamp(radius, 1, MaxRadius),
        Started = now,
    };

    /// <summary>
    /// Runs (or goes on with) <paramref name="search"/> until it is done, <paramref name="enough"/> boxels count, or
    /// the request budget is spent. <paramref name="changed"/> is called after every step (on the caller's context).
    /// </summary>
    /// <param name="counts">A checked boxel that passes the filters; the search stops when <paramref name="enough"/> do.</param>
    /// <exception cref="OperationCanceledException">Stopped; the search keeps what it found and can go on.</exception>
    /// <exception cref="PlotException">Spansh did not answer, several times; the search pauses and can go on.</exception>
    /// <exception cref="InvalidOperationException">A search is already running.</exception>
    public async Task RunAsync(FinderSearch search, IDictionary<string, FinderSize> sizes, Func<FinderBoxel, bool> counts, int enough,
        Action<string>? changed = null, CancellationToken cancel = default)
    {
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0) throw new InvalidOperationException("A boxel search is already running.");
        try
        {
            search.Finished = false;
            search.Note = "";
            var index = search.Boxels.Select((b, i) => (b.Key, i)).ToDictionary(x => x.Key, x => x.i);
            var centre = (search.Centre[0], search.Centre[1], search.Centre[2]);
            while (search.NextPage is { } page)
            {
                changed?.Invoke($"Reading the systems logged near you: {search.SystemsRead:#,0} read, {search.Boxels.Count} boxels so far…");
                var res = await Ask(() => lookup.Search(BoxelLookup.RadiusQuery(centre, search.Radius, page), cancel), cancel);
                search.SystemsRead += res.Results.Count;
                foreach (var r in res.Results)
                    Absorb(search, index, BoxelLookup.Str(r["name"]), BoxelLookup.Num(r["distance"]) ?? 0);
                var done = res.Results.Count < BoxelLookup.PageSize || search.SystemsRead >= Math.Min(BoxelLookup.SpanshWindow, Math.Max(res.Count, 1))
                    || search.Boxels.Count >= MaxCandidates;
                search.NextPage = done ? null : page + 1;
            }
            if (search.Boxels.Count == 0)
            {
                Finish(search, $"No boxel systems are logged within {search.Radius:#,0} ly ({search.SystemsRead:#,0} systems read).");
                return;
            }
            var checks = 0;
            foreach (var b in search.Boxels.ToList())
            {
                if (search.Boxels.Count(x => x.Exact && counts(x)) >= enough)
                {
                    Finish(search, $"Found {enough} boxels that fit; the rest were not checked.");
                    return;
                }
                if (b.Exact || BoxelName.Parse(b.Name) is not { } boxel) continue;
                if (sizes.TryGetValue(b.Key, out var kept) && _time.GetUtcNow() - kept.Asked < SizeTtl)
                {
                    Apply(b, kept.Size);
                    continue;
                }
                if (checks >= MaxChecks)
                {
                    search.Note = $"Paused after {MaxChecks} requests to Spansh. Continue checks the rest (the answers are kept).";
                    return;
                }
                changed?.Invoke($"Checking how big each boxel is: {search.CheckedCount} of {search.Boxels.Count} checked…");
                var (rows, total) = await Ask(() => lookup.SpanshPageAsync(boxel, 0, cancel), cancel);
                checks++;
                search.Checks++;
                var size = SizeFrom(boxel, rows.Select(r => r.Name), total);
                sizes[b.Key] = new FinderSize(size, _time.GetUtcNow());
                Apply(b, size);
            }
            Finish(search, $"Checked all {search.Boxels.Count} boxels found within {search.Radius:#,0} ly.");
        }
        finally
        {
            changed?.Invoke("");
            Volatile.Write(ref _running, 0);
        }
    }

    private static void Finish(FinderSearch search, string note)
    {
        search.Finished = true;
        search.Note = note;
    }

    /// <summary>One request, after the pause since the last; asked again a few times when Spansh does not answer.</summary>
    private async Task<T> Ask<T>(Func<Task<T>> request, CancellationToken cancel)
    {
        for (var attempt = 0; ; attempt++)
        {
            var wait = _lastRequest + Spacing - _time.GetUtcNow();
            if (wait > TimeSpan.Zero) await Delay(wait, cancel);
            cancel.ThrowIfCancellationRequested();
            try
            {
                return await request();
            }
            catch (PlotException ex)
            {
                if (attempt >= RetryWaits.Length)
                    throw new PlotException($"Spansh did not answer ({ex.Message}) so the search is paused. Continue goes on where it stopped.");
                await Delay(RetryWaits[attempt], cancel);
            }
            finally
            {
                _lastRequest = _time.GetUtcNow();
            }
        }
    }

    /// <summary>Puts the boxel of a system name in the list, or raises its size when it is there.</summary>
    internal static void Absorb(FinderSearch search, Dictionary<string, int> index, string? name, double distance)
    {
        if (BoxelName.Split(name) is not { } s) return;
        var size = Math.Min(BoxelLookup.MaxIndex, s.Index + 1);
        if (index.TryGetValue(s.Boxel.Key, out var i))
        {
            var b = search.Boxels[i];
            b.Size = Math.Max(b.Size, size);
            b.Distance = Math.Min(b.Distance, distance);
        }
        else
        {
            index[s.Boxel.Key] = search.Boxels.Count;
            search.Boxels.Add(new FinderBoxel { Name = s.Boxel.Label, Distance = distance, Size = size });
        }
    }

    private static void Apply(FinderBoxel b, int size)
    {
        b.Size = Math.Max(b.Size, Math.Min(size, BoxelLookup.MaxIndex));
        b.Exact = true;
    }

    /// <summary>One more than the highest number in the names, or the hits if that is more (Spansh counts to 10 000).</summary>
    public static int SizeFrom(BoxelName boxel, IEnumerable<string> names, long total)
    {
        var highest = names.Select(boxel.IndexOf).Max() is { } h ? h + 1 : 0;
        var logged = boxel.IsZero ? 0 : (int)Math.Min(total, BoxelLookup.SpanshWindow); // "… d*" counts the other numbers too
        return Math.Min(BoxelLookup.MaxIndex, Math.Max(highest, logged));
    }
}
