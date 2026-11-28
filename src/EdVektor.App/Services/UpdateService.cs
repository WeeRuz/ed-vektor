using System.Diagnostics;
using Avalonia.Threading;
using EdVektor.App.ViewModels;
using EdVektor.Services;
using EdVektor.Services.Updates;

namespace EdVektor.App.Services;

public enum UpdateState { Idle, Checking, UpToDate, Available, NoReleases, Downloading, Installing, Failed }

/// <summary>
/// Updates (Settings › Updates): looks on GitHub for a newer release and, only when you say so, downloads it, puts
/// it in place of EDVektor.exe and restarts the app. Nothing is ever installed by itself. All the work is off the
/// UI thread; what the page shows is changed on the UI thread only.
/// </summary>
public sealed class UpdateService : ObservableObject
{
    /// <summary>Passed to the new exe after an update: it waits for the old one (this process id) to close first.</summary>
    public const string AfterUpdateArg = "--after-update";

    private static readonly TimeSpan FirstCheckDelay = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan CheckEvery = TimeSpan.FromHours(6);

    private readonly SettingsStore _store;
    private readonly ReleaseFeed _feed;
    private readonly UpdateInstaller _installer;
    private readonly Action _shutdown;
    private string? _notInstallable;
    private UpdateState _state = UpdateState.Idle;
    private string _status = "Not checked yet.";
    private Release? _newest;
    private IReadOnlyList<Release> _newer = [];
    private double _progress;
    private bool _dismissed;
    private bool _busy;
    private PeriodicTimer? _timer;

    public UpdateService(SettingsStore store, Action shutdown)
    {
        _store = store;
        _shutdown = shutdown;
        Current = AppVersion.Parse(Version()) ?? new AppVersion(0, 0, 0, 0, "dev");
        var http = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromMinutes(10),
        };
        // GitHub wants a User-Agent on every API call.
        http.DefaultRequestHeaders.UserAgent.ParseAdd(SoftwareIdentity.Create(Current.ToString()).UserAgent);
        _feed = new ReleaseFeed(http);
        _installer = new UpdateInstaller(http, AppContext.BaseDirectory);
        _notInstallable = WhyNotInstallable();

