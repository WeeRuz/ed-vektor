namespace EdVektor.Voice;

/// <summary>The voice settings, saved with the app's settings.</summary>
public sealed class VoiceSettings
{
    public const string PiperEngineId = "piper";
    public const string KokoroEngineId = "kokoro";
    public const string WindowsEngineId = "windows";
    public const string MixPrefix = "mix:";
    public const string DefaultSample = "Frame shift drive charging. Jumping to Colonia in five seconds, Commander.";

    /// <summary>
    /// The voice is on: Kokoro is started in the background when the app starts and kept ready, so a line is spoken
    /// at once. Off: nothing is kept in memory (trying voices in Settings still works).
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// "piper" (the default: quick on any CPU), "kokoro" (the richest sound, but slow on older CPUs) or "windows".
    /// Piper and Kokoro fall back to the Windows voice until they are downloaded.
    /// </summary>
    public string Engine { get; set; } = PiperEngineId;

    /// <summary>The Piper voice ("cori", see <see cref="PiperVoices"/>).</summary>
    public string PiperVoice { get; set; } = PiperVoices.DefaultVoice;

    /// <summary>Which Kokoro download: "standard" or "full" (see <see cref="KokoroModels"/>).</summary>
    public string Model { get; set; } = KokoroModels.HighQuality.Id;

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
        if (Engine is not (PiperEngineId or KokoroEngineId or WindowsEngineId)) Engine = PiperEngineId;
        if (PiperVoices.Find(PiperVoice) is null) PiperVoice = PiperVoices.DefaultVoice;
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
    public sealed record Piper(PiperVoice Voice) : VoiceChoice;
    /// <summary>A saved own voice, by name.</summary>
    public sealed record Own(string Name) : VoiceChoice;
    /// <summary>The mix in the editor, as it is now.</summary>
    public sealed record Draft(VoiceMix Recipe) : VoiceChoice;
    /// <summary>A Windows voice; null name is Windows' default.</summary>
    public sealed record Windows(string? Name) : VoiceChoice;
}

public enum VoiceState
{
    Idle,
    /// <summary>Kokoro is reading its model (once per run, or for a voice of the other accent or a new mix).</summary>
    Loading,
    /// <summary>Working out the sound of a line not spoken before.</summary>
    Thinking,
    Speaking,
}

/// <summary>How a line was spoken: by Kokoro, or by the Windows voice and why.</summary>
/// <param name="ByModel">Kokoro or Piper spoke (false: the Windows voice).</param>
public sealed record SpeakOutcome(bool ByModel, string? Note)
{
    /// <summary>How long from asking until the sound started.</summary>
    public TimeSpan? FirstSound { get; init; }

    /// <summary>Of <see cref="FirstSound"/>: reading the model first (zero when Kokoro was ready).</summary>
    public TimeSpan Loading { get; init; }

    /// <summary>Of <see cref="FirstSound"/>: Kokoro working out the first part.</summary>
    public TimeSpan Thinking { get; init; }

    /// <summary>How long the first part is when spoken (compare with <see cref="Thinking"/>).</summary>
    public TimeSpan FirstPart { get; init; }

    /// <summary>The first part came from memory or the kept phrases, not from Kokoro.</summary>
    public bool FromMemory { get; init; }
}

/// <summary>
/// Speaks: Kokoro when it is downloaded and starts, otherwise the Windows voice. One line at a time; a new line stops
/// the one before.
/// <para>
/// While the voice is on, Kokoro is kept loaded and ready for the voice in use (<see cref="KeepReadyAsync"/>), so a
/// line only waits for its first sentence to be worked out; the rest is worked out while the first is spoken. Trying
/// another voice or a mix uses a second Kokoro, so the one in use stays ready. Lines are kept in memory for a quick
/// replay, and lines asked to be kept (fixed phrases) are kept on disk.
/// </para>
/// This is the voice engine only: what is said and when (alerts) is built on top of <see cref="SpeakAsync"/>.
/// </summary>
public sealed class VoiceService : IDisposable
{
    private const string ReadyVoicesFile = "voices-own.bin";
    private const string TryVoicesFile = "voices-try.bin";
    private const int CacheSize = 64;
    /// <summary>The second Kokoro (for trying voices) is let go after this long unused.</summary>
    private static readonly TimeSpan TryIdle = TimeSpan.FromMinutes(2);
    /// <summary>A short pause between sentences spoken one after another.</summary>
    private const double SentenceGap = 0.12;

