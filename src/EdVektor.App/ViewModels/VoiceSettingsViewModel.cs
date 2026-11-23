using System.Collections.ObjectModel;
using Avalonia.Threading;
using EdVektor.App.Services;
using EdVektor.Voice;

namespace EdVektor.App.ViewModels;

/// <summary>
/// Settings › Voice: Piper, Kokoro or the Windows voice, the downloads (with progress), every voice with a play button,
/// speed and volume, and own voices mixed from Kokoro's. Everything is saved at once and kept between runs.
/// Only the voice itself: spoken alerts come later.
/// </summary>
public sealed class VoiceSettingsViewModel : ObservableObject
{
    /// <summary>Kokoro's own page where every voice can be tried in the browser, before anything is downloaded.</summary>
    public const string TryOnlineUrl = "https://huggingface.co/spaces/hexgrad/Kokoro-TTS";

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
    private VoiceState _busy;
    private string? _editing;
    private string _draftName;
    private string? _draftError;
    private IReadOnlyList<string> _windowsVoices = [];
    private bool _warmed;

    public VoiceSettingsViewModel(VoiceService voice, SettingsStore store)
    {
        _voice = voice;
        _store = store;
        _saveLater = new Debounce(TimeSpan.FromMilliseconds(400), store.Save);

        Models = KokoroModels.All.Select(m => new ModelOptionViewModel(m, this)).ToList();
        Voices = KokoroVoices.All.Select(v => new VoiceRowViewModel(v, this)).ToList();
        AmericanFemale = Voices.Where(v => v.Voice is { Accent: VoiceAccent.American, Female: true }).ToList();
        AmericanMale = Voices.Where(v => v.Voice is { Accent: VoiceAccent.American, Female: false }).ToList();
        BritishFemale = Voices.Where(v => v.Voice is { Accent: VoiceAccent.British, Female: true }).ToList();
        BritishMale = Voices.Where(v => v.Voice is { Accent: VoiceAccent.British, Female: false }).ToList();
        PiperRows = PiperVoices.All.Select(v => new PiperRowViewModel(v, this)).ToList();
        OwnVoices = new ObservableCollection<OwnVoiceRowViewModel>(S.Mixes.Select(m => new OwnVoiceRowViewModel(m, this)));

        var draft = S.Draft ?? NewDraft();
        S.Draft = draft;
        _draftName = draft.Name;
        DraftParts = new ObservableCollection<MixPartViewModel>(draft.Parts.Select(p => new MixPartViewModel(p, this)));

        UsePiperCommand = new RelayCommand(() => SetEngine(VoiceSettings.PiperEngineId));
        UseKokoroCommand = new RelayCommand(() => SetEngine(VoiceSettings.KokoroEngineId));
        UseWindowsCommand = new RelayCommand(() => SetEngine(VoiceSettings.WindowsEngineId));
        DownloadCommand = new RelayCommand(Download);
        CancelDownloadCommand = new RelayCommand(() => _download?.Cancel());
        RemoveCommand = new RelayCommand(Remove);
        PlayCommand = new RelayCommand(() => Speak(null, null));
        StopCommand = new RelayCommand(StopSpeaking);
        ResetSampleCommand = new RelayCommand(() => SampleText = VoiceSettings.DefaultSample);
        ResetSpeedCommand = new RelayCommand(() => Speed = 1);
        PlayWindowsCommand = new RelayCommand(() => Speak(new VoiceChoice.Windows(S.WindowsVoice), WindowsRow));
        AddPartCommand = new RelayCommand(AddPart);
        TryDraftCommand = new RelayCommand(() => Speak(new VoiceChoice.Draft(S.Draft!.Clone()), DraftRow));
        SaveDraftCommand = new RelayCommand(SaveDraft);
        NewDraftCommand = new RelayCommand(StartNewDraft);

        voice.Removed += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            RaiseInstall();
            foreach (var p in PiperRows) p.RaiseInstall();
        });
        voice.StateChanged += (_, state) => Dispatcher.UIThread.Post(() => Busy = state);
    }

    private VoiceSettings S => _voice.Settings;

    /// <summary>Called when the page is first shown: lists the Windows voices and starts Kokoro, both off the UI thread.</summary>
    public void WarmUp()
    {
        if (_warmed) return;
        _warmed = true;
        _ = Task.Run(() =>
        {
            var names = WindowsVoice.Installed();
            Dispatcher.UIThread.Post(() =>
            {
                _windowsVoices = names;
                OnPropertyChanged(nameof(WindowsVoices));
                OnPropertyChanged(nameof(SelectedWindowsVoice));
                OnPropertyChanged(nameof(HasWindowsVoices));
            });
        });
        _ = _voice.KeepReadyAsync();
    }

    // ---- Engine ----

    public RelayCommand UsePiperCommand { get; }
    public RelayCommand UseKokoroCommand { get; }
    public RelayCommand UseWindowsCommand { get; }
    public bool IsPiper => S.Engine == VoiceSettings.PiperEngineId;
    public bool IsKokoro => S.Engine == VoiceSettings.KokoroEngineId;

    /// <summary>The chosen engine can speak (downloaded, or the Windows voice).</summary>
    public bool EngineReady => _voice.Current() switch
    {
        VoiceChoice.Piper p => _voice.PiperInstalled(p.Voice),
        VoiceChoice.Windows => true,
        _ => Installed,
    };
    public bool EngineNotReady => !EngineReady;
    public bool IsWindows => S.Engine == VoiceSettings.WindowsEngineId;

    /// <summary>What speaks now, in one line.</summary>
    public string EngineStatus
    {
        get
        {
            if (IsWindows) return $"The Windows voice speaks ({S.WindowsVoice ?? "Windows' default voice"}).";
            if (_voice.Current() is VoiceChoice.Piper p)
            {
                if (_voice.PiperInstalled(p.Voice)) return $"Piper speaks, with {CurrentVoiceName}.";
                return WindowsVoice.IsAvailable
                    ? $"The Piper voice {p.Voice.Name} is not downloaded yet. Until it is, the Windows voice speaks."
                    : $"The Piper voice {p.Voice.Name} is not downloaded yet, so nothing can speak until it is.";
            }
            if (!Installed)
                return WindowsVoice.IsAvailable
                    ? "Kokoro is not downloaded yet. Until it is, the Windows voice speaks."
                    : "Kokoro is not downloaded yet. There is no Windows voice on this system, so nothing can speak until it is.";
            return $"Kokoro speaks, with {CurrentVoiceName}.";
        }
    }

    public string CurrentVoiceName =>
        _voice.Current() switch
        {
            VoiceChoice.Kokoro k => $"{k.Voice.Name} ({k.Voice.Description})",
            VoiceChoice.Piper p => $"{p.Voice.Name} ({p.Voice.Description})",
            VoiceChoice.Own o => $"{o.Name} (own voice)",
            _ => "the Windows voice",
        };

    private void SetEngine(string engine)
    {
        if (S.Engine == engine) return;
        S.Engine = engine;
        _store.Save();
        RaiseEngine();
    }

    /// <summary>After any change to which voice speaks: the ready Kokoro follows it in the background.</summary>
    private void RaiseEngine()
    {
        _ = _voice.KeepReadyAsync();
        OnPropertyChanged(nameof(IsPiper));
        OnPropertyChanged(nameof(IsKokoro));
        OnPropertyChanged(nameof(IsWindows));
        OnPropertyChanged(nameof(EngineStatus));
        OnPropertyChanged(nameof(EngineReady));
        OnPropertyChanged(nameof(EngineNotReady));
        OnPropertyChanged(nameof(CurrentVoiceName));
        foreach (var p in PiperRows) p.RaiseCurrent();
        foreach (var v in Voices) v.RaiseCurrent();
        foreach (var o in OwnVoices) o.RaiseCurrent();
    }

    // ---- Kokoro download ----

    public IReadOnlyList<ModelOptionViewModel> Models { get; }
    public KokoroModel Model => _voice.Model;
    public bool Installed => _voice.KokoroInstalled;
    public bool NotInstalled => !Installed;
    public bool CanDownload => !Installed && !IsDownloading;
    public string InstalledText => Installed
        ? $"Downloaded: {Model.Title}, {Format.Bytes(_voice.Installer.SizeOnDisk(Model))} on disk."
        : $"{Model.Title}: {Model.SizeText} to download, once. Nothing leaves your computer when it speaks.";

    public string DownloadButtonText => $"Download {Model.Title} ({Model.SizeText})";

    internal void SelectModel(KokoroModel model)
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
            _ = _voice.KeepReadyAsync();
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

    /// <summary>How quickly the last line started, so it is easy to see that the voice is ready.</summary>
    public string? Timing { get => _timing; private set { if (Set(ref _timing, value)) OnPropertyChanged(nameof(HasTiming)); } }
    public bool HasTiming => _timing is not null;
    private string? _timing;

    /// <summary>Kokoro is starting or working out the sound (the first line after start takes a moment).</summary>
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

    /// <summary>Loading: Kokoro reads its model (a new voice of the other accent, a new mix, or the first time). Thinking: a new line.</summary>
    public string BusyText => _busy switch
    {
        VoiceState.Loading => "Loading the voice…",
        VoiceState.Thinking => "Thinking…",
        _ => "",
    };

    public bool IsBusy => _busy is VoiceState.Loading or VoiceState.Thinking;

    // ---- On / off ----

    /// <summary>The voice is on: the voice in use is loaded at start and kept ready to speak at once.</summary>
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
        ? "On: the voice in use is loaded when the app starts and kept ready, so it speaks at once. Only choosing another voice or making a mix takes a moment."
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

    /// <summary>1 is normal; the slider runs from 0.7 to 1.5.</summary>
    public double Speed
    {
        get => S.Speed;
        set
        {
            var v = Math.Round(Math.Clamp(value, 0.5, 2) * 20) / 20;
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

    // Markers for the rows that are not voices in a list (the play buttons of the Windows voice and the editor).
    private static readonly object WindowsRow = new(), DraftRow = new(), CurrentRow = new();

    public bool IsPlayingCurrent => _playingRow == CurrentRow;
    public bool IsPlayingWindows => _playingRow == WindowsRow;
    public bool IsPlayingDraft => _playingRow == DraftRow;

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
        (old as IPlayRow)?.RaisePlaying();
        (row as IPlayRow)?.RaisePlaying();
        OnPropertyChanged(nameof(IsPlaying));
        OnPropertyChanged(nameof(IsPlayingCurrent));
        OnPropertyChanged(nameof(IsPlayingWindows));
        OnPropertyChanged(nameof(IsPlayingDraft));
    }

    internal bool IsRowPlaying(object row) => _playingRow == row;

    // ---- Piper voices ----

    public IReadOnlyList<PiperRowViewModel> PiperRows { get; }

    internal bool IsPiperCurrent(PiperVoice voice) => IsPiper && S.PiperVoice == voice.Id;

    internal void UsePiper(PiperVoice voice)
    {
        S.PiperVoice = voice.Id;
        S.Engine = VoiceSettings.PiperEngineId;
        _store.Save();
        RaiseEngine();
    }

    internal VoiceService VoiceService => _voice;

    internal void PiperInstallChanged()
    {
        OnPropertyChanged(nameof(EngineStatus));
        OnPropertyChanged(nameof(EngineReady));
        OnPropertyChanged(nameof(EngineNotReady));
    }

    internal void StopForRemove() => StopSpeaking();

    internal void SetNote(string? note) => Note = note;

    // ---- Kokoro voices ----

    public IReadOnlyList<VoiceRowViewModel> Voices { get; }
    public IReadOnlyList<VoiceRowViewModel> AmericanFemale { get; }
    public IReadOnlyList<VoiceRowViewModel> AmericanMale { get; }
    public IReadOnlyList<VoiceRowViewModel> BritishFemale { get; }
    public IReadOnlyList<VoiceRowViewModel> BritishMale { get; }

    internal bool IsCurrent(string voiceSetting) => IsKokoro && S.Voice == voiceSetting;

    internal void Use(string voiceSetting)
    {
        S.Voice = voiceSetting;
        if (S.Engine != VoiceSettings.KokoroEngineId) S.Engine = VoiceSettings.KokoroEngineId;
        _store.Save();
        foreach (var v in Voices) v.RaiseCurrent();
        foreach (var o in OwnVoices) o.RaiseCurrent();
        RaiseEngine();
    }

    // ---- Windows voice ----

    public bool WindowsAvailable => WindowsVoice.IsAvailable;
    public bool HasWindowsVoices => _windowsVoices.Count > 0;
    public const string WindowsDefault = "Windows' default voice";
    public IReadOnlyList<string> WindowsVoices => [WindowsDefault, .. _windowsVoices];
    public RelayCommand PlayWindowsCommand { get; }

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

    // ---- Own voices ----

    public ObservableCollection<OwnVoiceRowViewModel> OwnVoices { get; }
    public bool HasOwnVoices => OwnVoices.Count > 0;
    public string OwnVoicesHint => $"{OwnVoices.Count} of {KokoroVoices.MaxMixes} own voices.";

    internal void EditMix(VoiceMix mix)
    {
        _editing = mix.Name;
        LoadDraft(mix.Clone());
    }

    internal void DeleteMix(OwnVoiceRowViewModel row)
    {
        StopSpeaking();
        S.Mixes.Remove(row.Mix);
        OwnVoices.Remove(row);
        if (S.Voice == VoiceSettings.MixPrefix + row.Mix.Name) S.Voice = KokoroVoices.DefaultVoice;
        if (_editing == row.Mix.Name) _editing = null;
        _store.Save();
        foreach (var v in Voices) v.RaiseCurrent();
        RaiseOwn();
        RaiseEngine();
    }

    private void RaiseOwn()
    {
        OnPropertyChanged(nameof(HasOwnVoices));
        OnPropertyChanged(nameof(OwnVoicesHint));
        OnPropertyChanged(nameof(EditorTitle));
        OnPropertyChanged(nameof(SaveDraftText));
    }

    // ---- The mix editor ----

    public ObservableCollection<MixPartViewModel> DraftParts { get; }
    public RelayCommand AddPartCommand { get; }
    public RelayCommand TryDraftCommand { get; }
    public RelayCommand SaveDraftCommand { get; }
    public RelayCommand NewDraftCommand { get; }

    public string EditorTitle => _editing is null ? "Make your own voice" : $"Edit {_editing}";
    public string SaveDraftText => _editing is null ? "Save as own voice" : "Save changes";
    public bool CanAddPart => DraftParts.Count < 4;

    public string DraftName
    {
        get => _draftName;
        set
        {
            if (!Set(ref _draftName, value ?? "")) return;
            S.Draft!.Name = _draftName;
            DraftError = null;
            _saveLater.Later();
        }
    }

    public string? DraftError { get => _draftError; private set { if (Set(ref _draftError, value)) OnPropertyChanged(nameof(HasDraftError)); } }
    public bool HasDraftError => DraftError is not null;

    public string DraftRecipe => S.Draft!.IsUsable ? S.Draft.Recipe : "Give at least one voice a share above 0.";

    internal void DraftChanged()
    {
        foreach (var p in DraftParts) p.RaiseShare();
        OnPropertyChanged(nameof(DraftRecipe));
        OnPropertyChanged(nameof(CanAddPart));
        DraftError = null;
        _saveLater.Later();
    }

    private void AddPart()
    {
        if (!CanAddPart) return;
        var used = DraftParts.Select(p => p.Part.Voice).ToHashSet();
        var next = KokoroVoices.ByGrade().FirstOrDefault(v => !used.Contains(v.Id)) ?? KokoroVoices.All[0];
        var part = new VoiceMixPart { Voice = next.Id, Weight = 50 };
        S.Draft!.Parts.Add(part);
        DraftParts.Add(new MixPartViewModel(part, this));
        DraftChanged();
    }

    internal void RemovePart(MixPartViewModel row)
    {
        S.Draft!.Parts.Remove(row.Part);
        DraftParts.Remove(row);
        DraftChanged();
    }

    private void SaveDraft()
    {
        var name = DraftName.Trim();
        var draft = S.Draft!;
        if (name.Length == 0) { DraftError = "Give the voice a name."; return; }
        if (!draft.IsUsable) { DraftError = "Give at least one voice a share above 0."; return; }
        if (S.Mixes.Any(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && m.Name != _editing))
        {
            DraftError = $"There is already an own voice called {name}.";
            return;
        }

        var mix = draft.Clone();
        mix.Name = name;
        var at = _editing is null ? -1 : S.Mixes.FindIndex(m => m.Name == _editing);
        if (at >= 0)
        {
            var wasCurrent = S.Voice == VoiceSettings.MixPrefix + _editing;
            S.Mixes[at] = mix;
            OwnVoices[at] = new OwnVoiceRowViewModel(mix, this);
            if (wasCurrent) S.Voice = VoiceSettings.MixPrefix + name;
        }
        else
        {
            if (S.Mixes.Count >= KokoroVoices.MaxMixes)
            {
                DraftError = $"There is room for {KokoroVoices.MaxMixes} own voices. Delete one to make room.";
                return;
            }
            S.Mixes.Add(mix);
            OwnVoices.Add(new OwnVoiceRowViewModel(mix, this));
        }
        _editing = name;
        DraftName = name;
        _store.Save();
        RaiseOwn();
        RaiseEngine();
    }

    private void StartNewDraft()
    {
        _editing = null;
        LoadDraft(NewDraft());
    }

    private void LoadDraft(VoiceMix draft)
    {
        S.Draft = draft;
        _draftName = draft.Name;
        OnPropertyChanged(nameof(DraftName));
        DraftParts.Clear();
        foreach (var p in draft.Parts) DraftParts.Add(new MixPartViewModel(p, this));
        DraftError = null;
        DraftChanged();
        RaiseOwn();
    }

    /// <summary>"Started speaking 0.6 s after the press: thinking 0.5 s for 1.7 s of speech."</summary>
    internal static string? TimingText(SpeakOutcome outcome)
    {
        if (outcome.FirstSound is not { } t) return null;
        var text = $"Started speaking {t.TotalSeconds:0.0} s after the press";
        if (!outcome.ByModel) return text + ".";
        if (outcome.FromMemory) return text + " (said before, from memory).";
        var parts = new List<string>();
        if (outcome.Loading >= TimeSpan.FromMilliseconds(50)) parts.Add($"loading {outcome.Loading.TotalSeconds:0.0} s");
        parts.Add($"thinking {outcome.Thinking.TotalSeconds:0.0} s for {outcome.FirstPart.TotalSeconds:0.0} s of speech");
        return $"{text}: {string.Join(", ", parts)}.";
    }

    private static VoiceMix NewDraft() => new()
    {
        Name = "",
        Parts = [new() { Voice = "af_heart", Weight = 60 }, new() { Voice = "bm_george", Weight = 40 }],
    };
}

