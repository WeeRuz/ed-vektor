using SherpaOnnx;

namespace EdVektor.Voice;

/// <summary>Sound as samples: mono floats from -1 to 1.</summary>
public sealed record SpeechAudio(float[] Samples, int SampleRate)
{
    public TimeSpan Duration => TimeSpan.FromSeconds(SampleRate > 0 ? Samples.Length / (double)SampleRate : 0);
}

/// <summary>
/// KittenTTS, through sherpa-onnx. Starting it reads the model (a second or two), so it is started off the UI thread
/// and kept; all eight voices are in the one model, so changing voice costs nothing. Words go through espeak-ng, so
/// system names are said too. Not thread-safe on its own: <see cref="VoiceService"/> calls it from one worker at a time.
/// </summary>
public sealed class KittenEngine : IDisposable
{
    private OfflineTts? _tts;
    private string? _loadedKey;

    /// <summary>
    /// Starts (or restarts) KittenTTS for this model folder if it is not running so. <paramref name="voicesFile"/> is
    /// the voices file to start with (null: the downloaded voices.bin), and <paramref name="voicesVersion"/> tells
    /// two versions of the same file apart (a changed mix): the file is only read when KittenTTS starts.
    /// </summary>
    public void Ensure(string folder, KittenModel model, string? voicesFile = null, string voicesVersion = "")
    {
        voicesFile ??= Path.Combine(folder, "voices.bin");
        var key = Key(folder, model, voicesFile, voicesVersion);
        if (_tts is not null && key == _loadedKey) return;
        Dispose();

        var config = new OfflineTtsConfig();
        config.Model.Kitten.Model = Path.Combine(folder, model.ModelFile);
        config.Model.Kitten.Voices = voicesFile;
        config.Model.Kitten.Tokens = Path.Combine(folder, "tokens.txt");
        config.Model.Kitten.DataDir = Path.Combine(folder, "espeak-ng-data");
        config.Model.NumThreads = VoiceThreads.Count;
        config.Model.Provider = "cpu";
        config.MaxNumSentences = 1;

        var tts = new OfflineTts(config);
        if (tts.SampleRate <= 0 || tts.NumSpeakers < KittenVoices.SlotCount)
        {
            tts.Dispose();
            throw new InvalidOperationException("KittenTTS could not start: the model files look broken. Remove the voice and download it again.");
        }
        _tts = tts;
        _loadedKey = key;
    }

    public bool IsRunning => _tts is not null;

    /// <summary>Running for exactly this (so <see cref="Ensure"/> would not load anything).</summary>
    public bool IsLoadedFor(string folder, KittenModel model, string? voicesFile = null, string voicesVersion = "") =>
        _tts is not null && _loadedKey == Key(folder, model, voicesFile ?? Path.Combine(folder, "voices.bin"), voicesVersion);

    private static string Key(string folder, KittenModel model, string voicesFile, string voicesVersion) =>
        $"{folder}|{model.ModelFile}|{voicesFile}|{voicesVersion}";

    /// <summary>Speaks <paramref name="text"/> with the voice in <paramref name="slot"/>. Speed 1 is normal.</summary>
    public SpeechAudio Synthesize(string text, int slot, float speed)
    {
        var tts = _tts ?? throw new InvalidOperationException("KittenTTS is not started.");
        var audio = tts.Generate(text, Math.Clamp(speed, 0.5f, 4f), slot);
        try
        {
            if (audio.Handle == IntPtr.Zero || audio.NumSamples <= 0)
                throw new InvalidOperationException("KittenTTS could not read that text.");
            return new SpeechAudio(audio.Samples, audio.SampleRate);
        }
        finally
        {
            audio.Dispose();
        }
    }

    public void Dispose()
    {
        _tts?.Dispose();
        _tts = null;
        _loadedKey = null;
    }
}

/// <summary>How many threads KittenTTS works with.</summary>
public static class VoiceThreads
{
    /// <summary>
    /// Half the cores, 2 to 4, so the game keeps the rest; more than 4 hardly helps on a CPU with AVX2. A CPU without
    /// AVX2 (an AMD FX 8350, say) is several times slower per thread and its eight cores share four maths units, so
    /// there all cores up to 8 are used: measured on an FX 8350, a short line went from 2.4 to 2.0 s (Kokoro) and
    /// 0.30 to 0.23 s (Piper) at 4 to 8 threads.
    /// </summary>
    public static int Count { get; } = For(Environment.ProcessorCount, System.Runtime.Intrinsics.X86.Avx2.IsSupported
                                                                        || System.Runtime.Intrinsics.Arm.AdvSimd.IsSupported);

    internal static int For(int cores, bool fastMaths) =>
        fastMaths ? Math.Clamp(cores / 2, 2, 4) : Math.Clamp(cores, 2, 8);
}
