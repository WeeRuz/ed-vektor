namespace EdVektor.Voice;

/// <summary>The voice settings, saved with the app's settings.</summary>
public sealed class VoiceSettings
{
    public const string KokoroEngineId = "kokoro";
    public const string WindowsEngineId = "windows";
    public const string MixPrefix = "mix:";
    public const string DefaultSample = "Frame shift drive charging. Jumping to Colonia in five seconds, Commander.";

    /// <summary>"kokoro" (falls back to the Windows voice until it is downloaded) or "windows".</summary>
    public string Engine { get; set; } = KokoroEngineId;

    /// <summary>Which Kokoro download: "standard" or "full" (see <see cref="KokoroModels"/>).</summary>
    public string Model { get; set; } = KokoroModels.Standard.Id;

    /// <summary>The Kokoro voice ("af_heart"), or an own voice as "mix:" and its name.</summary>
    public string Voice { get; set; } = KokoroVoices.DefaultVoice;

    /// <summary>1 is normal, 0.5 to 2.</summary>
    public double Speed { get; set; } = 1.0;

    /// <summary>0 to 1.</summary>
    public double Volume { get; set; } = 0.8;

    /// <summary>The Windows voice; null is Windows' default.</summary>
    public string? WindowsVoice { get; set; }

    /// <summary>Own voices, in the order they were made (at most <see cref="KokoroVoices.MaxMixes"/>).</summary>
    public List<VoiceMix> Mixes { get; set; } = [];

    /// <summary>The mix in the editor, kept between runs so nothing is lost.</summary>
    public VoiceMix? Draft { get; set; }

    /// <summary>The line the voices say when you try them.</summary>
    public string SampleText { get; set; } = DefaultSample;

    public VoiceSettings Normalize()
    {
        if (Engine is not (KokoroEngineId or WindowsEngineId)) Engine = KokoroEngineId;
        Model = KokoroModels.Get(Model).Id;
        Mixes ??= [];
        Mixes.RemoveAll(m => m is null || string.IsNullOrWhiteSpace(m.Name));
        foreach (var m in Mixes) m.Parts ??= [];
        if (Mixes.Count > KokoroVoices.MaxMixes) Mixes.RemoveRange(KokoroVoices.MaxMixes, Mixes.Count - KokoroVoices.MaxMixes);
        if (Draft is not null) Draft.Parts ??= [];
        if (!double.IsFinite(Speed) || Speed <= 0) Speed = 1;
        Speed = Math.Clamp(Speed, 0.5, 2);
        if (!double.IsFinite(Volume)) Volume = 0.8;
        Volume = Math.Clamp(Volume, 0, 1);
        if (string.IsNullOrWhiteSpace(SampleText)) SampleText = DefaultSample;
        if (Voice is null || (!Voice.StartsWith(MixPrefix, StringComparison.Ordinal) && KokoroVoices.Find(Voice) is null)
            || (Voice.StartsWith(MixPrefix, StringComparison.Ordinal) && Mixes.All(m => MixPrefix + m.Name != Voice)))
            Voice = KokoroVoices.DefaultVoice;
        return this;
    }
}

/// <summary>Which voice to speak with.</summary>
public abstract record VoiceChoice
{
    public sealed record Kokoro(KokoroVoice Voice) : VoiceChoice;
    /// <summary>A saved own voice, by name.</summary>
    public sealed record Own(string Name) : VoiceChoice;
    /// <summary>The mix in the editor, as it is now.</summary>
    public sealed record Draft(VoiceMix Recipe) : VoiceChoice;
    /// <summary>A Windows voice; null name is Windows' default.</summary>
    public sealed record Windows(string? Name) : VoiceChoice;
}

public enum VoiceState { Idle, Starting, Speaking }

/// <summary>How a line was spoken: by Kokoro, or by the Windows voice and why.</summary>
public sealed record SpeakOutcome(bool ByKokoro, string? Note);

/// <summary>
/// Speaks: Kokoro when it is downloaded and starts, otherwise the Windows voice. One line at a time; a new line
/// stops the one before. Kokoro works on a background thread and lines already spoken are kept for a quick replay.
/// This is the voice engine only: what is said and when (alerts) is built on top of <see cref="SpeakAsync"/>.
/// </summary>
public sealed class VoiceService : IDisposable
{
    private const string OwnVoicesFile = "voices-own.bin";
    private const int CacheSize = 32;

    private readonly VoiceSettings _settings;
    private readonly IAudioOut _audio;
    private readonly KokoroEngine _kokoro = new();
    private readonly SemaphoreSlim _worker = new(1, 1);
    private readonly LinkedList<(string Key, SpeechAudio Audio)> _cache = new();
    private readonly object _gate = new();
    private CancellationTokenSource? _current;
    private string? _builtSignature;
    private VoiceState _state;

