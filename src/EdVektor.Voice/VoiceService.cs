namespace EdVektor.Voice;

/// <summary>The voice settings, saved with the app's settings.</summary>
public sealed class VoiceSettings
{
    public const string KittenEngineId = "kitten";
    public const string WindowsEngineId = "windows";
    public const string DefaultSample = "Frame shift drive charging. Jumping to Colonia in five seconds, Commander.";

    /// <summary>
    /// The voice is on: KittenTTS is started in the background when the app starts and kept ready, so a line is spoken
    /// at once. Off: nothing is kept in memory (trying voices in Settings still works).
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>"kitten" (falls back to the Windows voice until it is downloaded) or "windows".</summary>
    public string Engine { get; set; } = KittenEngineId;

    /// <summary>Which KittenTTS download: "nano", "micro" or "mini" (see <see cref="KittenModels"/>).</summary>
    public string Model { get; set; } = KittenModels.Nano.Id;

    /// <summary>The KittenTTS voice ("bella").</summary>
    public string Voice { get; set; } = KittenVoices.DefaultVoice;

    /// <summary>1 is normal, 0.5 to 2.</summary>
    public double Speed { get; set; } = 1.0;

    /// <summary>0 to 1.</summary>
    public double Volume { get; set; } = 0.8;

    /// <summary>The Windows voice; null is Windows' default.</summary>
    public string? WindowsVoice { get; set; }

    /// <summary>The line the voices say when you try them.</summary>
    public string SampleText { get; set; } = DefaultSample;

    /// <summary>Repairs bad or old values (settings from the Kokoro days turn into KittenTTS's defaults).</summary>
    public VoiceSettings Normalize()
    {
        if (Engine is not (KittenEngineId or WindowsEngineId)) Engine = KittenEngineId;
        Model = KittenModels.Get(Model).Id;
        if (KittenVoices.Find(Voice) is null) Voice = KittenVoices.DefaultVoice;
        if (!double.IsFinite(Speed) || Speed <= 0) Speed = 1;
        Speed = Math.Clamp(Speed, 0.5, 4);
        if (!double.IsFinite(Volume)) Volume = 0.8;
        Volume = Math.Clamp(Volume, 0, 1);
        if (string.IsNullOrWhiteSpace(SampleText)) SampleText = DefaultSample;
        return this;
    }
}

/// <summary>Which voice to speak with.</summary>
public abstract record VoiceChoice
{
    public sealed record Kitten(KittenVoice Voice) : VoiceChoice;
    /// <summary>A Windows voice; null name is Windows' default.</summary>
    public sealed record Windows(string? Name) : VoiceChoice;
}

public enum VoiceState
{
    Idle,
    /// <summary>KittenTTS is reading its model (once per run, or after another model is chosen).</summary>
    Loading,
    /// <summary>Working out the sound of a line not spoken before.</summary>
    Thinking,
    Speaking,
}

/// <summary>How a line was spoken: by KittenTTS, or by the Windows voice and why.</summary>
public sealed record SpeakOutcome(bool ByKitten, string? Note)
{
    /// <summary>How long from asking until the sound started.</summary>
    public TimeSpan? FirstSound { get; init; }

    /// <summary>Of <see cref="FirstSound"/>: reading the model first (zero when KittenTTS was ready).</summary>
    public TimeSpan Loading { get; init; }

    /// <summary>Of <see cref="FirstSound"/>: KittenTTS working out the first part.</summary>
    public TimeSpan Thinking { get; init; }

    /// <summary>How long the first part is when spoken (compare with <see cref="Thinking"/>).</summary>
    public TimeSpan FirstPart { get; init; }

    /// <summary>The first part came from memory or the kept phrases, not from KittenTTS.</summary>
    public bool FromMemory { get; init; }
}