/// <summary>A row with a play button that shows when it is playing.</summary>
internal interface IPlayRow
{
    void RaisePlaying();
}

/// <summary>A Kokoro download to choose: Fast or Small.</summary>
public sealed class ModelOptionViewModel(KokoroModel model, VoiceSettingsViewModel owner) : ObservableObject
{
    public KokoroModel Model { get; } = model;
    public string Title => $"{Model.Title} · {Model.SizeText}";
    public string Description => Model.Description;
    public bool IsSelected => owner.Model.Id == Model.Id;
    public RelayCommand SelectCommand { get; } = new(() => owner.SelectModel(model));

    internal void Raise() => OnPropertyChanged(nameof(IsSelected));
}

/// <summary>One Piper voice: its own download (with progress), play, use and remove.</summary>
public sealed class PiperRowViewModel : ObservableObject, IPlayRow
{
    private readonly VoiceSettingsViewModel _owner;
    private CancellationTokenSource? _download;
    private bool _isDownloading;
    private double _fraction;
    private string _progressText = "";
    private string? _error;

    public PiperRowViewModel(PiperVoice voice, VoiceSettingsViewModel owner)
    {
        Voice = voice;
        _owner = owner;
        PlayCommand = new RelayCommand(() => owner.Speak(new VoiceChoice.Piper(voice), this));
        UseCommand = new RelayCommand(() => owner.UsePiper(voice));
        DownloadCommand = new RelayCommand(Download);
        CancelCommand = new RelayCommand(() => _download?.Cancel());
        RemoveCommand = new RelayCommand(Remove);
    }