    public VoiceService(VoiceSettings settings, ModelInstaller installer, IAudioOut? audio = null)
    {
        _settings = settings;
        Installer = installer;
        _audio = audio ?? AudioOut.Create();
    }

    public ModelInstaller Installer { get; }

    public VoiceSettings Settings => _settings;

    public KokoroModel Model => KokoroModels.Get(_settings.Model);

    public bool KokoroInstalled => Installer.IsInstalled(Model);

    public VoiceState State
    {
        get => _state;
        private set { if (_state == value) return; _state = value; StateChanged?.Invoke(this, value); }
    }

    /// <summary>Raised on the worker thread; marshal to the UI yourself.</summary>
    public event EventHandler<VoiceState>? StateChanged;

    /// <summary>The voice the settings point at.</summary>
    public VoiceChoice Current()
    {
        if (_settings.Engine == VoiceSettings.WindowsEngineId) return new VoiceChoice.Windows(_settings.WindowsVoice);
        if (_settings.Voice.StartsWith(VoiceSettings.MixPrefix, StringComparison.Ordinal))
            return new VoiceChoice.Own(_settings.Voice[VoiceSettings.MixPrefix.Length..]);
        return new VoiceChoice.Kokoro(KokoroVoices.Find(_settings.Voice) ?? KokoroVoices.Find(KokoroVoices.DefaultVoice)!);
    }

