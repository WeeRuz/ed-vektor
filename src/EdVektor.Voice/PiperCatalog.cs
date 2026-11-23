using SherpaOnnx;

namespace EdVektor.Voice;

/// <summary>
/// One Piper voice: a small VITS model (about 65 MB) that speaks several times sooner than Kokoro, so it is the voice
/// for older CPUs (no AVX2) where Kokoro takes seconds. Each voice is its own download. Run through sherpa-onnx, as
/// Kokoro is; none of Piper's own code is used.
/// </summary>
/// <param name="Licence">The licence of the recordings the voice was trained on, from its model card.</param>
public sealed record PiperVoice(string Id, string Name, VoiceAccent Accent, bool Female, string Licence, KokoroModel Download)
{
    public string Description => $"{Accent} {(Female ? "female" : "male")}";
    public string ModelFile => Download.ModelFile;
}

/// <summary>
/// The Piper voices the app offers. Only voices trained from scratch on recordings that are free to use: most other
/// Piper voices are fine-tuned from the "lessac" voice, whose recordings have a licence of their own (Blizzard
/// Challenge 2013), so they wait until that is checked.
/// </summary>
public static class PiperVoices
{
    private static PiperVoice Make(string id, string name, VoiceAccent accent, bool female, string licence, string piperName, long bytes) =>
        new(id, name, accent, female, licence,
            new KokoroModel("piper-" + id, name, $"Piper voice {name}.",
                KokoroModels.Releases + $"vits-piper-{piperName}.tar.bz2", bytes, piperName + ".onnx") { Kind = VoiceKind.Piper });

    public static IReadOnlyList<PiperVoice> All { get; } =
    [
        Make("cori", "Cori", VoiceAccent.British, true, "Public domain (LibriVox recordings)", "en_GB-cori-medium", 67_257_412),
        Make("ljspeech", "Linda", VoiceAccent.American, true, "Public domain (LJ Speech)", "en_US-ljspeech-medium", 67_169_893),
    ];

    public const string DefaultVoice = "cori";

    public static PiperVoice? Find(string? id) => All.FirstOrDefault(v => v.Id == id);
}

/// <summary>
/// A Piper voice through sherpa-onnx. Starting it reads its model (about a second); it is kept until it is let go.
/// Not thread-safe on its own: <see cref="VoiceService"/> calls it from one worker at a time.
/// </summary>
public sealed class PiperEngine : IDisposable
{
    private OfflineTts? _tts;
    private string? _loadedKey;

    public void Ensure(string folder, PiperVoice voice)
    {
        var key = folder + "|" + voice.ModelFile;
        if (_tts is not null && key == _loadedKey) return;
        Dispose();

        var config = new OfflineTtsConfig();
        config.Model.Vits.Model = Path.Combine(folder, voice.ModelFile);
        config.Model.Vits.Tokens = Path.Combine(folder, "tokens.txt");
        config.Model.Vits.DataDir = Path.Combine(folder, "espeak-ng-data");
        // Half the cores, 2 to 4: the game runs beside it.
        config.Model.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 2, 4);
        config.Model.Provider = "cpu";
        config.MaxNumSentences = 1;

        var tts = new OfflineTts(config);
        if (tts.SampleRate <= 0)
        {
            tts.Dispose();
            throw new InvalidOperationException("Piper could not start: the voice files look broken. Remove the voice and download it again.");
        }
        _tts = tts;
        _loadedKey = key;
    }

    public bool IsRunning => _tts is not null;

    public bool IsLoadedFor(string folder, PiperVoice voice) => _tts is not null && _loadedKey == folder + "|" + voice.ModelFile;

    /// <summary>Speaks <paramref name="text"/>. Speed 1 is normal.</summary>
    public SpeechAudio Synthesize(string text, float speed)
    {
        var tts = _tts ?? throw new InvalidOperationException("Piper is not started.");
        var audio = tts.Generate(text, Math.Clamp(speed, 0.5f, 2f), 0);
        try
        {
            if (audio.Handle == IntPtr.Zero || audio.NumSamples <= 0)
                throw new InvalidOperationException("Piper could not read that text.");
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