    private readonly VoiceSettings _settings;
    private readonly IAudioOut _audio;
    private readonly KokoroEngine _ready = new();
    private readonly KokoroEngine _try = new();
    private readonly PiperEngine _piper = new();
    private readonly PiperEngine _piperTry = new();
    private readonly SemaphoreSlim _worker = new(1, 1);
    private readonly LinkedList<(string Key, SpeechAudio Audio)> _cache = new();
    private readonly object _gate = new();
    private readonly Timer _tryReaper;
    private CancellationTokenSource? _current;
    private string? _readySignature, _trySignature;
    private VoiceState _state;
    private bool _disposed;

    public VoiceService(VoiceSettings settings, ModelInstaller installer, IAudioOut? audio = null)
    {
        _settings = settings;
        Installer = installer;
        _audio = audio ?? AudioOut.Create();
        _tryReaper = new Timer(_ => ReleaseTryEngine(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public ModelInstaller Installer { get; }

    public VoiceSettings Settings => _settings;

    public KokoroModel Model => KokoroModels.Get(_settings.Model);

    public bool KokoroInstalled => Installer.IsInstalled(Model);

    public bool PiperInstalled(PiperVoice voice) => Installer.IsInstalled(voice.Download);

    /// <summary>Kokoro is loaded for the voice in use and will speak without loading first.</summary>
    public bool IsReady => _ready.IsRunning;

    /// <summary>Where lines asked to be kept are saved.</summary>
    public string PhraseFolder => Path.Combine(Installer.Root, "phrases");

    public VoiceState State
    {
        get => _state;
        private set { if (_state == value) return; _state = value; StateChanged?.Invoke(this, value); }
    }

    /// <summary>Raised on a worker thread; marshal to the UI yourself.</summary>
    public event EventHandler<VoiceState>? StateChanged;

    /// <summary>The voice the settings point at.</summary>
    public VoiceChoice Current()
    {
        if (_settings.Engine == VoiceSettings.WindowsEngineId) return new VoiceChoice.Windows(_settings.WindowsVoice);
        if (_settings.Engine == VoiceSettings.PiperEngineId)
            return new VoiceChoice.Piper(PiperVoices.Find(_settings.PiperVoice) ?? PiperVoices.Find(PiperVoices.DefaultVoice)!);
        if (_settings.Voice.StartsWith(VoiceSettings.MixPrefix, StringComparison.Ordinal))
            return new VoiceChoice.Own(_settings.Voice[VoiceSettings.MixPrefix.Length..]);
        return new VoiceChoice.Kokoro(KokoroVoices.Find(_settings.Voice) ?? KokoroVoices.Find(KokoroVoices.DefaultVoice)!);
    }

    /// <summary>
    /// Makes Kokoro ready for the voice in use, in the background: call at start and after the voice, the model or the
    /// own voices change. When the voice is off (or the Windows voice is chosen) Kokoro is let go instead.
    /// </summary>
    public Task KeepReadyAsync() => Task.Run(async () =>
    {
        if (_disposed) return;
        var current = Current();
        var wanted = _settings.Enabled && _settings.Engine == VoiceSettings.KokoroEngineId && KokoroInstalled;
        var piper = _settings.Enabled && current is VoiceChoice.Piper p && PiperInstalled(p.Voice) ? p.Voice : null;
        await _worker.WaitAsync().ConfigureAwait(false);
        try
        {
            // Only the engine in use is kept: the other one would only hold memory.
            if (piper is null) { _piper.Dispose(); _piperWarm = null; }
            else
            {
                var folder = Installer.FolderOf(piper.Download);
                if (!_piper.IsLoadedFor(folder, piper)) State = VoiceState.Loading;
                _piper.Ensure(folder, piper);
                if (_piperWarm != piper.Id) { _piper.Synthesize("Ready.", 1f); _piperWarm = piper.Id; }
            }
            if (!wanted) { _ready.Dispose(); _readySignature = null; _warmedUp = false; return; }
            if (Resolve(current) is { } plan)
            {
                PrepareReady(plan);
                // A first line through the model warms ONNX Runtime up, so the first real line is as quick as the rest.
                if (!_warmedUp) { _ready.Synthesize("Ready.", plan.Slot, 1f); _warmedUp = true; }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { /* reported when it is used */ }
        finally { State = VoiceState.Idle; _worker.Release(); }
    });

    private bool _warmedUp;
    private string? _piperWarm;

    /// <summary>Kept for older callers: the same as <see cref="KeepReadyAsync"/>.</summary>
    public Task WarmUpAsync() => KeepReadyAsync();

    /// <summary>
    /// Speaks <paramref name="text"/> with <paramref name="choice"/> (the settings' voice when null). With
    /// <paramref name="keep"/> the sound is saved on disk too, for fixed phrases that should always come at once.
    /// </summary>
    public async Task<SpeakOutcome> SpeakAsync(string text, VoiceChoice? choice = null, CancellationToken ct = default, bool keep = false)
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
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _firstSound = null;
        try
        {
            string? note = null;
            if (choice is VoiceChoice.Piper piperChoice)
            {
                var voice = piperChoice.Voice;
                if (!PiperInstalled(voice)) note = $"The Piper voice {voice.Name} is not downloaded yet, so the Windows voice spoke.";
                else
                {
                    try
                    {
                        var timing = new PartTiming();
                        await SpeakPartsAsync(text, (part, tm) => RenderPiper(part, voice, keep, token, tm), token, clock, timing)
                            .ConfigureAwait(false);
                        return Outcome(timing);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) when (ex is not OutOfMemoryException and not KokoroMidLineException)
                    {
                        note = $"Piper could not speak ({ex.Message}), so the Windows voice spoke.";
                    }
                }
                if (!WindowsVoice.IsAvailable) throw new InvalidOperationException(note ?? "No voice to speak with.");
            }
            else if (choice is not VoiceChoice.Windows)
            {
                if (!KokoroInstalled) note = "Kokoro is not downloaded yet, so the Windows voice spoke.";
                else if (Resolve(choice) is not { } plan) note = "That own voice has no voices in it, so the Windows voice spoke.";
                else
                {
                    try
                    {
                        var timing = new PartTiming();
                        await SpeakPartsAsync(text, (part, tm) => RenderPart(part, choice, plan, keep, token, tm), token, clock, timing)
                            .ConfigureAwait(false);
                        return Outcome(timing);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) when (ex is not OutOfMemoryException and not KokoroMidLineException)
                    {
                        note = $"Kokoro could not speak ({ex.Message}), so the Windows voice spoke.";
                    }
                }
                if (!WindowsVoice.IsAvailable) throw new InvalidOperationException(note ?? "No voice to speak with.");
            }

            var name = choice is VoiceChoice.Windows w ? w.Name : _settings.WindowsVoice;
            var first = await SpeakWindowsAsync(text, name, token, clock).ConfigureAwait(false);
            return new(false, note) { FirstSound = first };
        }
        finally
        {
            lock (_gate)
            {
                if (_current == mine) { _current = null; State = VoiceState.Idle; }
            }
            // A sentence still being worked out in the background is not wanted any more (and must not show "Thinking").
            try { mine.Cancel(); } catch (AggregateException) { }
            mine.Dispose();
        }
    }

    /// <summary>The Windows voice, sentence by sentence like Kokoro: the next one is made while this one plays.</summary>
    private async Task<TimeSpan?> SpeakWindowsAsync(string text, string? name, CancellationToken ct, System.Diagnostics.Stopwatch clock)
    {
        var parts = Sentences.Split(text, firstShort: true);
        Task<byte[]> Render(string part) => Task.Run(async () =>
        {
            await _worker.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                ct.ThrowIfCancellationRequested();
                if (State != VoiceState.Speaking) State = VoiceState.Thinking;
                var bytes = WindowsVoice.Synthesize(part, name, _settings.Speed);
                Wav.Scale(bytes, _settings.Volume);
                return bytes;
            }
            finally { _worker.Release(); }
        }, ct);

        TimeSpan? first = null;
        var next = Render(parts[0]);
        for (var i = 0; i < parts.Count; i++)
        {
            var wav = await next.ConfigureAwait(false);
            if (i + 1 < parts.Count) next = Render(parts[i + 1]);
            ct.ThrowIfCancellationRequested();
            State = VoiceState.Speaking;
            first ??= clock.Elapsed;
            await _audio.PlayAsync(wav, ct).ConfigureAwait(false);
        }
        return first;
    }

    /// <summary>Kokoro failed after it had started speaking: not a reason to say it all again with the Windows voice.</summary>
    private sealed class KokoroMidLineException(Exception inner) : Exception(inner.Message, inner);

    /// <summary>Sentence by sentence: the next one is worked out while this one is spoken.</summary>
    private TimeSpan? _firstSound;

    /// <summary>Where the time before the first sound went.</summary>
    private sealed class PartTiming
    {
        public TimeSpan Loading, Thinking, Length;
        public bool FromMemory = true;
    }

    private SpeakOutcome Outcome(PartTiming timing) => new(true, null)
    {
        FirstSound = _firstSound, Loading = timing.Loading, Thinking = timing.Thinking,
        FirstPart = timing.Length, FromMemory = timing.FromMemory,
    };

    /// <summary>Kokoro or Piper: <paramref name="render"/> makes the sound of one part (timing given for the first).</summary>
    private async Task SpeakPartsAsync(string text, Func<string, PartTiming?, SpeechAudio> render, CancellationToken ct,
        System.Diagnostics.Stopwatch clock, PartTiming timing)
    {
        var parts = Sentences.Split(text, firstShort: true);
        var next = Task.Run(() => render(parts[0], timing), ct);
        for (var i = 0; i < parts.Count; i++)
        {
            SpeechAudio audio;
            try { audio = await next.ConfigureAwait(false); }
            catch (Exception ex) when (i > 0 && ex is not OperationCanceledException and not OutOfMemoryException)
            {
                throw new KokoroMidLineException(ex);
            }
            if (i == 0) timing.Length = audio.Duration;
            var last = i == parts.Count - 1;
            if (!last)
            {
                var part = parts[i + 1];
                next = Task.Run(() => render(part, null), ct);
            }
            ct.ThrowIfCancellationRequested();
            State = VoiceState.Speaking;
            _firstSound ??= clock.Elapsed;
            await _audio.PlayAsync(Wav.FromSamples(audio, _settings.Volume, last ? 0 : SentenceGap), ct).ConfigureAwait(false);
        }
    }

    public void Stop()
    {
        lock (_gate) { _current?.Cancel(); }
        _audio.Stop();
    }

    /// <summary>Downloads the Kokoro model in the settings, then makes it ready.</summary>
    public async Task InstallAsync(IProgress<InstallProgress>? progress, CancellationToken ct)
    {
        await Installer.InstallAsync(Model, progress, ct).ConfigureAwait(false);
        await ResetAsync().ConfigureAwait(false);
        await KeepReadyAsync().ConfigureAwait(false);
    }

    /// <summary>Downloads a Piper voice, then makes the voice in use ready.</summary>
    public async Task InstallPiperAsync(PiperVoice voice, IProgress<InstallProgress>? progress, CancellationToken ct)
    {
        await Installer.InstallAsync(voice.Download, progress, ct).ConfigureAwait(false);
        await KeepReadyAsync().ConfigureAwait(false);
    }

    /// <summary>Removes a Piper voice; the Windows voice speaks in its place until it is downloaded again.</summary>
    public async Task RemovePiperAsync(PiperVoice voice)
    {
        Stop();
        await _worker.WaitAsync().ConfigureAwait(false);
        try
        {
            var folder = Installer.FolderOf(voice.Download);
            if (_piper.IsLoadedFor(folder, voice)) { _piper.Dispose(); _piperWarm = null; }
            if (_piperTry.IsLoadedFor(folder, voice)) _piperTry.Dispose();
            lock (_cache) _cache.Clear();
            Installer.Remove(voice.Download);
        }
        finally { _worker.Release(); }
    }

    /// <summary>Removes the Kokoro model in the settings; the Windows voice speaks until it is downloaded again.</summary>
    public async Task RemoveAsync()
    {
        Stop();
        await _worker.WaitAsync().ConfigureAwait(false);
        try
        {
            LetGo();
            Installer.Remove(Model);
        }
        finally { _worker.Release(); }
    }

    /// <summary>Deletes every voice download (Kokoro, Piper and half-finished ones); the Windows voice speaks until it is downloaded again.</summary>
    public async Task RemoveAllAsync()
    {
        Stop();
        await _worker.WaitAsync().ConfigureAwait(false);
        try
        {
            LetGo();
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
        try { LetGo(); }
        finally { _worker.Release(); }
    }

    private void LetGo()
    {
        _ready.Dispose();
        _try.Dispose();
        _piper.Dispose();
        _piperTry.Dispose();
        _readySignature = _trySignature = null;
        _warmedUp = false;
        _piperWarm = null;
        lock (_cache) _cache.Clear();
    }

    private sealed record KokoroPlan(string Folder, int Slot, VoiceAccent Accent, string Key, VoiceMix? Draft);

    /// <summary>Where a Kokoro choice is in the voices file; null for the Windows voice or a mix that is gone.</summary>
    private KokoroPlan? Resolve(VoiceChoice choice)
    {
        var folder = Installer.FolderOf(Model);
        switch (choice)
        {
            case VoiceChoice.Kokoro k:
                return new(folder, k.Voice.Slot, k.Voice.Accent, k.Voice.Id, null);
            case VoiceChoice.Own m:
                var i = _settings.Mixes.FindIndex(x => x.Name == m.Name);
                if (i < 0 || i >= KokoroVoices.MaxMixes || !_settings.Mixes[i].IsUsable) return null;
                return new(folder, KokoroVoices.MixSlots[i], _settings.Mixes[i].Accent, "mix|" + Signature(_settings.Mixes[i]), null);
            case VoiceChoice.Draft d:
                return d.Recipe.IsUsable
                    ? new(folder, KokoroVoices.DraftSlot, d.Recipe.Accent, "draft|" + Signature(d.Recipe), d.Recipe.Clone())
                    : null;
            default:
                return null;
        }
    }

    /// <summary>The sound of one Kokoro sentence: from memory, from disk (kept phrases) or worked out by Kokoro.</summary>
    private SpeechAudio RenderPart(string text, VoiceChoice choice, KokoroPlan plan, bool keep, CancellationToken ct,
        PartTiming? timing = null)
    {
        var speed = (float)_settings.Speed;
        return RenderCached($"{Model.Id}|{plan.Key}|{speed:0.00}|{text}", keep, ct, timing, () =>
        {
            var engine = EngineFor(plan);
            return () => engine.Synthesize(text, plan.Slot, speed);
        });
    }

    /// <summary>The sound of one Piper sentence.</summary>
    private SpeechAudio RenderPiper(string text, PiperVoice voice, bool keep, CancellationToken ct, PartTiming? timing)
    {
        var speed = (float)_settings.Speed;
        return RenderCached($"piper|{voice.Id}|{speed:0.00}|{text}", keep, ct, timing, () =>
        {
            var engine = PiperFor(voice);
            return () => engine.Synthesize(text, speed);
        });
    }

    /// <summary>
    /// From memory, from disk (kept phrases), or made: <paramref name="load"/> readies the engine (with the worker held)
    /// and gives back what makes the sound.
    /// </summary>
    private SpeechAudio RenderCached(string key, bool keep, CancellationToken ct, PartTiming? timing, Func<Func<SpeechAudio>> load)
    {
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
        var phraseFile = Path.Combine(PhraseFolder, PhraseStore.FileName(key));
        if (PhraseStore.Read(phraseFile) is { } kept) { Remember(key, kept); return kept; }

        _worker.Wait(ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var synthesize = load();
            var loaded = watch.Elapsed;
            // The next sentence is made while one plays: still "Speaking" then.
            ct.ThrowIfCancellationRequested();
            if (State != VoiceState.Speaking) State = VoiceState.Thinking;
            var audio = synthesize();
            if (timing is not null)
            {
                timing.Loading = loaded;
                timing.Thinking = watch.Elapsed - loaded;
                timing.FromMemory = false;
            }
            Remember(key, audio);
            if (keep) PhraseStore.Write(phraseFile, audio);
            return audio;
        }
        finally { _worker.Release(); }
    }

    /// <summary>The Piper for this voice: the ready one when it is the voice in use, otherwise the second one. Worker held.</summary>
    private PiperEngine PiperFor(PiperVoice voice)
    {
        var folder = Installer.FolderOf(voice.Download);
        var engine = _settings.Enabled && Current() is VoiceChoice.Piper p && p.Voice.Id == voice.Id ? _piper : _piperTry;
        if (!engine.IsLoadedFor(folder, voice)) State = VoiceState.Loading;
        engine.Ensure(folder, voice);
        if (engine == _piperTry) _tryReaper.Change(TryIdle, Timeout.InfiniteTimeSpan);
        return engine;
    }

    private void Remember(string key, SpeechAudio audio)
    {
        lock (_cache)
        {
            _cache.AddFirst((key, audio));
            while (_cache.Count > CacheSize) _cache.RemoveLast();
        }
    }

    /// <summary>
    /// The Kokoro for this plan: the ready one when it is the voice in use (or shares its voices file and accent),
    /// otherwise the second one, loaded as needed. Call with the worker held.
    /// </summary>
    private KokoroEngine EngineFor(KokoroPlan plan)
    {
        if (plan.Draft is null && _settings.Enabled && Resolve(Current()) is { } current && current.Accent == plan.Accent)
        {
            if (!_ready.IsRunning || _readySignature != MixesSignature()) State = VoiceState.Loading;
            PrepareReady(plan);
            return _ready;
        }

        // Trying: saved mixes plus the draft, in their own file, so the ready Kokoro is not disturbed.
        var original = Path.Combine(plan.Folder, "voices.bin");
        var voicesFile = original;
        if (_settings.Mixes.Count > 0 || plan.Draft is not null)
        {
            voicesFile = Path.Combine(plan.Folder, TryVoicesFile);
            var signature = MixesSignature() + "#" + (plan.Draft is null ? "" : Signature(plan.Draft));
            if (signature != _trySignature || !File.Exists(voicesFile))
            {
                VoiceBank.Build(original, voicesFile, _settings.Mixes, plan.Draft);
                _trySignature = signature;
            }
        }
        if (!_try.IsLoadedFor(plan.Folder, Model, voicesFile, plan.Accent)) State = VoiceState.Loading;
        _try.Ensure(plan.Folder, Model, voicesFile, plan.Accent);
        _tryReaper.Change(TryIdle, Timeout.InfiniteTimeSpan);
        return _try;
    }

    /// <summary>Loads the ready Kokoro for the voice in use (saved mixes only), if it is not loaded so already.</summary>
    private void PrepareReady(KokoroPlan plan)
    {
        var original = Path.Combine(plan.Folder, "voices.bin");
        var voicesFile = original;
        if (_settings.Mixes.Count > 0)
        {
            voicesFile = Path.Combine(plan.Folder, ReadyVoicesFile);
            var signature = MixesSignature();
            if (signature != _readySignature || !File.Exists(voicesFile))
                VoiceBank.Build(original, voicesFile, _settings.Mixes, null);
            _readySignature = signature;
        }
        else _readySignature = "";
        if (!_ready.IsLoadedFor(plan.Folder, Model, voicesFile, plan.Accent)) State = VoiceState.Loading;
        _ready.Ensure(plan.Folder, Model, voicesFile, plan.Accent);
    }

    private void ReleaseTryEngine()
    {
        if (!_worker.Wait(0)) { _tryReaper.Change(TimeSpan.FromSeconds(30), Timeout.InfiniteTimeSpan); return; }
        try { _try.Dispose(); _piperTry.Dispose(); }
        finally { _worker.Release(); }
    }

    private string MixesSignature() => string.Join("\n", _settings.Mixes.Select(Signature));

    private static string Signature(VoiceMix mix) =>
        string.Join(",", mix.Normalized().OrderBy(p => p.Voice.Slot).Select(p => $"{p.Voice.Id}:{p.Share:0.######}"));

    public void Dispose()
    {
        _disposed = true;
        Stop();
        _tryReaper.Dispose();
        _ready.Dispose();
        _try.Dispose();
        _piper.Dispose();
        _piperTry.Dispose();
        WindowsVoice.Release();
    }
}

/// <summary>Splits a line into sentences, so the first can be spoken while the next is worked out.</summary>
public static class Sentences
{
    private static readonly System.Text.RegularExpressions.Regex Boundary =
        new(@"(?<=[.!?;])\s+(?=\S)", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>A first sentence longer than this is split at its first comma, so the first sound comes sooner.</summary>
    private const int LongFirst = 40;

    /// <summary>
    /// The sentences; very short ones ("Yes.") stay with the next, so a pause is not put after every word. With
    /// <paramref name="firstShort"/> a long first sentence is split at a comma too: Kokoro's time grows with the
    /// length, and only the first part is waited for.
    /// </summary>
    public static IReadOnlyList<string> Split(string text, bool firstShort = false)
    {
        var parts = SplitSentences(text);
        if (firstShort && parts.Count > 0 && parts[0].Length > LongFirst)
        {
            var first = parts[0];
            var comma = first.IndexOf(", ", 12, StringComparison.Ordinal);
            if (comma > 0 && first.Length - comma - 2 >= 12)
                return [first[..(comma + 1)], first[(comma + 2)..], .. parts.Skip(1)];
        }
        return parts;
    }

    private static List<string> SplitSentences(string text)
    {
        var parts = new List<string>();
        var pending = "";
        foreach (var raw in Boundary.Split(text.Trim()))
        {
            var piece = pending.Length > 0 ? pending + " " + raw.Trim() : raw.Trim();
            if (piece.Length == 0) continue;
            if (piece.Length < 12) { pending = piece; continue; }
            parts.Add(piece);
            pending = "";
        }
        if (pending.Length > 0)
        {
            if (parts.Count > 0) parts[^1] += " " + pending;
            else parts.Add(pending);
        }
        return parts.Count > 0 ? parts : [text.Trim()];
    }
}

/// <summary>Kept phrases on disk: the samples of one line, as 32-bit floats after the sample rate.</summary>
internal static class PhraseStore
{
    public static string FileName(string key) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)))[..32] + ".kv";

    public static SpeechAudio? Read(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length < 8 || (bytes.Length - 4) % 4 != 0) return null;
            var rate = BitConverter.ToInt32(bytes, 0);
            var samples = new float[(bytes.Length - 4) / 4];
            Buffer.BlockCopy(bytes, 4, samples, 0, samples.Length * 4);
            return rate > 0 ? new SpeechAudio(samples, rate) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public static void Write(string path, SpeechAudio audio)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var bytes = new byte[4 + audio.Samples.Length * 4];
            BitConverter.GetBytes(audio.SampleRate).CopyTo(bytes, 0);
            Buffer.BlockCopy(audio.Samples, 0, bytes, 4, audio.Samples.Length * 4);
            var tmp = path + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
