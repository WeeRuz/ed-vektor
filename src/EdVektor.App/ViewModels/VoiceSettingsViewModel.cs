using Avalonia.Threading;
using EdVektor.App.Services;
using EdVektor.Voice;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Settings › Voice: KittenTTS or the Windows voice, the download (with progress), every voice with a play button,
/// speed and volume, and how to get Windows' natural voices. Everything is saved at once and kept between runs.
/// Only the voice itself: spoken alerts come later.
/// </summary>
public sealed class VoiceSettingsViewModel : ObservableObject
{
    /// <summary>
    /// NaturalVoiceSAPIAdapter (free, open source): makes Windows' natural voices (Aria, Jenny, Guy, Sonia...) show up
    /// as ordinary Windows voices, so the app can speak with them. They are quick even on older CPUs.
    /// </summary>
    public const string NaturalVoicesAdapterUrl = "https://github.com/gexgd0419/NaturalVoiceSAPIAdapter";

    private readonly VoiceService _voice;
    private readonly SettingsStore _store;
    private readonly Debounce _saveLater;
    private CancellationTokenSource? _download;
    private CancellationTokenSource? _speaking;
    private object? _playingRow;
    private bool _isDownloading;
    private double _downloadFraction;
    private string _downloadText = "";
    private string? _downloadError;
    private string? _note;
    private string? _timing;
    private VoiceState _busy;
    private IReadOnlyList<string> _windowsVoices = [];
    private bool _warmed;

    public VoiceSettingsViewModel(VoiceService voice, SettingsStore store)
    {
        _voice = voice;
        _store = store;
        _saveLater = new Debounce(TimeSpan.FromMilliseconds(400), store.Save);

        Models = KittenModels.All.Select(m => new ModelOptionViewModel(m, this)).ToList();
        Voices = KittenVoices.All.Select(v => new VoiceRowViewModel(v, this)).ToList();
        Female = Voices.Where(v => v.Voice.Female).ToList();
        Male = Voices.Where(v => !v.Voice.Female).ToList();

        UseKittenCommand = new RelayCommand(() => SetEngine(VoiceSettings.KittenEngineId));
        UseWindowsCommand = new RelayCommand(() => SetEngine(VoiceSettings.WindowsEngineId));
        DownloadCommand = new RelayCommand(Download);
        CancelDownloadCommand = new RelayCommand(() => _download?.Cancel());
        RemoveCommand = new RelayCommand(Remove);
        PlayCommand = new RelayCommand(() => Speak(null, null));
        StopCommand = new RelayCommand(StopSpeaking);
        ResetSampleCommand = new RelayCommand(() => SampleText = VoiceSettings.DefaultSample);
        ResetSpeedCommand = new RelayCommand(() => Speed = 1);
        PlayWindowsCommand = new RelayCommand(() => Speak(new VoiceChoice.Windows(S.WindowsVoice), WindowsRow));
        RefreshWindowsVoicesCommand = new RelayCommand(ListWindowsVoices);

        voice.Removed += (_, _) => Dispatcher.UIThread.Post(RaiseInstall);
        voice.StateChanged += (_, state) => Dispatcher.UIThread.Post(() => Busy = state);
    }

    private VoiceSettings S => _voice.Settings;

    /// <summary>Called when the page is first shown: lists the Windows voices and starts KittenTTS, both off the UI thread.</summary>
    public void WarmUp()
    {
        if (_warmed) return;
        _warmed = true;
        ListWindowsVoices();
        _ = _voice.KeepReadyAsync();
    }

    /// <summary>Lists the installed Windows voices again (after new ones are installed), off the UI thread.</summary>
    private void ListWindowsVoices()
    {
        _ = Task.Run(() =>
        {
            var names = WindowsVoice.Installed();
            Dispatcher.UIThread.Post(() =>
            {
                _windowsVoices = names;
                OnPropertyChanged(nameof(WindowsVoices));
                OnPropertyChanged(nameof(SelectedWindowsVoice));
                OnPropertyChanged(nameof(HasWindowsVoices));
                OnPropertyChanged(nameof(WindowsVoiceCount));
            });
        });
    }

    // ---- Engine ----

    public RelayCommand UseKittenCommand { get; }
    public RelayCommand UseWindowsCommand { get; }
    public bool IsKitten => S.Engine == VoiceSettings.KittenEngineId;
    public bool IsWindows => S.Engine == VoiceSettings.WindowsEngineId;

    /// <summary>The chosen engine can speak (downloaded, or the Windows voice).</summary>
    public bool EngineReady => IsWindows || Installed;
    public bool EngineNotReady => !EngineReady;

