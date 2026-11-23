using SherpaOnnx;

namespace EdVektor.Voice;

/// <summary>Sound as samples: mono floats from -1 to 1.</summary>
public sealed record SpeechAudio(float[] Samples, int SampleRate)
{
    public TimeSpan Duration => TimeSpan.FromSeconds(SampleRate > 0 ? Samples.Length / (double)SampleRate : 0);
}

/// <summary>
/// Kokoro, through sherpa-onnx. Starting it reads a 100-300 MB model, so it is started on first use, off the UI
/// thread, and kept. The pronunciation follows the voice's accent (an American or a British lexicon, and espeak-ng for
/// words in neither, such as system names), so a voice of the other accent starts it again (about a second).
/// Not thread-safe on its own: <see cref="VoiceService"/> calls it from one worker at a time.
/// </summary>
public sealed class KokoroEngine : IDisposable
{
    private OfflineTts? _tts;
    private string? _loadedKey;

    /// <summary>Starts (or restarts) Kokoro for this model folder, voices file and accent if it is not running so.</summary>
    public void Ensure(string folder, KokoroModel model, string voicesFile, VoiceAccent accent)
    {
        var key = Key(folder, model, voicesFile, accent);
        if (_tts is not null && key == _loadedKey) return;
        _tts?.Dispose();
        _tts = null;
        _loadedKey = null;

        var config = new OfflineTtsConfig();
        config.Model.Kokoro.Model = Path.Combine(folder, model.ModelFile);
        config.Model.Kokoro.Voices = voicesFile;
        config.Model.Kokoro.Tokens = Path.Combine(folder, "tokens.txt");
        config.Model.Kokoro.DataDir = Path.Combine(folder, "espeak-ng-data");
        var british = accent == VoiceAccent.British && File.Exists(Path.Combine(folder, "lexicon-gb-en.txt"));
        config.Model.Kokoro.Lexicon = Path.Combine(folder, british ? "lexicon-gb-en.txt" : "lexicon-us-en.txt");
        // espeak-ng's names: "en" is British English, "en-us" American.
        config.Model.Kokoro.Lang = british ? "en" : "en-us";
        config.Model.NumThreads = VoiceThreads.Count;
        config.Model.Provider = "cpu";
        config.MaxNumSentences = 1;

        var tts = new OfflineTts(config);
        if (tts.SampleRate <= 0 || tts.NumSpeakers < KokoroVoices.SlotCount)
        {
            tts.Dispose();
            throw new InvalidOperationException("Kokoro could not start: the model files look broken. Remove the voice and download it again.");
        }
        _tts = tts;
        _loadedKey = key;
    }

    public bool IsRunning => _tts is not null;

    /// <summary>Running for exactly this (so <see cref="Ensure"/> would not load anything).</summary>
    public bool IsLoadedFor(string folder, KokoroModel model, string voicesFile, VoiceAccent accent) =>
        _tts is not null && _loadedKey == Key(folder, model, voicesFile, accent);

    private static string Key(string folder, KokoroModel model, string voicesFile, VoiceAccent accent)
    {
        var stamp = File.Exists(voicesFile) ? File.GetLastWriteTimeUtc(voicesFile).Ticks : 0;
        return $"{folder}|{model.ModelFile}|{voicesFile}|{stamp}|{accent}";
    }

    /// <summary>Speaks <paramref name="text"/> with the voice in <paramref name="slot"/>. Speed 1 is normal.</summary>
    public SpeechAudio Synthesize(string text, int slot, float speed)
    {
        var tts = _tts ?? throw new InvalidOperationException("Kokoro is not started.");
        var audio = tts.Generate(text, Math.Clamp(speed, 0.5f, 2f), slot);
        try
        {
            if (audio.Handle == IntPtr.Zero || audio.NumSamples <= 0)
                throw new InvalidOperationException("Kokoro could not read that text.");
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

/// <summary>How many threads Kokoro and Piper work with.</summary>
public static class VoiceThreads
{
    /// <summary>
    /// Half the cores, 2 to 4, so the game keeps the rest; more than 4 hardly helps on a CPU with AVX2. A CPU without
    /// AVX2 (an AMD FX 8350, say) is several times slower per thread and its eight cores share four maths units, so
    /// there all cores up to 8 are used: measured on an FX 8350, Piper went from 0.30 to 0.23 s and Kokoro from 2.4 to
    /// 2.0 s for a short line.
    /// </summary>
    public static int Count { get; } = For(Environment.ProcessorCount, System.Runtime.Intrinsics.X86.Avx2.IsSupported
                                                                        || System.Runtime.Intrinsics.Arm.AdvSimd.IsSupported);

    internal static int For(int cores, bool fastMaths) =>
        fastMaths ? Math.Clamp(cores / 2, 2, 4) : Math.Clamp(cores, 2, 8);
}