        CheckCommand = new RelayCommand(() => _ = CheckAsync(byHand: true));
        InstallCommand = new RelayCommand(() => _ = InstallAsync());
        SkipCommand = new RelayCommand(Skip);
        LaterCommand = new RelayCommand(() => { _dismissed = true; Changed(); });
        OpenReleasesCommand = new RelayCommand(() => Open(_newest?.PageUrl is { Length: > 0 } url ? url : _feed.ReleasesPage));
    }

    public UpdateSettings Settings => _store.Current.Updates;

    /// <summary>The running version.</summary>
    public AppVersion Current { get; }
    public string CurrentText => $"v{Current}";

    public UpdateState State { get => _state; private set { if (Set(ref _state, value)) Changed(); } }
    public string Status { get => _status; private set => Set(ref _status, value); }

    /// <summary>The newest release that is newer than this one, or null.</summary>
    public Release? Newest => _newest;
    public string NewestText => _newest is { } r ? $"v{r.Version}" : "";
    public string NewestDate => _newest?.Published is { } p ? p.ToLocalTime().ToString("d MMM yyyy") : "";

    /// <summary>Release notes of every version newer than this one, newest first.</summary>
    public string Notes => string.Join("\n\n", _newer.Select(r =>
        // With more than one new version, each gets its own heading.
        (_newer.Count > 1 ? $"v{r.Version}{(r.Published is { } p ? "  ·  " + p.ToLocalTime().ToString("d MMM yyyy") : "")}\n" : "")
        + (ReleaseNotes.ToPlainText(r.Notes) is { Length: > 0 } n ? n : "No release notes.")));

    public bool HasUpdate => _newest is not null;
    public bool IsSkipped => _newest is not null && Settings.SkippedVersion == _newest.Version.ToString();
    public bool IsBusy => _busy;
    public bool IsDownloading => State is UpdateState.Downloading or UpdateState.Installing;
    public double Progress { get => _progress; private set => Set(ref _progress, value); }

    /// <summary>This copy can replace itself: the released EDVektor.exe on Windows, in a folder it may write in.</summary>
    public bool CanInstall => _notInstallable is null;

    /// <summary>Why this copy cannot update itself (run from source, not Windows...), or empty.</summary>
    public string NotInstallableText => _notInstallable ?? "";
    public bool ShowInstall => HasUpdate && CanInstall && !_busy;

    /// <summary>The "update available" button in the top bar: until you skip that version or say "Later".</summary>
    public bool ShowBadge => HasUpdate && CanInstall && !IsSkipped && !_dismissed;

    public bool CheckAutomatically
    {
        get => Settings.CheckAutomatically;
        set
        {
            if (Settings.CheckAutomatically == value) return;
            Settings.CheckAutomatically = value;
            _store.Save();
            OnPropertyChanged();
            if (value) StartTimer();
            else StopTimer();
        }
    }

    public string LastCheckText => Settings.LastCheck is { } t ? $"Last checked {t.ToLocalTime():d MMM HH:mm}." : "";

    public RelayCommand CheckCommand { get; }
    public RelayCommand InstallCommand { get; }
    public RelayCommand SkipCommand { get; }
    public RelayCommand LaterCommand { get; }
    public RelayCommand OpenReleasesCommand { get; }

    /// <summary>After the main window is up: finishes off an update just made, then checks now and then if allowed.</summary>
    public void Start()
    {
        // EDVEKTOR_DEMO_UPDATE=1: shows a made-up new version, to see the page without GitHub (nothing can be installed).
        if (Environment.GetEnvironmentVariable("EDVEKTOR_DEMO_UPDATE") is { Length: > 0 })
        {
            ShowDemo();
            return;
        }
        _ = Task.Run(async () =>
        {
            // The old exe may take a moment to close before its .old file can go.
            for (var i = 0; i < 5; i++)
            {
                var finished = _installer.CleanUp();
                if (finished && i == 0) Ui(() => Status = $"Updated to {CurrentText}.");
                if (!Directory.Exists(_installer.WorkFolder)) break;
                await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
        });
        if (Settings.CheckAutomatically) StartTimer();
    }

    private void StartTimer()
    {
        StopTimer();
        var timer = _timer = new PeriodicTimer(CheckEvery);
        _ = Task.Run(async () =>
        {
            await Task.Delay(FirstCheckDelay).ConfigureAwait(false);
            if (timer != _timer) return;
            await CheckAsync(byHand: false).ConfigureAwait(false);
            while (await timer.WaitForNextTickAsync().ConfigureAwait(false))
                await CheckAsync(byHand: false).ConfigureAwait(false);
        });
    }

    private void StopTimer()
    {
        _timer?.Dispose();
        _timer = null;
    }

    public async Task CheckAsync(bool byHand)
    {
        if (_busy) return;
        _busy = true;
        Ui(() => { Changed(); State = UpdateState.Checking; Status = "Looking for a new version…"; });
        var result = await _feed.CheckAsync(Current).ConfigureAwait(false);
        Ui(() =>
        {
            SetBusy(false);
            Settings.LastCheck = DateTimeOffset.UtcNow;
            _store.Save();
            OnPropertyChanged(nameof(LastCheckText));
            switch (result.Outcome)
            {
                case CheckOutcome.Ok when result.Newer.Count > 0:
                    _newer = result.Newer;
                    _newest = result.Newer[0];
                    State = UpdateState.Available;
                    Status = IsSkipped
                        ? $"v{_newest.Version} is out. You chose to skip it; you can still install it here."
                        : $"v{_newest.Version} is out. You run {CurrentText}.";
                    break;
                case CheckOutcome.Ok:
                    Clear();
                    State = UpdateState.UpToDate;
                    Status = $"You have the newest version ({CurrentText}).";
                    break;
                case CheckOutcome.NoReleases:
                    Clear();
                    State = UpdateState.NoReleases;
                    Status = "No releases to see on GitHub yet. While the repository is private, checks find nothing; they will work once it is public.";
                    break;
                case CheckOutcome.RateLimited:
                    State = HasUpdate ? UpdateState.Available : UpdateState.Failed;
                    Status = "GitHub's hourly limit is used up. The app tries again later.";
                    break;
                default:
                    State = HasUpdate ? UpdateState.Available : UpdateState.Failed;
                    Status = byHand
                        ? $"Could not reach GitHub ({result.Error ?? "no answer"}). Try again later."
                        : "Could not reach GitHub. The app tries again later.";
                    break;
            }
        });
    }

    private async Task InstallAsync()
    {
        if (_busy || _newest is not { } release || !CanInstall) return;
        if (!_installer.CanWriteAppFolder())
        {
            State = UpdateState.Failed;
            Status = $"ED Vektor may not write in its own folder ({_installer.AppFolder}). Move it to a folder of your own, or download the zip from the release page.";
            return;
        }
        SetBusy(true);
        Progress = 0;
        State = UpdateState.Downloading;
        Status = $"Downloading v{release.Version}…";
        try
        {
            var progress = new Progress<double>(p => Progress = p);   // made on the UI thread, so reports land there
            var zip = await Task.Run(() => _installer.DownloadAsync(release, progress));
            State = UpdateState.Installing;
            Status = $"Installing v{release.Version}…";
            await Task.Run(() => _installer.Swap(_installer.Unpack(zip)));

            Status = $"v{release.Version} is in place. Restarting…";
            Settings.SkippedVersion = null;
            _store.Save();
            Process.Start(new ProcessStartInfo(_installer.ExePath)
            {
                UseShellExecute = false,
                WorkingDirectory = _installer.AppFolder,
                ArgumentList = { AfterUpdateArg, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            });
            _shutdown();
        }
        catch (Exception ex) when (ex is UpdateException or IOException or UnauthorizedAccessException
                                       or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            SetBusy(false);
            State = UpdateState.Failed;
            Status = ex is UpdateException ? ex.Message : $"The update failed: {ex.Message}";
        }
    }

    private void ShowDemo()
    {
        var next = Current with { Minor = Current.Minor + 1, Patch = 0, Prerelease = "" };
        const string notes = "## What's Changed\n* Updates: look for new versions on GitHub and install them when you choose by @WeeRuz in https://github.com/WeeRuz/elite-dangerous-helper-app/pull/130\n* Menu editor by @WeeRuz in https://github.com/WeeRuz/elite-dangerous-helper-app/pull/128\n\n**Full Changelog**: https://github.com/WeeRuz/elite-dangerous-helper-app/compare/v0.1.0...v0.2.0";
        _newer = [new Release(next, $"v{next}", $"v{next}", notes, _feed.ReleasesPage, DateTimeOffset.UtcNow.AddDays(-1), null, null, 0, null)];
        _newest = _newer[0];
        _notInstallable = null;   // the buttons show; Update now stops at "no Windows zip"
        OnPropertyChanged(nameof(CanInstall));
        State = UpdateState.Available;
        Status = $"v{next} is out. You run {CurrentText}. (Demo: nothing is downloaded.)";
    }

    private void Skip()
    {
        if (_newest is null) return;
        Settings.SkippedVersion = _newest.Version.ToString();
        _store.Save();
        Status = $"Skipping v{_newest.Version}. You will hear about the next one.";
        Changed();
    }

    private void Clear()
    {
        _newer = [];
        _newest = null;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        Changed();
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(Newest));
        OnPropertyChanged(nameof(NewestText));
        OnPropertyChanged(nameof(NewestDate));
        OnPropertyChanged(nameof(Notes));
        OnPropertyChanged(nameof(HasUpdate));
        OnPropertyChanged(nameof(IsSkipped));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsDownloading));
        OnPropertyChanged(nameof(ShowInstall));
        OnPropertyChanged(nameof(ShowBadge));
    }

    private static void Ui(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }

    private static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    private static string? Version() =>
        System.Reflection.Assembly.GetExecutingAssembly()
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion;

    private static string? WhyNotInstallable()
    {
        if (!OperatingSystem.IsWindows()) return "Updating by itself works in the Windows app only.";
        // `dotnet run` and other builds from source have EDVektor.dll beside them; the released exe is one file.
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, "EDVektor.dll"))
            || !string.Equals(Path.GetFileName(Environment.ProcessPath), UpdateInstaller.ExeName, StringComparison.OrdinalIgnoreCase))
            return "You run ED Vektor from source: update with git pull. The check still shows what is new.";
        return null;
    }

    /// <summary>
    /// The new exe, started by the old one with <see cref="AfterUpdateArg"/>: waits (a while, at most) for the old one
    /// to close, so the two never write settings at the same time.
    /// </summary>
    public static void WaitForOldApp(string[] args)
    {
        var i = Array.IndexOf(args, AfterUpdateArg);
        if (i < 0 || i + 1 >= args.Length || !int.TryParse(args[i + 1], out var pid)) return;
        try
        {
            using var old = Process.GetProcessById(pid);
            old.WaitForExit(TimeSpan.FromSeconds(20));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already gone.
        }
    }
}