    public PiperVoice Voice { get; }
    public string Name => Voice.Name;
    public string Description => Voice.Description;
    public string Licence => Voice.Licence;
    public string DownloadText => $"Download ({Voice.Download.SizeText})";
    public bool IsInstalled => _owner.VoiceService.PiperInstalled(Voice);
    public bool CanDownload => !IsInstalled && !IsDownloading;
    public bool IsCurrent => _owner.IsPiperCurrent(Voice);
    public bool CanUse => !IsCurrent;
    public bool IsPlaying => _owner.IsRowPlaying(this);
    public RelayCommand PlayCommand { get; }
    public RelayCommand UseCommand { get; }
    public RelayCommand DownloadCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand RemoveCommand { get; }

    public bool IsDownloading { get => _isDownloading; private set { if (Set(ref _isDownloading, value)) RaiseInstall(); } }
    public double Fraction { get => _fraction; private set => Set(ref _fraction, value); }
    public string ProgressText { get => _progressText; private set => Set(ref _progressText, value); }
    public string? Error { get => _error; private set { if (Set(ref _error, value)) OnPropertyChanged(nameof(HasError)); } }
    public bool HasError => _error is not null;

    private async void Download()
    {
        if (IsDownloading || IsInstalled) return;
        Error = null;
        Fraction = 0;
        ProgressText = "Connecting…";
        IsDownloading = true;
        var cts = _download = new CancellationTokenSource();
        var progress = new Progress<InstallProgress>(p =>
        {
            Fraction = p.Fraction;
            ProgressText = VoiceSettingsViewModel.DescribeProgress(p);
        });
        try { await _owner.VoiceService.InstallPiperAsync(Voice, progress, cts.Token); }
        catch (OperationCanceledException) { Error = "Stopped. Download again to go on from where it stopped."; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException
                                       or ICSharpCode.SharpZipLib.SharpZipBaseException or FormatException)
        {
            Error = $"The download failed: {ex.Message}";
        }
        finally
        {
            cts.Dispose();
            _download = null;
            IsDownloading = false;
            _owner.PiperInstallChanged();
        }
    }