    /// <summary>What speaks now, in one line.</summary>
    public string EngineStatus
    {
        get
        {
            if (IsWindows) return $"The Windows voice speaks ({S.WindowsVoice ?? "Windows' default voice"}).";
            if (!Installed)
                return WindowsVoice.IsAvailable
                    ? "KittenTTS is not downloaded yet. Until it is, the Windows voice speaks."
                    : "KittenTTS is not downloaded yet. There is no Windows voice on this system, so nothing can speak until it is.";
            return $"KittenTTS speaks, with {CurrentVoiceName}.";
        }
    }

    public string CurrentVoiceName =>
        _voice.Current() switch
        {
            VoiceChoice.Kitten k => $"{k.Voice.Name} ({k.Voice.Description})",
            _ => "the Windows voice",
        };

    private void SetEngine(string engine)
    {
        if (S.Engine == engine) return;
        S.Engine = engine;
        _store.Save();
        RaiseEngine();
    }

    /// <summary>After any change to which voice speaks: KittenTTS follows it in the background.</summary>
    private void RaiseEngine()
    {
        _ = _voice.KeepReadyAsync();
        OnPropertyChanged(nameof(IsKitten));
        OnPropertyChanged(nameof(IsWindows));
        OnPropertyChanged(nameof(EngineStatus));
        OnPropertyChanged(nameof(EngineReady));
        OnPropertyChanged(nameof(EngineNotReady));
        OnPropertyChanged(nameof(CurrentVoiceName));
        foreach (var v in Voices) v.RaiseCurrent();
    }

    // ---- KittenTTS download ----

    public IReadOnlyList<ModelOptionViewModel> Models { get; }
    public KittenModel Model => _voice.Model;
    public bool Installed => _voice.KittenInstalled;
    public bool NotInstalled => !Installed;
    public bool CanDownload => !Installed && !IsDownloading;
    public string InstalledText => Installed
        ? $"Downloaded: {Model.Title}, {Format.Bytes(_voice.Installer.SizeOnDisk(Model))} on disk."
        : $"{Model.Title}: {Model.SizeText} to download, once. Nothing leaves your computer when it speaks.";

    public string DownloadButtonText => $"Download {Model.Title} ({Model.SizeText})";

    internal void SelectModel(KittenModel model)
    {
        if (IsDownloading || model.Id == S.Model) return;
        S.Model = model.Id;
        _store.Save();
        _ = _voice.ResetAsync();
        foreach (var m in Models) m.Raise();
        RaiseInstall();
        if (Installed) _ = _voice.KeepReadyAsync();
    }

    public bool IsDownloading { get => _isDownloading; private set { if (Set(ref _isDownloading, value)) RaiseInstall(); } }
    public double DownloadFraction { get => _downloadFraction; private set => Set(ref _downloadFraction, value); }
    public string DownloadText { get => _downloadText; private set => Set(ref _downloadText, value); }
    public string? DownloadError { get => _downloadError; private set { if (Set(ref _downloadError, value)) OnPropertyChanged(nameof(HasDownloadError)); } }
    public bool HasDownloadError => DownloadError is not null;

    public RelayCommand DownloadCommand { get; }
    public RelayCommand CancelDownloadCommand { get; }
    public RelayCommand RemoveCommand { get; }

    private async void Download()
    {
        if (IsDownloading || Installed) return;
        DownloadError = null;
        DownloadFraction = 0;
        DownloadText = "Connecting…";
        IsDownloading = true;
        _download = new CancellationTokenSource();
        var progress = new Progress<InstallProgress>(p =>
        {
            DownloadFraction = p.Fraction;
            DownloadText = DescribeProgress(p);
        });
        try
        {
            await _voice.InstallAsync(progress, _download.Token);
            Note = null;
        }
        catch (OperationCanceledException)
        {
            DownloadError = "Stopped. Download again to go on from where it stopped.";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException
                                       or ICSharpCode.SharpZipLib.SharpZipBaseException or FormatException)
        {
            DownloadError = $"The download failed: {ex.Message}";
        }
        finally
        {
            _download.Dispose();
            _download = null;
            IsDownloading = false;
            RaiseInstall();
        }
    }

    internal static string DescribeProgress(InstallProgress p) => p.Phase switch
    {
        InstallPhase.Downloading when p.Total > 0 =>
            $"{p.Bytes / 1e6:0.0} of {p.Total / 1e6:0} MB"
            + (p.BytesPerSecond > 0 ? $" · {p.BytesPerSecond / 1e6:0.0} MB/s" : "")
            + (p.Remaining is { } left ? $" · {Left(left)} left" : ""),
        InstallPhase.Downloading => $"{p.Bytes / 1e6:0.0} MB",
        InstallPhase.Unpacking => "Unpacking…",
        _ => "Done",
    };

    private static string Left(TimeSpan t) =>
        t.TotalSeconds < 60 ? $"{Math.Max(1, Math.Round(t.TotalSeconds)):0} s" : $"{(int)t.TotalMinutes} min {t.Seconds:00} s";

