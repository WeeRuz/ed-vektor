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
            if (ms >= ThresholdMs && !asleep)
            {
                // Nothing labelled while it waited: name what finished just before (its layout and drawing may be the freeze).
                var (done, doneAt) = Perf.LastDone;
                if (seen.Count == 0 && done.Length > 0 && doneAt >= sent - Stopwatch.Frequency / 5 && doneAt <= answered)
                    seen.Add("just after " + done);
                var began = DateTimeOffset.Now - Stopwatch.GetElapsedTime(sent);
                var stall = new Stall(began, ms, page.Length > 0 ? page : "app start", seen);
                Dispatcher.UIThread.Post(() => PerfLog.Instance.Add(stall));
            }
            Thread.Sleep(PingEveryMs);
        }
    }
}