    private async void Remove()
    {
        if (IsDownloading) return;
        _owner.StopForRemove();
        try { await _owner.VoiceService.RemovePiperAsync(Voice); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Error = $"Could not remove it: {ex.Message}"; }
        RaiseInstall();
        _owner.PiperInstallChanged();
    }

    internal void RaiseInstall()
    {
        OnPropertyChanged(nameof(IsInstalled));
        OnPropertyChanged(nameof(CanDownload));
    }

    internal void RaiseCurrent()
    {
        OnPropertyChanged(nameof(IsCurrent));
        OnPropertyChanged(nameof(CanUse));
    }

    public void RaisePlaying() => OnPropertyChanged(nameof(IsPlaying));
}

/// <summary>One Kokoro voice in the list.</summary>
public sealed class VoiceRowViewModel : ObservableObject, IPlayRow
{
    private readonly VoiceSettingsViewModel _owner;

    public VoiceRowViewModel(KokoroVoice voice, VoiceSettingsViewModel owner)
    {
        Voice = voice;
        _owner = owner;
        PlayCommand = new RelayCommand(() => owner.Speak(new VoiceChoice.Kokoro(voice), this));
        UseCommand = new RelayCommand(() => owner.Use(voice.Id));
    }

    public KokoroVoice Voice { get; }
    public string Name => Voice.Name;
    public string Grade => Voice.Grade;
    public bool IsTopGrade => KokoroVoices.GradeRank(Voice.Grade) <= KokoroVoices.GradeRank("B-");
    public string GradeTip => $"Kokoro's own rating of this voice: {Voice.Grade} (A is best, F is worst).";
    public bool IsCurrent => _owner.IsCurrent(Voice.Id);
    public bool IsPlaying => _owner.IsRowPlaying(this);
    public RelayCommand PlayCommand { get; }
    public RelayCommand UseCommand { get; }