    private async void Remove()
    {
        if (IsDownloading) return;
        StopSpeaking();
        try { await _voice.RemoveAsync(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Note = $"Could not remove it: {ex.Message}"; }
        RaiseInstall();
    }

    private void RaiseInstall()
    {
        OnPropertyChanged(nameof(Model));
        OnPropertyChanged(nameof(Installed));
        OnPropertyChanged(nameof(NotInstalled));
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(InstalledText));
        OnPropertyChanged(nameof(DownloadButtonText));
        OnPropertyChanged(nameof(EngineStatus));
        OnPropertyChanged(nameof(EngineReady));
        OnPropertyChanged(nameof(EngineNotReady));
        foreach (var m in Models) m.Raise();
    }

    // ---- Playing ----

    public RelayCommand PlayCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand ResetSampleCommand { get; }
    public RelayCommand ResetSpeedCommand { get; }

    /// <summary>What happened at the last play, when it is worth saying (the Windows voice spoke instead, an error).</summary>
    public string? Note { get => _note; private set { if (Set(ref _note, value)) OnPropertyChanged(nameof(HasNote)); } }
    public bool HasNote => Note is not null;

    /// <summary>How quickly the last line started, and where the wait went.</summary>
    public string? Timing { get => _timing; private set { if (Set(ref _timing, value)) OnPropertyChanged(nameof(HasTiming)); } }
    public bool HasTiming => _timing is not null;

    /// <summary>KittenTTS is starting or working out the sound.</summary>
    public VoiceState Busy
    {
        get => _busy;
        private set
        {
            if (!Set(ref _busy, value)) return;
            OnPropertyChanged(nameof(BusyText));
            OnPropertyChanged(nameof(IsBusy));
        }
    }

    public string BusyText => _busy switch
    {
        VoiceState.Loading => "Loading the voice…",
        VoiceState.Thinking => "Thinking…",
        _ => "",
    };

    public bool IsBusy => _busy is VoiceState.Loading or VoiceState.Thinking;

    // ---- On / off ----

