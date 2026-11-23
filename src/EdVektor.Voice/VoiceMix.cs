namespace EdVektor.Voice;

/// <summary>One voice in a mix and how much of it (any positive number; the mix is scaled to 100 %).</summary>
public sealed class VoiceMixPart
{
    public string Voice { get; set; } = KokoroVoices.DefaultVoice;
    public double Weight { get; set; } = 50;
}

/// <summary>
/// An own voice: Kokoro voices blended by weight. Every Kokoro voice is a "style" (a table of numbers the model
/// speaks from); a mix is the weighted average of those tables, so 60 % Heart and 40 % George is a voice in between.
/// </summary>
public sealed class VoiceMix
{
    public string Name { get; set; } = "";
    public List<VoiceMixPart> Parts { get; set; } = [];

    /// <summary>The accent (and so the pronunciation) of the mix: that of its heaviest voice.</summary>
    public VoiceAccent Accent =>
        Parts.Where(p => p.Weight > 0 && KokoroVoices.Find(p.Voice) is not null)
             .OrderByDescending(p => p.Weight)
             .Select(p => KokoroVoices.Find(p.Voice)!.Accent)
             .FirstOrDefault();

    /// <summary>The parts that count (known voice, weight above 0), with weights that add up to 1.</summary>
    public IReadOnlyList<(KokoroVoice Voice, double Share)> Normalized()
    {
        var parts = Parts
            .Select(p => (Voice: KokoroVoices.Find(p.Voice), p.Weight))
            .Where(p => p.Voice is not null && p.Weight > 0 && double.IsFinite(p.Weight))
            .GroupBy(p => p.Voice!.Id)
            .Select(g => (Voice: g.First().Voice!, Weight: g.Sum(p => p.Weight)))
            .ToList();
        var total = parts.Sum(p => p.Weight);
        return total <= 0 ? [] : parts.Select(p => (p.Voice, p.Weight / total)).ToList();
    }

    public bool IsUsable => Normalized().Count > 0;

    /// <summary>"60% Heart · 40% George".</summary>
    public string Recipe => string.Join(" · ", Normalized().OrderByDescending(p => p.Share)
        .Select(p => $"{Math.Round(p.Share * 100):0}% {p.Voice.Name}"));

    public VoiceMix Clone() => new()
    {
        Name = Name,
        Parts = Parts.Select(p => new VoiceMixPart { Voice = p.Voice, Weight = p.Weight }).ToList(),
    };

    /// <summary>Same voices and weights (the name does not count).</summary>
    public bool SameSound(VoiceMix other)
    {
        var a = Normalized();
        var b = other.Normalized();
        return a.Count == b.Count && a.All(p => b.Any(q => q.Voice.Id == p.Voice.Id && Math.Abs(q.Share - p.Share) < 1e-9));
    }
}

/// <summary>
/// Writes the voices file Kokoro is started with: its own voices.bin, with the user's mixes in the slots that held
/// the Mandarin voices (<see cref="KokoroVoices.MixSlots"/>) and the mix being edited in <see cref="KokoroVoices.DraftSlot"/>.
/// sherpa-onnx wants exactly as many voices as the model has, so mixes take slots instead of being added.
/// </summary>
public static class VoiceBank
{
    /// <summary>Blends <paramref name="mix"/> from <paramref name="styles"/> (the whole voices.bin) into <paramref name="slot"/>.</summary>
    public static void Blend(float[] styles, VoiceMix mix, int slot)
    {
        var n = KokoroVoices.StyleFloats;
        if (styles.Length < (slot + 1) * n) throw new ArgumentException("The voices file is too short.", nameof(styles));
        var parts = mix.Normalized();
        if (parts.Count == 0) return;
        var target = new float[n];
        foreach (var (voice, share) in parts)
        {
            var src = voice.Slot * n;
            var w = (float)share;
            for (var i = 0; i < n; i++) target[i] += styles[src + i] * w;
        }
        Array.Copy(target, 0, styles, slot * n, n);
    }

    /// <summary>
    /// Builds the voices file from <paramref name="originalPath"/> into <paramref name="targetPath"/>: mixes in order,
    /// the draft (if any) in the draft slot. The file is only written when it changes. Returns true if it was written.
    /// </summary>
    public static bool Build(string originalPath, string targetPath, IReadOnlyList<VoiceMix> mixes, VoiceMix? draft)
    {
        var bytes = File.ReadAllBytes(originalPath);
        if (bytes.Length != KokoroVoices.SlotCount * KokoroVoices.StyleFloats * sizeof(float))
            throw new InvalidDataException($"{Path.GetFileName(originalPath)} is not a Kokoro v1.0 voices file ({bytes.Length:#,0} bytes).");
        var styles = new float[bytes.Length / sizeof(float)];
        Buffer.BlockCopy(bytes, 0, styles, 0, bytes.Length);
        for (var i = 0; i < mixes.Count && i < KokoroVoices.MixSlots.Count; i++) Blend(styles, mixes[i], KokoroVoices.MixSlots[i]);
        if (draft is not null) Blend(styles, draft, KokoroVoices.DraftSlot);
        Buffer.BlockCopy(styles, 0, bytes, 0, bytes.Length);

        if (File.Exists(targetPath) && new FileInfo(targetPath).Length == bytes.Length && File.ReadAllBytes(targetPath).AsSpan().SequenceEqual(bytes))
            return false;
        var tmp = targetPath + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, targetPath, overwrite: true);
        return true;
    }
}
