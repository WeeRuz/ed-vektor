using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia.Threading;

namespace EdVektor.App.Services;

/// <summary>How long a page took to show, from the click until it was drawn.</summary>
public sealed record PageLoad(DateTimeOffset At, string Page, bool FirstOpen, double Ms);

/// <summary>A moment the window froze: how long, on which page and what the app was doing then.</summary>
public sealed record Stall(DateTimeOffset At, double Ms, string Page, IReadOnlyList<string> Activity);

/// <summary>One handler of an app event that took long on the UI thread.</summary>
public sealed record SlowHandler(DateTimeOffset At, string Source, string Handler, double Ms);

/// <summary>
/// Measuring the app as it runs: page load times, slow event handlers and (with <see cref="StallWatch"/>) freezes.
/// Everything lands in <see cref="PerfLog"/>. Called on the UI thread only.
/// </summary>
public static class Perf
{
    /// <summary>A handler on the UI thread slower than this is logged.</summary>
    public const double SlowHandlerMs = 16;

    private static readonly List<string> Stack = [];
    private static volatile string _activity = "";
    private static volatile string _page = "";
    private static readonly HashSet<string> Opened = [];
    private static long _loadGeneration;

    /// <summary>What the UI thread is busy with right now ("" when nothing labelled). Read from any thread.</summary>
    public static string CurrentActivity => _activity;

    /// <summary>The page on screen ("Market › Station"). Read from any thread.</summary>
    public static string CurrentPage => _page;

    // ---- Events: time each handler on its own ----------------------------------------------------

    /// <summary>Raises an event, timing every handler, so a slow page or service shows by name.</summary>
    public static void Raise(Action? handler, string source)
    {
        if (handler is null) return;
        foreach (var d in handler.GetInvocationList()) Run(source, d, () => ((Action)d)());
    }

    /// <inheritdoc cref="Raise(Action?, string)"/>
    public static void Raise<T>(Action<T>? handler, T arg, string source)
    {
        if (handler is null) return;
        foreach (var d in handler.GetInvocationList()) Run(source, d, () => ((Action<T>)d)(arg));
    }

    private static void Run(string source, Delegate d, Action call)
    {
        // Off the UI thread nothing can freeze the window: just call it.
        if (!Dispatcher.UIThread.CheckAccess()) { call(); return; }
        var label = $"{source} → {HandlerName(d)}";
        Push(label);
        var start = Stopwatch.GetTimestamp();
        try { call(); }
        finally
        {
            Pop();
            var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (ms >= SlowHandlerMs) PerfLog.Instance.Add(new SlowHandler(DateTimeOffset.Now, source, HandlerName(d), ms));
        }
    }

    /// <summary>Marks a stretch of UI work, so a freeze during it is named: <c>using (Perf.Activity("…")) { … }</c>.</summary>
    public static Scope Activity(string label)
    {
        if (!Dispatcher.UIThread.CheckAccess()) return new Scope(false);
        Push(label);
        return new Scope(true);
    }

    public readonly struct Scope(bool pushed) : IDisposable
    {
        public void Dispose()
        {
            if (pushed) Pop();
        }
    }

    private static volatile string _lastDone = "";
    private static long _lastDoneAt;

    /// <summary>The last labelled work that finished, and when (a Stopwatch timestamp): a freeze right after it is often
    /// the layout of what it changed. Read from any thread.</summary>
    public static (string Label, long At) LastDone => (_lastDone, Interlocked.Read(ref _lastDoneAt));

    private static void Push(string label)
    {
        Stack.Add(label);
        _activity = string.Join(" › ", Stack);
    }

    private static void Pop()
    {
        if (Stack.Count == 0) return;
        _lastDone = Stack[^1];
        Interlocked.Exchange(ref _lastDoneAt, Stopwatch.GetTimestamp());
        Stack.RemoveAt(Stack.Count - 1);
        _activity = string.Join(" › ", Stack);
    }

    /// <summary>"HangarViewModel.Refresh", or the class alone for a lambda.</summary>
    internal static string HandlerName(Delegate d)
    {
        var type = d.Method.DeclaringType;
        while (type is { DeclaringType: not null } && type.IsDefined(typeof(CompilerGeneratedAttribute), false)) type = type.DeclaringType;
        var name = type?.Name ?? "?";
        var tick = name.IndexOf('`');
        if (tick > 0) name = name[..tick];
        return d.Method.Name.StartsWith('<') ? name : $"{name}.{d.Method.Name}";
    }

    // ---- Page load times --------------------------------------------------------------------------

    /// <summary>Start of a page (or tab) change: read before the page is made or switched.</summary>
    public static long StartLoad() => Stopwatch.GetTimestamp();

    /// <summary>
    /// The page is set: measure until it has been laid out and the next frame drawn. A later change replaces one not yet
    /// finished, so only the page you land on counts.
    /// </summary>
    /// <param name="logAs">Name in the log, when not the page itself (the start of the app).</param>
    /// <summary>While pages are preloaded behind the loading cover: tab switches are not page loads.</summary>
    public static bool Quiet { get; set; }

    public static void FinishLoad(long started, string page, string? logAs = null)
    {
        if (Quiet) return;
        _page = page;
        var generation = ++_loadGeneration;
        var first = logAs is not null || Opened.Add(page);
        var name = logAs ?? page;
        // Layout runs before Background jobs; the frame with the new page is drawn at the next animation frame.
        Dispatcher.UIThread.Post(() =>
        {
            if (generation != _loadGeneration) return;
            void Done()
            {
                if (generation != _loadGeneration) return;
                PerfLog.Instance.Add(new PageLoad(DateTimeOffset.Now, name, first, Stopwatch.GetElapsedTime(started).TotalMilliseconds));
            }
            if (TopLevelForFrames is { } top) top.RequestAnimationFrame(_ => Done());
            else Done();
        }, DispatcherPriority.Background);
    }

    /// <summary>The app has started: from the process start until the first page is drawn.</summary>
    public static void FinishStartup(string page)
    {
        var sinceStart = DateTime.Now - Process.GetCurrentProcess().StartTime;
        var started = Stopwatch.GetTimestamp() - (long)(sinceStart.TotalSeconds * Stopwatch.Frequency);
        Opened.Add(page);
        FinishLoad(started, page, "App start › " + page);
    }

    /// <summary>Logs how long after the process started something happened (the loading window showing).</summary>
    public static void LogSinceStart(string what)
    {
        var ms = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
        PerfLog.Instance.Add(new PageLoad(DateTimeOffset.Now, what, true, ms));
    }

    /// <summary>A tab of the open page was picked: "Market › Station".</summary>
    public static void FinishTabLoad(long started, string tab)
    {
        var page = _page;
        var cut = page.IndexOf(" › ", StringComparison.Ordinal);
        FinishLoad(started, (cut > 0 ? page[..cut] : page) + " › " + tab);
    }

    /// <summary>The main window, to wait for its next frame (set by the window when it opens).</summary>
    public static Avalonia.Controls.TopLevel? TopLevelForFrames { get; set; }
}