    internal void RaiseCurrent() => OnPropertyChanged(nameof(IsCurrent));
    public void RaisePlaying() => OnPropertyChanged(nameof(IsPlaying));
}

/// <summary>One own voice in the list.</summary>
public sealed class OwnVoiceRowViewModel : ObservableObject, IPlayRow
{
    private readonly VoiceSettingsViewModel _owner;

    public OwnVoiceRowViewModel(VoiceMix mix, VoiceSettingsViewModel owner)
    {
        Mix = mix;
        _owner = owner;
        PlayCommand = new RelayCommand(() => owner.Speak(new VoiceChoice.Own(mix.Name), this));
        UseCommand = new RelayCommand(() => owner.Use(VoiceSettings.MixPrefix + mix.Name));
        EditCommand = new RelayCommand(() => owner.EditMix(mix));
        DeleteCommand = new RelayCommand(() => owner.DeleteMix(this));
    }

    public VoiceMix Mix { get; }
    public string Name => Mix.Name;
    public string Recipe => Mix.Recipe;
    public bool IsCurrent => _owner.IsCurrent(VoiceSettings.MixPrefix + Mix.Name);
    public bool IsPlaying => _owner.IsRowPlaying(this);
    public RelayCommand PlayCommand { get; }
    public RelayCommand UseCommand { get; }
    public RelayCommand EditCommand { get; }
    public RelayCommand DeleteCommand { get; }