    /// <summary>The voice is on: KittenTTS is loaded at start and kept ready to speak at once.</summary>
    public bool Enabled
    {
        get => S.Enabled;
        set
        {
            if (S.Enabled == value) return;
            S.Enabled = value;
            _store.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(EnabledText));
            RaiseEngine();
        }
    }

    public string EnabledText => S.Enabled
        ? "On: KittenTTS is loaded when the app starts and kept ready, so it speaks at once, with any of its voices."
        : "Off: nothing is kept in memory and the app does not speak. You can still try voices here.";

    public bool IsPlaying => _playingRow is not null;

    public string SampleText
    {
        get => S.SampleText;
        set
        {
            if (S.SampleText == value) return;
            S.SampleText = value ?? "";
            OnPropertyChanged();
            _saveLater.Later();
        }
    }

    /// <summary>1 is normal; the slider runs from 0.5 to 4 (WeeRuz: some voices speak very slowly).</summary>
    public double Speed
    {
        get => S.Speed;
        set
        {
            var v = Math.Round(Math.Clamp(value, 0.5, 4) * 20) / 20;
            if (Math.Abs(S.Speed - v) < 1e-9) return;
            S.Speed = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SpeedText));
            _saveLater.Later();
        }
    }

    public string SpeedText => $"{S.Speed:0.00}×";

    /// <summary>0 to 100.</summary>
    public double Volume
    {
        get => Math.Round(S.Volume * 100);
        set
        {
            var v = Math.Clamp(Math.Round(value), 0, 100) / 100;
            if (Math.Abs(S.Volume - v) < 1e-9) return;
            S.Volume = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(VolumeText));
            _saveLater.Later();
        }
    }

    public string VolumeText => $"{Math.Round(S.Volume * 100):0} %";

    // Markers for the play buttons that are not voices in a list.
    private static readonly object WindowsRow = new(), CurrentRow = new();

    public bool IsPlayingCurrent => _playingRow == CurrentRow;
    public bool IsPlayingWindows => _playingRow == WindowsRow;

    /// <summary>Speaks the sample line; a second press on the same play button stops it.</summary>
    internal async void Speak(VoiceChoice? choice, object? row)
    {
        row ??= CurrentRow;
        if (_playingRow == row) { StopSpeaking(); return; }
        _speaking?.Cancel();
        var cts = _speaking = new CancellationTokenSource();
        SetPlaying(row);
        Note = null;
        try
        {
            var outcome = await _voice.SpeakAsync(S.SampleText, choice, cts.Token);
            if (!cts.IsCancellationRequested)
            {
                Note = outcome.Note;
                Timing = TimingText(outcome);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!cts.IsCancellationRequested) Note = ex.Message;
        }
        finally
        {
            if (_speaking == cts) { _speaking = null; SetPlaying(null); }
            cts.Dispose();
        }
    }

    private void StopSpeaking()
    {
        _speaking?.Cancel();
        _voice.Stop();
        SetPlaying(null);
    }

    private void SetPlaying(object? row)
    {
        if (_playingRow == row) return;
        var old = _playingRow;
        _playingRow = row;
        (old as VoiceRowViewModel)?.RaisePlaying();
        (row as VoiceRowViewModel)?.RaisePlaying();
        OnPropertyChanged(nameof(IsPlaying));
        OnPropertyChanged(nameof(IsPlayingCurrent));
        OnPropertyChanged(nameof(IsPlayingWindows));
    }

    internal bool IsRowPlaying(object row) => _playingRow == row;

    /// <summary>"Started speaking 0.6 s after the press: thinking 0.5 s for 1.7 s of speech."</summary>
    internal static string? TimingText(SpeakOutcome outcome)
    {
        if (outcome.FirstSound is not { } t) return null;
        var text = $"Started speaking {t.TotalSeconds:0.0} s after the press";
        if (!outcome.ByKitten) return text + ".";
        if (outcome.FromMemory) return text + " (said before, from memory).";
        var parts = new List<string>();
        if (outcome.Loading >= TimeSpan.FromMilliseconds(50)) parts.Add($"loading {outcome.Loading.TotalSeconds:0.0} s");
        parts.Add($"thinking {outcome.Thinking.TotalSeconds:0.0} s for {outcome.FirstPart.TotalSeconds:0.0} s of speech");
        return $"{text}: {string.Join(", ", parts)}.";
    }

    // ---- KittenTTS voices ----

    public IReadOnlyList<VoiceRowViewModel> Voices { get; }
    public IReadOnlyList<VoiceRowViewModel> Female { get; }
    public IReadOnlyList<VoiceRowViewModel> Male { get; }

    internal bool IsCurrent(KittenVoice voice) => IsKitten && S.Voice == voice.Id;

    internal void Use(KittenVoice voice)
    {
        S.Voice = voice.Id;
        S.Engine = VoiceSettings.KittenEngineId;
        _store.Save();
        RaiseEngine();
    }

    // ---- Windows voice ----

    public bool WindowsAvailable => WindowsVoice.IsAvailable;
    public bool HasWindowsVoices => _windowsVoices.Count > 0;
    public const string WindowsDefault = "Windows' default voice";
    public IReadOnlyList<string> WindowsVoices => [WindowsDefault, .. _windowsVoices];
    public RelayCommand PlayWindowsCommand { get; }
    public RelayCommand RefreshWindowsVoicesCommand { get; }
    public string WindowsVoiceCount => _windowsVoices.Count switch
    {
        0 => "No Windows voices found.",
        1 => "1 Windows voice found.",
        var n => $"{n} Windows voices found.",
    };

    public string SelectedWindowsVoice
    {
        get => S.WindowsVoice is { } name && _windowsVoices.Contains(name) ? name : WindowsDefault;
        set
        {
            var name = value is null or WindowsDefault ? null : value;
            if (S.WindowsVoice == name) return;
            S.WindowsVoice = name;
            _store.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(EngineStatus));
        }
    }

}

/// <summary>A KittenTTS download to choose: Nano, Micro or Mini.</summary>
public sealed class ModelOptionViewModel(KittenModel model, VoiceSettingsViewModel owner) : ObservableObject
{
    public KittenModel Model { get; } = model;
    public string Title => $"{Model.Title} · {Model.SizeText}";
    public string Description => Model.Description;
    public bool IsSelected => owner.Model.Id == Model.Id;
    public RelayCommand SelectCommand { get; } = new(() => owner.SelectModel(model));

    internal void Raise() => OnPropertyChanged(nameof(IsSelected));
}

/// <summary>One KittenTTS voice in the list.</summary>
public sealed class VoiceRowViewModel : ObservableObject
{
    private readonly VoiceSettingsViewModel _owner;

    public VoiceRowViewModel(KittenVoice voice, VoiceSettingsViewModel owner)
    {
        Voice = voice;
        _owner = owner;
        PlayCommand = new RelayCommand(() => owner.Speak(new VoiceChoice.Kitten(voice), this));
        UseCommand = new RelayCommand(() => owner.Use(voice));
    }

    public KittenVoice Voice { get; }
    public string Name => Voice.Name;
    public bool IsCurrent => _owner.IsCurrent(Voice);
    public bool IsPlaying => _owner.IsRowPlaying(this);
    public RelayCommand PlayCommand { get; }
    public RelayCommand UseCommand { get; }

    internal void RaiseCurrent() => OnPropertyChanged(nameof(IsCurrent));
    public void RaisePlaying() => OnPropertyChanged(nameof(IsPlaying));
}
