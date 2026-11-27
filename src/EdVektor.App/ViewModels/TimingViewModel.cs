using System.Globalization;
using System.Text;
using EdVektor.App.Services;

namespace EdVektor.App.ViewModels;

/// <summary>
/// The load time in the status bar: how long the last page took to show, and how many freezes this session.
/// A click copies a report (<see cref="PerfLog.Report"/>) to paste when telling how the app feels.
/// </summary>
public sealed class TimingViewModel : ObservableObject
{
    /// <summary>A page slower than this shows in the warning colour.</summary>
    public const double SlowMs = 500;

    private readonly PerfLog _log;

    public TimingViewModel(PerfLog log)
    {
        _log = log;
        log.Changed += Raise;
    }

    private PageLoad? Last => _log.Loads.Count > 0 ? _log.Loads[^1] : null;

    public bool HasLoad => Last is not null;
    public string PageText => Last is { } l ? ShortName(l.Page) : "";
    public string LoadText => Last is { } l ? Ms(l.Ms) : "—";
    public bool IsSlow => Last is { Ms: >= SlowMs };

    public int StallCount => _log.Stalls.Count;
    public bool HasStalls => StallCount > 0;
    public string StallText => StallCount == 1 ? "1 FREEZE" : $"{StallCount} FREEZES";

    public string ToolTip
    {
        get
        {
            var sb = new StringBuilder("How long pages took to show, from the click until drawn.\n");
            foreach (var l in _log.Loads.TakeLast(8).Reverse())
                sb.Append(CultureInfo.InvariantCulture, $"\n{Ms(l.Ms),8}  {l.Page}{(l.FirstOpen ? " (first open)" : "")}");
            sb.Append(CultureInfo.InvariantCulture, $"\n\nFreezes over {StallWatch.ThresholdMs:0} ms this session: {StallCount}");
            if (_log.Stalls.Count > 0 && _log.Stalls[^1] is { } s)
                sb.Append(CultureInfo.InvariantCulture, $"\nLast: {Ms(s.Ms)} on {s.Page}, {PerfLog.Doing(s)}");
            sb.Append("\n\nClick to copy a report of this session.");
            if (_log.FilePath is { } path) sb.Append("\nEverything is also logged in ").Append(path);
            return sb.ToString();
        }
    }

    public string Report(string version) => _log.Report(version);

    /// <summary>"Market › Station"; the start of the app as just "App start" (the tooltip has the page).</summary>
    private static string ShortName(string page) =>
        page.StartsWith("App start", StringComparison.Ordinal) ? "App start" : page;

    private static string Ms(double ms) => ms >= 10000
        ? (ms / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " s"
        : ms.ToString("#,0", CultureInfo.InvariantCulture) + " ms";

    private void Raise()
    {
        foreach (var n in (string[])[nameof(HasLoad), nameof(PageText), nameof(LoadText), nameof(IsSlow), nameof(StallCount),
                     nameof(HasStalls), nameof(StallText), nameof(ToolTip)])
            OnPropertyChanged(n);
    }
}