    internal void RaiseCurrent() => OnPropertyChanged(nameof(IsCurrent));
    public void RaisePlaying() => OnPropertyChanged(nameof(IsPlaying));
}

/// <summary>One voice in the mix being edited, and its share.</summary>
public sealed class MixPartViewModel : ObservableObject
{
    private readonly VoiceSettingsViewModel _owner;

    public MixPartViewModel(VoiceMixPart part, VoiceSettingsViewModel owner)
    {
        Part = part;
        _owner = owner;
        RemoveCommand = new RelayCommand(() => owner.RemovePart(this));
    }

    public VoiceMixPart Part { get; }

    public static IReadOnlyList<KokoroVoice> Choices { get; } = KokoroVoices.All;

    public KokoroVoice? SelectedVoice
    {
        get => KokoroVoices.Find(Part.Voice);
        set
        {
            if (value is null || value.Id == Part.Voice) return;
            Part.Voice = value.Id;
            OnPropertyChanged();
            _owner.DraftChanged();
        }
    }

    /// <summary>0 to 100; the shares are scaled to 100 % together.</summary>
    public double Weight
    {
        get => Part.Weight;
        set
        {
            var v = Math.Clamp(Math.Round(value), 0, 100);
            if (Math.Abs(Part.Weight - v) < 1e-9) return;
            Part.Weight = v;
            OnPropertyChanged();
            _owner.DraftChanged();
        }
    }

    /// <summary>This voice's share of the whole mix.</summary>
    public string ShareText
    {
        get
        {
            var total = _owner.DraftParts.Where(p => KokoroVoices.Find(p.Part.Voice) is not null).Sum(p => Math.Max(0, p.Part.Weight));
            return total <= 0 ? "0 %" : $"{Math.Round(Math.Max(0, Part.Weight) / total * 100):0} %";
        }
    }

    public RelayCommand RemoveCommand { get; }

    internal void RaiseShare() => OnPropertyChanged(nameof(ShareText));
}
