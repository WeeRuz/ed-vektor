namespace EdVektor.Voice;

/// <summary>What a download holds: a Kokoro model (many voices), one Piper voice, or a KittenTTS model (8 voices).</summary>
public enum VoiceKind { Kokoro, Piper, Kitten }

/// <summary>
/// One voice download from sherpa-onnx's releases: a Kokoro model (the sherpa-onnx build of Kokoro v1.0, Apache 2.0)
/// or a Piper voice (<see cref="Kind"/>).
/// </summary>
public sealed record KokoroModel(
    string Id,
    string Title,
    string Description,
    string Url,
    long DownloadBytes,
    string ModelFile)
{
    /// <summary>The download in MB, for the button ("132 MB").</summary>
    public string SizeText => $"{DownloadBytes / 1_000_000.0:0} MB";

    public VoiceKind Kind { get; init; } = VoiceKind.Kokoro;
}

public static class KokoroModels
{
    /// <summary>Where the archives are. EDVEKTOR_VOICE_MIRROR (a folder URL) replaces it, for testing without GitHub.</summary>
    internal static readonly string Releases =
        Environment.GetEnvironmentVariable("EDVEKTOR_VOICE_MIRROR") is { Length: > 0 } mirror
            ? mirror.TrimEnd('/') + "/"
            : "https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/";

    /// <summary>
    /// Kokoro v1.0 with 8-bit weights: a third of the size, but on most home CPUs three to four times slower to speak
    /// (8-bit maths is only quick on CPUs with VNNI), so it is not the default.
    /// </summary>
    public static readonly KokoroModel Standard = new(
        "standard", "Small",
        "Kokoro v1.0 with 8-bit weights. A third of the download, but on most CPUs three to four times slower to start speaking.",
        Releases + "kokoro-int8-multi-lang-v1_0.tar.bz2", 132_353_410, "model.int8.onnx");

    /// <summary>Kokoro v1.0 with full weights: the default, quickest to speak on most CPUs and the cleanest sound.</summary>
    public static readonly KokoroModel HighQuality = new(
        "full", "Fast",
        "Kokoro v1.0 with full weights. Quickest to speak and the cleanest sound; almost three times the download of Small.",
        Releases + "kokoro-multi-lang-v1_0.tar.bz2", 349_886_476, "model.onnx");

    public static IReadOnlyList<KokoroModel> All { get; } = [HighQuality, Standard];

    public static KokoroModel Get(string? id) => All.FirstOrDefault(m => m.Id == id) ?? HighQuality;
}

public enum VoiceAccent { American, British }

/// <summary>One of Kokoro's own voices.</summary>
/// <param name="Id">Kokoro's name for it, "af_heart".</param>
/// <param name="Slot">Its index in voices.bin.</param>
/// <param name="Grade">Kokoro's own rating of the voice, A (best) to F.</param>
public sealed record KokoroVoice(string Id, int Slot, string Name, VoiceAccent Accent, bool Female, string Grade)
{
    public string Description => $"{Accent} {(Female ? "female" : "male")}";
}

/// <summary>
/// Kokoro v1.0's English voices, in voices.bin order, with the ratings from Kokoro's own voice list.
/// The model also has voices for other languages; their slots 45-52 (Mandarin) hold the user's own mixes instead.
/// </summary>
public static class KokoroVoices
{
    /// <summary>Voices in a voices.bin: every voice is 510 x 256 floats (one style per text length).</summary>
    public const int SlotCount = 54;
    public const int StyleFloats = 510 * 256;

    /// <summary>Slots given to own voices (Mandarin in the original file; the app speaks English).</summary>
    public static IReadOnlyList<int> MixSlots { get; } = [45, 46, 47, 48, 49, 50, 51];

    /// <summary>The slot the mix being edited is tried out in.</summary>
    public const int DraftSlot = 52;

    public static int MaxMixes => MixSlots.Count;

    public static IReadOnlyList<KokoroVoice> All { get; } =
    [
        new("af_alloy", 0, "Alloy", VoiceAccent.American, true, "C"),
        new("af_aoede", 1, "Aoede", VoiceAccent.American, true, "C+"),
        new("af_bella", 2, "Bella", VoiceAccent.American, true, "A-"),
        new("af_heart", 3, "Heart", VoiceAccent.American, true, "A"),
        new("af_jessica", 4, "Jessica", VoiceAccent.American, true, "D"),
        new("af_kore", 5, "Kore", VoiceAccent.American, true, "C+"),
        new("af_nicole", 6, "Nicole", VoiceAccent.American, true, "B-"),
        new("af_nova", 7, "Nova", VoiceAccent.American, true, "C"),
        new("af_river", 8, "River", VoiceAccent.American, true, "D"),
        new("af_sarah", 9, "Sarah", VoiceAccent.American, true, "C+"),
        new("af_sky", 10, "Sky", VoiceAccent.American, true, "C-"),
        new("am_adam", 11, "Adam", VoiceAccent.American, false, "F+"),
        new("am_echo", 12, "Echo", VoiceAccent.American, false, "D"),
        new("am_eric", 13, "Eric", VoiceAccent.American, false, "D"),
        new("am_fenrir", 14, "Fenrir", VoiceAccent.American, false, "C+"),
        new("am_liam", 15, "Liam", VoiceAccent.American, false, "D"),
        new("am_michael", 16, "Michael", VoiceAccent.American, false, "C+"),
        new("am_onyx", 17, "Onyx", VoiceAccent.American, false, "D"),
        new("am_puck", 18, "Puck", VoiceAccent.American, false, "C+"),
        new("am_santa", 19, "Santa", VoiceAccent.American, false, "D-"),
        new("bf_alice", 20, "Alice", VoiceAccent.British, true, "D"),
        new("bf_emma", 21, "Emma", VoiceAccent.British, true, "B-"),
        new("bf_isabella", 22, "Isabella", VoiceAccent.British, true, "C"),
        new("bf_lily", 23, "Lily", VoiceAccent.British, true, "D"),
        new("bm_daniel", 24, "Daniel", VoiceAccent.British, false, "D"),
        new("bm_fable", 25, "Fable", VoiceAccent.British, false, "C"),
        new("bm_george", 26, "George", VoiceAccent.British, false, "C"),
        new("bm_lewis", 27, "Lewis", VoiceAccent.British, false, "D+"),
    ];

    public const string DefaultVoice = "af_heart";

    public static KokoroVoice? Find(string? id) => All.FirstOrDefault(v => v.Id == id);

    /// <summary>The voices sorted best first by Kokoro's rating, then by name.</summary>
    public static IEnumerable<KokoroVoice> ByGrade() =>
        All.OrderBy(v => GradeRank(v.Grade)).ThenBy(v => v.Name, StringComparer.Ordinal);

    /// <summary>A, A-, B+, B ... F+, F, F-: smaller is better.</summary>
    public static int GradeRank(string grade)
    {
        if (grade.Length == 0) return 99;
        var rank = (grade[0] - 'A') * 3 + 1;
        if (grade.EndsWith('+')) rank--;
        else if (grade.EndsWith('-')) rank++;
        return rank;
    }
}