/// <summary>
/// Speaks: KittenTTS when it is downloaded and starts, otherwise the Windows voice. One line at a time; a new line
/// stops the one before.
/// <para>
/// While the voice is on, KittenTTS is kept loaded and ready (<see cref="KeepReadyAsync"/>), so a line only waits for
/// its first sentence to be worked out; the rest is worked out while the first is spoken. All voices are in the one
/// model, so trying or choosing another voice costs nothing. Lines are kept in memory for a quick replay, and lines
/// asked to be kept (fixed phrases) are kept on disk.
/// </para>
/// This is the voice engine only: what is said and when (alerts) is built on top of <see cref="SpeakAsync"/>.
/// </summary>
public sealed class VoiceService : IDisposable
{
    private const int CacheSize = 64;
    /// <summary>A short pause between sentences spoken one after another.</summary>
    private const double SentenceGap = 0.12;

    private readonly VoiceSettings _settings;
    private readonly IAudioOut _audio;
    private readonly KittenEngine _engine = new();
    private readonly SemaphoreSlim _worker = new(1, 1);
    private readonly LinkedList<(string Key, SpeechAudio Audio)> _cache = new();
    private readonly object _gate = new();
    private CancellationTokenSource? _current;
    private VoiceState _state;
    private bool _disposed, _warmedUp, _leftoversGone;
    private TimeSpan? _firstSound;

    public VoiceService(VoiceSettings settings, ModelInstaller installer, IAudioOut? audio = null)
    {
        _settings = settings;
        Installer = installer;
        _audio = audio ?? AudioOut.Create();
    }

    public ModelInstaller Installer { get; }

    public VoiceSettings Settings => _settings;

    public KittenModel Model => KittenModels.Get(_settings.Model);

    public bool KittenInstalled => Installer.IsInstalled(Model);

    /// <summary>KittenTTS is loaded and will speak without loading first.</summary>
    public bool IsReady => _engine.IsRunning;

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
    public VoiceChoice Current() =>
        _settings.Engine == VoiceSettings.WindowsEngineId
            ? new VoiceChoice.Windows(_settings.WindowsVoice)
            : new VoiceChoice.Kitten(KittenVoices.Find(_settings.Voice) ?? KittenVoices.Find(KittenVoices.DefaultVoice)!);