    /// <summary>Starts Kokoro in the background so the first line is quick. Does nothing if it is not downloaded.</summary>
    public Task WarmUpAsync() => Task.Run(async () =>
    {
        if (!KokoroInstalled || _settings.Engine != VoiceSettings.KokoroEngineId) return;
        await _worker.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Resolve(Current()) is { } r) { State = VoiceState.Starting; Prepare(r); }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { /* reported when it is used */ }
        finally { State = VoiceState.Idle; _worker.Release(); }
    });

    /// <summary>Speaks <paramref name="text"/> with <paramref name="choice"/> (the settings' voice when null).</summary>
    public async Task<SpeakOutcome> SpeakAsync(string text, VoiceChoice? choice = null, CancellationToken ct = default)
    {
        text = text.Trim();
        if (text.Length == 0) return new(false, null);
        choice ??= Current();

        CancellationTokenSource mine;
        lock (_gate)
        {
            _current?.Cancel();
            _current = mine = CancellationTokenSource.CreateLinkedTokenSource(ct);
        }
        _audio.Stop();
        var token = mine.Token;
        try
        {
            var (wav, outcome) = await Task.Run(() => Render(text, choice, token), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            State = VoiceState.Speaking;
            await _audio.PlayAsync(wav, token).ConfigureAwait(false);
            return outcome;
        }
        finally
        {
            lock (_gate)
            {
                if (_current == mine) { _current = null; State = VoiceState.Idle; }
            }
            mine.Dispose();
        }
    }

    public void Stop()
    {
        lock (_gate) { _current?.Cancel(); }
        _audio.Stop();
    }

    /// <summary>Downloads the Kokoro model in the settings. Kokoro is started anew afterwards.</summary>
    public async Task InstallAsync(IProgress<InstallProgress>? progress, CancellationToken ct)
    {
        await Installer.InstallAsync(Model, progress, ct).ConfigureAwait(false);
        await ResetAsync().ConfigureAwait(false);
    }

    /// <summary>Removes the Kokoro model in the settings; the Windows voice speaks until it is downloaded again.</summary>
    public async Task RemoveAsync()
    {
        Stop();
        await _worker.WaitAsync().ConfigureAwait(false);
        try
        {
            _kokoro.Dispose();
            _builtSignature = null;
            _lastDraft = null;
            lock (_cache) _cache.Clear();
            Installer.Remove(Model);
        }
        finally { _worker.Release(); }
    }

    /// <summary>Deletes every Kokoro download (both models and half-finished ones); the Windows voice speaks until it is downloaded again.</summary>
    public async Task RemoveAllAsync()
    {
        Stop();
        await _worker.WaitAsync().ConfigureAwait(false);
        try
        {
            _kokoro.Dispose();
            _builtSignature = null;
            _lastDraft = null;
            lock (_cache) _cache.Clear();
            foreach (var model in KokoroModels.All) Installer.Remove(model);
            if (Directory.Exists(Installer.Root)) Directory.Delete(Installer.Root, recursive: true);
        }
        finally { _worker.Release(); }
        Removed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Raised after the download was deleted from somewhere else (System › Storage).</summary>
    public event EventHandler? Removed;

    /// <summary>Forgets the running Kokoro and the kept lines (after a model change).</summary>
    public async Task ResetAsync()
    {
        await _worker.WaitAsync().ConfigureAwait(false);
        try
        {
            _kokoro.Dispose();
            _builtSignature = null;
            lock (_cache) _cache.Clear();
        }
        finally { _worker.Release(); }
    }

    private sealed record KokoroPlan(string Folder, int Slot, VoiceAccent Accent, string Key);

    /// <summary>Where a Kokoro choice is in the voices file; null for the Windows voice or a mix that is gone.</summary>
    private KokoroPlan? Resolve(VoiceChoice choice)
    {
        var folder = Installer.FolderOf(Model);
        switch (choice)
        {
            case VoiceChoice.Kokoro k:
                return new(folder, k.Voice.Slot, k.Voice.Accent, k.Voice.Id);
            case VoiceChoice.Own m:
                var i = _settings.Mixes.FindIndex(x => x.Name == m.Name);
                if (i < 0 || i >= KokoroVoices.MaxMixes || !_settings.Mixes[i].IsUsable) return null;
                return new(folder, KokoroVoices.MixSlots[i], _settings.Mixes[i].Accent, "mix|" + Signature(_settings.Mixes[i]));
            case VoiceChoice.Draft d:
                return d.Recipe.IsUsable ? new(folder, KokoroVoices.DraftSlot, d.Recipe.Accent, "draft|" + Signature(d.Recipe)) : null;
            default:
                return null;
        }
    }

    private (byte[] Wav, SpeakOutcome Outcome) Render(string text, VoiceChoice choice, CancellationToken ct)
    {
        string? note = null;
        if (choice is not VoiceChoice.Windows)
        {
            if (!KokoroInstalled) note = "Kokoro is not downloaded yet, so the Windows voice spoke.";
            else if (Resolve(choice) is not { } plan) note = "That own voice has no voices in it, so the Windows voice spoke.";
            else
            {
                try
                {
                    var audio = RenderKokoro(text, choice, plan, ct);
                    return (Wav.FromSamples(audio, _settings.Volume), new(true, null));
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    note = $"Kokoro could not speak ({ex.Message}), so the Windows voice spoke.";
                }
            }
            if (!WindowsVoice.IsAvailable) throw new InvalidOperationException(note ?? "No voice to speak with.");
        }

        ct.ThrowIfCancellationRequested();
        var name = choice is VoiceChoice.Windows w ? w.Name : _settings.WindowsVoice;
        _worker.Wait(ct);
        try
        {
            State = VoiceState.Starting;
            var wav = WindowsVoice.Synthesize(text, name, _settings.Speed);
            Wav.Scale(wav, _settings.Volume);
            return (wav, new(false, note));
        }
        finally { _worker.Release(); }
    }

    private SpeechAudio RenderKokoro(string text, VoiceChoice choice, KokoroPlan plan, CancellationToken ct)
    {
        var speed = (float)_settings.Speed;
        var key = $"{Model.Id}|{plan.Key}|{speed:0.00}|{text}";
        lock (_cache)
        {
            for (var node = _cache.First; node is not null; node = node.Next)
                if (node.Value.Key == key)
                {
                    _cache.Remove(node);
                    _cache.AddFirst(node);
                    return node.Value.Audio;
                }
        }

        _worker.Wait(ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            State = VoiceState.Starting;
            Prepare(plan, choice is VoiceChoice.Draft d ? d.Recipe : null);
            ct.ThrowIfCancellationRequested();
            var audio = _kokoro.Synthesize(text, plan.Slot, speed);
            lock (_cache)
            {
                _cache.AddFirst((key, audio));
                while (_cache.Count > CacheSize) _cache.RemoveLast();
            }
            return audio;
        }
        finally { _worker.Release(); }
    }

    /// <summary>Writes the own voices into the voices file if they changed, and starts Kokoro for the accent.</summary>
    private void Prepare(KokoroPlan plan, VoiceMix? draft = null)
    {
        var original = Path.Combine(plan.Folder, "voices.bin");
        var voicesFile = original;
        // The last tried draft stays in its slot, so going back to a saved voice does not rewrite the file.
        var draftToUse = draft ?? _lastDraft;
        if (_settings.Mixes.Count > 0 || draftToUse is not null)
        {
            voicesFile = Path.Combine(plan.Folder, OwnVoicesFile);
            var signature = string.Join("\n", _settings.Mixes.Select(Signature)) + "\n#" + (draftToUse is null ? "" : Signature(draftToUse));
            if (signature != _builtSignature || !File.Exists(voicesFile))
            {
                VoiceBank.Build(original, voicesFile, _settings.Mixes, draftToUse);
                _builtSignature = signature;
                _lastDraft = draftToUse?.Clone();
            }
        }
        _kokoro.Ensure(plan.Folder, Model, voicesFile, plan.Accent);
    }

    private VoiceMix? _lastDraft;

    private static string Signature(VoiceMix mix) =>
        string.Join(",", mix.Normalized().OrderBy(p => p.Voice.Slot).Select(p => $"{p.Voice.Id}:{p.Share:0.######}"));

    public void Dispose()
    {
        Stop();
        _kokoro.Dispose();
        _worker.Dispose();
    }
}
