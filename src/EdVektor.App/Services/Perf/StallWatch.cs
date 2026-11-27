using System.Diagnostics;
using Avalonia.Threading;

namespace EdVektor.App.Services;

/// <summary>
/// Notices when the window freezes. A background thread asks the UI thread for a reply every few tens of milliseconds;
/// a reply later than <see cref="ThresholdMs"/> is a freeze, logged with the page on screen and what the UI thread was
/// doing meanwhile (<see cref="Perf.CurrentActivity"/>, sampled while it waits).
/// </summary>
public sealed class StallWatch : IDisposable
{
    public const double ThresholdMs = 100;
    private const int PingEveryMs = 50;
    private const int SampleEveryMs = 10;

    private volatile bool _stop;
    private long _answered;

    public StallWatch()
    {
        new Thread(Loop) { IsBackground = true, Name = "Stall watch" }.Start();
    }

    public void Dispose() => _stop = true;

    private void Loop()
    {
        while (!_stop)
        {
            Interlocked.Exchange(ref _answered, 0);
            var sent = Stopwatch.GetTimestamp();
            var gcPause = GC.GetTotalPauseDuration();
            var gcCounts = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
            Dispatcher.UIThread.Post(() => Interlocked.Exchange(ref _answered, Stopwatch.GetTimestamp()), DispatcherPriority.Send);

            var seen = new List<string>();
            var page = Perf.CurrentPage;
            var lastWake = sent;
            var asleep = false;
            long answered;
            while ((answered = Interlocked.Read(ref _answered)) == 0 && !_stop)
            {
                Thread.Sleep(SampleEveryMs);
                var now = Stopwatch.GetTimestamp();
                // The computer slept (or this thread was starved for a second): not the app's fault.
                if (Stopwatch.GetElapsedTime(lastWake, now).TotalMilliseconds > 1000) asleep = true;
                lastWake = now;
                if (Stopwatch.GetElapsedTime(sent, now).TotalMilliseconds < ThresholdMs / 2) continue;
                var doing = Perf.CurrentActivity;
                if (doing.Length > 0 && !seen.Contains(doing)) seen.Add(doing);
            }
            if (_stop) return;

            var ms = Stopwatch.GetElapsedTime(sent, answered).TotalMilliseconds;
            // A garbage collection stops every thread, this one too: then the gap is the app's after all.
            var paused = (GC.GetTotalPauseDuration() - gcPause).TotalMilliseconds;
            if (asleep && paused >= ms / 2) asleep = false;
            if (ms >= ThresholdMs && !asleep)
            {
                if (paused >= 20)
                {
                    var (g0, g1, g2) = (GC.CollectionCount(0) - gcCounts.Item1, GC.CollectionCount(1) - gcCounts.Item2, GC.CollectionCount(2) - gcCounts.Item3);
                    var kinds = string.Join(", ", new[] { (g2, "full"), (g1 - g2, "gen1"), (g0 - g1, "gen0") }.Where(k => k.Item1 > 0).Select(k => $"{k.Item1} {k.Item2}"));
                    seen.Add($"garbage collection paused the app {paused:0} ms ({kinds}, heap {GC.GetTotalMemory(false) / 1048576} MB)");
                }
                // Nothing labelled while it waited: name what finished just before (its layout and drawing may be the freeze).
                var (done, doneAt) = Perf.LastDone;
                if (seen.All(a => a.StartsWith("garbage", StringComparison.Ordinal)) && done.Length > 0 && doneAt >= sent - Stopwatch.Frequency / 5 && doneAt <= answered)
                    seen.Add("just after " + done);
                var began = DateTimeOffset.Now - Stopwatch.GetElapsedTime(sent);
                var stall = new Stall(began, ms, page.Length > 0 ? page : "app start", seen);
                Dispatcher.UIThread.Post(() => PerfLog.Instance.Add(stall));
            }
            Thread.Sleep(PingEveryMs);
        }
    }
}