    /// <summary>
    /// Makes KittenTTS ready in the background: call at start and after the model or the engine changes. When the
    /// voice is off (or the Windows voice is chosen) it is let go instead.
    /// </summary>
    public Task KeepReadyAsync() => Task.Run(async () =>
    {
        if (_disposed) return;
        if (!_leftoversGone) { _leftoversGone = true; Installer.RemoveLeftovers(); }
        var wanted = _settings.Enabled && _settings.Engine == VoiceSettings.KittenEngineId && KittenInstalled;
        await _worker.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!wanted) { _engine.Dispose(); _warmedUp = false; return; }
            var folder = Installer.FolderOf(Model);
            if (!_engine.IsLoadedFor(folder, Model)) { State = VoiceState.Loading; _warmedUp = false; }
            _engine.Ensure(folder, Model);
            // A first line through the model warms ONNX Runtime up, so the first real line is as quick as the rest.
            if (!_warmedUp) { _engine.Synthesize("Ready.", 0, 1f); _warmedUp = true; }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { /* reported when it is used */ }
        finally { State = VoiceState.Idle; _worker.Release(); }
    });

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
            if (choice is VoiceChoice.Kitten kitten)
            {
                if (!KittenInstalled) note = "KittenTTS is not downloaded yet, so the Windows voice spoke.";
                else
                {
                    try
                    {
                        var timing = new PartTiming();
                        await SpeakKittenAsync(text, kitten.Voice, keep, token, clock, timing).ConfigureAwait(false);
                        return new(true, null)
                        {
                            FirstSound = _firstSound, Loading = timing.Loading, Thinking = timing.Thinking,
                            FirstPart = timing.Length, FromMemory = timing.FromMemory,
                        };
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) when (ex is not OutOfMemoryException and not MidLineException)
                    {
                        note = $"KittenTTS could not speak ({ex.Message}), so the Windows voice spoke.";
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

    /// <summary>The Windows voice, sentence by sentence: the next one is made while this one plays.</summary>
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

    /// <summary>KittenTTS failed after it had started speaking: not a reason to say it all again with the Windows voice.</summary>
    private sealed class MidLineException(Exception inner) : Exception(inner.Message, inner);

    /// <summary>Where the time before the first sound went.</summary>
    private sealed class PartTiming
    {
        public TimeSpan Loading, Thinking, Length;
        public bool FromMemory = true;
    }

    /// <summary>Sentence by sentence: the next one is worked out while this one is spoken.</summary>
    private async Task SpeakKittenAsync(string text, KittenVoice voice, bool keep, CancellationToken ct,
        System.Diagnostics.Stopwatch clock, PartTiming timing)
    {
        var parts = Sentences.Split(text, firstShort: true);
        var next = Task.Run(() => RenderPart(parts[0], voice, keep, ct, timing), ct);
        for (var i = 0; i < parts.Count; i++)
        {
            SpeechAudio audio;
            try { audio = await next.ConfigureAwait(false); }
            catch (Exception ex) when (i > 0 && ex is not OperationCanceledException and not OutOfMemoryException)
            {
                throw new MidLineException(ex);
            }
            if (i == 0) timing.Length = audio.Duration;
            var last = i == parts.Count - 1;
            if (!last)
            {
                var part = parts[i + 1];
                next = Task.Run(() => RenderPart(part, voice, keep, ct, null), ct);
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

    /// <summary>The sound of one sentence: from memory, from disk (kept phrases) or worked out by KittenTTS.</summary>
    private SpeechAudio RenderPart(string text, KittenVoice voice, bool keep, CancellationToken ct, PartTiming? timing)
    {
        var speed = (float)_settings.Speed;
        var model = Model;
        var key = $"{model.Id}|{voice.Id}|{speed:0.00}|{text}";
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
            var folder = Installer.FolderOf(model);
            if (!_engine.IsLoadedFor(folder, model)) State = VoiceState.Loading;
            _engine.Ensure(folder, model);
            var loaded = watch.Elapsed;
            // The next sentence is made while one plays: still "Speaking" then.
            ct.ThrowIfCancellationRequested();
            if (State != VoiceState.Speaking) State = VoiceState.Thinking;
            var audio = _engine.Synthesize(text, voice.Slot, speed);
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

    private void Remember(string key, SpeechAudio audio)
    {
        lock (_cache)
        {
            _cache.AddFirst((key, audio));
            while (_cache.Count > CacheSize) _cache.RemoveLast();
        }
    }

    /// <summary>Downloads the KittenTTS model in the settings, then makes it ready.</summary>
    public async Task InstallAsync(IProgress<InstallProgress>? progress, CancellationToken ct)
    {
        await Installer.InstallAsync(Model, progress, ct).ConfigureAwait(false);
        await ResetAsync().ConfigureAwait(false);
        await KeepReadyAsync().ConfigureAwait(false);
    }

    /// <summary>Removes the KittenTTS model in the settings; the Windows voice speaks until it is downloaded again.</summary>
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

    /// <summary>Deletes every voice download (all models and half-finished ones); the Windows voice speaks until one is downloaded again.</summary>
    public async Task RemoveAllAsync()
    {
        Stop();
        await _worker.WaitAsync().ConfigureAwait(false);
        try
        {
            LetGo();
            foreach (var model in KittenModels.All) Installer.Remove(model);
            if (Directory.Exists(Installer.Root)) Directory.Delete(Installer.Root, recursive: true);
        }
        finally { _worker.Release(); }
        Removed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Raised after the download was deleted from somewhere else (System › Storage).</summary>
    public event EventHandler? Removed;

    /// <summary>Forgets the running KittenTTS and the lines in memory (after a model change).</summary>
    public async Task ResetAsync()
    {
        await _worker.WaitAsync().ConfigureAwait(false);
        try { LetGo(); }
        finally { _worker.Release(); }
    }

    private void LetGo()
    {
        _engine.Dispose();
        _warmedUp = false;
        lock (_cache) _cache.Clear();
    }

    public void Dispose()
    {
        _disposed = true;
        Stop();
        _engine.Dispose();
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
    /// <paramref name="firstShort"/> a long first sentence is split at a comma too: the voice's time grows with the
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
