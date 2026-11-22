using Avalonia.Threading;

namespace EdVektor.App.Services;

/// <summary>
/// Runs an action once things have gone quiet: live journal lines come in bursts (a discovery scan writes dozens),
/// and a page that rebuilds a long list should do it once per burst, not once per line. UI thread only.
/// </summary>
public sealed class Debounce(TimeSpan delay, Action action)
{
    private DispatcherTimer? _timer;

    /// <summary>Runs it now (and drops a pending run).</summary>
    public void Now()
    {
        _timer?.Stop();
        action();
    }

    /// <summary>Runs it after the delay, counted from the last call.</summary>
    public void Later()
    {
        if (_timer is null)
        {
            _timer = new DispatcherTimer { Interval = delay };
            _timer.Tick += (_, _) =>
            {
                _timer.Stop();
                action();
            };
        }
        _timer.Stop();
        _timer.Start();
    }
}
