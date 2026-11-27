using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace EdVektor.App.Services;

/// <summary>
/// What <see cref="Perf"/> and <see cref="StallWatch"/> measured this session, plus a log file (perf-log.txt next to the
/// settings) that keeps the last runs, so a report can be sent afterwards. Added to and read on the UI thread.
/// </summary>
public sealed class PerfLog
{
    private const int Keep = 300;
    private const int FileLines = 5000;

    private readonly List<PageLoad> _loads = [];
    private readonly List<Stall> _stalls = [];
    private readonly List<SlowHandler> _slow = [];
    private readonly BlockingCollection<string> _lines = new();
    private readonly string? _path;

    public static PerfLog Instance { get; set; } = new(null);

    /// <param name="path">The log file; null keeps everything in memory only (tests).</param>
    public PerfLog(string? path)
    {
        _path = path;
        if (path is null) return;
        var writer = new Thread(() => Write(path)) { IsBackground = true, Name = "Perf log", Priority = ThreadPriority.BelowNormal };
        writer.Start();
    }

    public IReadOnlyList<PageLoad> Loads => _loads;
    public IReadOnlyList<Stall> Stalls => _stalls;
    public IReadOnlyList<SlowHandler> SlowHandlers => _slow;

    /// <summary>The log file, if there is one.</summary>
    public string? FilePath => _path;

    /// <summary>Something was added (on the UI thread).</summary>
    public event Action? Changed;

    public void Add(PageLoad load)
    {
        Push(_loads, load);
        Line($"LOAD  {load.Ms,7:0} ms  {load.Page}{(load.FirstOpen ? "  (first open)" : "")}");
    }

    public void Add(Stall stall)
    {
        Push(_stalls, stall);
        Line($"STALL {stall.Ms,7:0} ms  from {stall.At:HH:mm:ss.fff} on {stall.Page}  doing: {Doing(stall)}");
    }

    public void Add(SlowHandler slow)
    {
        Push(_slow, slow);
        Line($"SLOW  {slow.Ms,7:0} ms  {slow.Source} → {slow.Handler}");
    }

    /// <summary>What the app was doing during a freeze, in words.</summary>
    public static string Doing(Stall s) => s.Activity.Count == 0 ? "nothing labelled (layout, drawing or other work)" : string.Join("; ", s.Activity);

    private void Push<T>(List<T> list, T item)
    {
        list.Add(item);
        if (list.Count > Keep) list.RemoveAt(0);
        Changed?.Invoke();
    }

    private void Line(string text)
    {
        if (_path is null) return;
        _lines.Add(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + text);
    }

    /// <summary>Everything this session as text to paste into a report: page loads, freezes and the slowest handlers.</summary>
    public string Report(string version)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine(inv, $"ED Vektor performance report · {version} · {DateTimeOffset.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine();

        sb.AppendLine("PAGE LOADS (click until drawn)");
        if (_loads.Count == 0) sb.AppendLine("  none yet");
        foreach (var g in _loads.GroupBy(l => l.Page).OrderByDescending(g => g.Max(l => l.Ms)))
        {
            var first = g.FirstOrDefault(l => l.FirstOpen);
            var again = g.Where(l => !l.FirstOpen).Select(l => l.Ms).ToList();
            var firstText = first is null ? "-" : first.Ms.ToString("0", inv) + " ms";
            var againText = again.Count == 0 ? "" : string.Format(inv, "   again avg {0:0} ms, max {1:0} ms ({2}x)", again.Average(), again.Max(), again.Count);
            sb.AppendLine(inv, $"  {g.Key,-36} first {firstText,9}{againText}");
        }
        sb.AppendLine();

        sb.AppendLine(inv, $"FREEZES over {StallWatch.ThresholdMs:0} ms ({_stalls.Count})");
        if (_stalls.Count == 0) sb.AppendLine("  none");
        foreach (var s in _stalls.TakeLast(60))
            sb.AppendLine(inv, $"  {s.At:HH:mm:ss} {s.Ms,6:0} ms  on {s.Page}  doing: {Doing(s)}");
        sb.AppendLine();

        sb.AppendLine(inv, $"SLOW HANDLERS over {Perf.SlowHandlerMs:0} ms (worst first)");
        if (_slow.Count == 0) sb.AppendLine("  none");
        foreach (var g in _slow.GroupBy(h => $"{h.Source} → {h.Handler}").OrderByDescending(g => g.Sum(h => h.Ms)).Take(40))
            sb.AppendLine(inv, $"  {g.Key,-60} {g.Count(),4}x  avg {g.Average(h => h.Ms),5:0} ms  max {g.Max(h => h.Ms),5:0} ms");
        return sb.ToString();
    }

    private void Write(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Keep the file short: the last runs only.
            if (File.Exists(path))
            {
                var old = File.ReadAllLines(path);
                if (old.Length > FileLines) File.WriteAllLines(path, old[^FileLines..]);
            }
            using var file = new StreamWriter(path, append: true, Encoding.UTF8) { AutoFlush = true };
            file.WriteLine();
            file.WriteLine($"==== ED Vektor started {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}");
            foreach (var line in _lines.GetConsumingEnumerable()) file.WriteLine(line);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
