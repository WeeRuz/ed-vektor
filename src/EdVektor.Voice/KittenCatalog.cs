namespace EdVektor.Voice;

/// <summary>One KittenTTS model that can be downloaded: sherpa-onnx's build of KittenTTS v0.8 (Apache 2.0).</summary>
public sealed record KittenModel(
    string Id,
    string Title,
    string Description,
    string Url,
    long DownloadBytes,
    string ModelFile)
{
    /// <summary>The download in MB, for the button ("64 MB").</summary>
    public string SizeText => $"{DownloadBytes / 1_000_000.0:0} MB";
}

public static class KittenModels
{
    /// <summary>Where the archives are. EDVEKTOR_VOICE_MIRROR (a folder URL) replaces it, for testing without GitHub.</summary>
    internal static readonly string Releases =
        Environment.GetEnvironmentVariable("EDVEKTOR_VOICE_MIRROR") is { Length: > 0 } mirror
            ? mirror.TrimEnd('/') + "/"
            : "https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/";

    /// <summary>
    /// The smallest model, and by far the quickest (measured: 0.21 s for a short line on a 4-core cloud machine, against
    /// 0.75 s for Micro and 1.2 s for Mini), so it is the default.
    /// </summary>
    public static readonly KittenModel Nano = new(
        "nano", "Nano",
        "KittenTTS Nano: the quickest to start speaking, also on older CPUs.",
        Releases + "kitten-nano-en-v0_8-fp32.tar.bz2", 63_815_222, "model.fp32.onnx");

    public static readonly KittenModel Micro = new(
        "micro", "Micro",
        "KittenTTS Micro: a little fuller sound, but about three times slower to start speaking than Nano.",
        Releases + "kitten-micro-en-v0_8.tar.bz2", 44_423_643, "model.onnx");

    public static readonly KittenModel Mini = new(
        "mini", "Mini",
        "KittenTTS Mini: the fullest sound, but about six times slower to start speaking than Nano.",
        Releases + "kitten-mini-en-v0_8.tar.bz2", 67_547_594, "model.onnx");

    public static IReadOnlyList<KittenModel> All { get; } = [Nano, Micro, Mini];

    public static KittenModel Get(string? id) => All.FirstOrDefault(m => m.Id == id) ?? Nano;
}

/// <summary>One of KittenTTS's voices.</summary>
/// <param name="Id">The voice's name in lower case ("bella").</param>
/// <param name="Slot">Its speaker number in the model.</param>
/// <param name="Original">KittenTTS's own name for it ("expr-voice-2-f").</param>
public sealed record KittenVoice(string Id, int Slot, string Name, bool Female, string Original)
{
    public string Description => Female ? "female" : "male";
}

/// <summary>KittenTTS v0.8's eight voices (American English), in speaker order, with the names KittenTTS gives them.</summary>
public static class KittenVoices
{
    public const int SlotCount = 8;

    /// <summary>Floats in one voice's style table in voices.bin (400 rows of 256).</summary>
    public const int StyleFloats = 400 * 256;

    /// <summary>
    /// Own voices (mixes) live in a copy of voices.bin: sherpa-onnx wants exactly eight voices, so a mix takes a slot.
    /// Slots 0-6 hold the saved mixes, slot 7 the mix being edited.
    /// </summary>
    public const int MaxMixes = 7;
    public const int DraftSlot = 7;

    public static IReadOnlyList<KittenVoice> All { get; } =
    [
        new("jasper", 0, "Jasper", false, "expr-voice-2-m"),
        new("bella", 1, "Bella", true, "expr-voice-2-f"),
        new("bruno", 2, "Bruno", false, "expr-voice-3-m"),
        new("luna", 3, "Luna", true, "expr-voice-3-f"),
        new("hugo", 4, "Hugo", false, "expr-voice-4-m"),
        new("rosie", 5, "Rosie", true, "expr-voice-4-f"),
        new("leo", 6, "Leo", false, "expr-voice-5-m"),
        new("kiki", 7, "Kiki", true, "expr-voice-5-f"),
    ];

    public const string DefaultVoice = "bella";

    public static KittenVoice? Find(string? id) => All.FirstOrDefault(v => v.Id == id);
}
