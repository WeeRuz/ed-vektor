namespace EdVektor.Voice;

/// <summary>One voice in a mix and how much of it (any positive number; the mix is scaled to 100 %).</summary>
public sealed class VoiceMixPart
{
    public string Voice { get; set; } = KittenVoices.DefaultVoice;
    public double Weight { get; set; } = 50;
}

/// <summary>
/// An own voice: KittenTTS voices blended by weight. Every voice is a "style" (a table of numbers the model speaks
/// from); a mix is the weighted average of those tables, so 60 % Bella and 40 % Jasper is a voice in between.
/// </summary>
public sealed class VoiceMix
{
    public string Name { get; set; } = "";
    public List<VoiceMixPart> Parts { get; set; } = [];

    /// <summary>The parts that count (known voice, weight above 0), with weights that add up to 1.</summary>
    public IReadOnlyList<(KittenVoice Voice, double Share)> Normalized()
    {
        var parts = Parts
            .Select(p => (Voice: KittenVoices.Find(p.Voice), p.Weight))
            .Where(p => p.Voice is not null && p.Weight > 0 && double.IsFinite(p.Weight))
            .GroupBy(p => p.Voice!.Id)
            .Select(g => (Voice: g.First().Voice!, Weight: g.Sum(p => p.Weight)))
            .ToList();
        var total = parts.Sum(p => p.Weight);
        return total <= 0 ? [] : parts.Select(p => (p.Voice, p.Weight / total)).ToList();
    }

    public bool IsUsable => Normalized().Count > 0;

    /// <summary>"60% Bella · 40% Jasper".</summary>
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
/// Writes the voices file KittenTTS is started with for own voices: a copy of its voices.bin with the user's mixes in
/// slots 0-6 and the mix being edited in <see cref="KittenVoices.DraftSlot"/>. sherpa-onnx wants exactly as many
/// voices as the model has, so mixes take slots instead of being added.
/// </summary>
public static class VoiceBank
{
    /// <summary>
    /// Blends <paramref name="mix"/> from <paramref name="original"/> (the whole voices.bin as it was downloaded) into
    /// <paramref name="slot"/> of <paramref name="target"/>. Always from the original: the mixes take the slots of the
    /// voices they are made of.
    /// </summary>
    public static void Blend(float[] original, float[] target, VoiceMix mix, int slot)
    {
        var n = KittenVoices.StyleFloats;
        if (original.Length < KittenVoices.SlotCount * n || target.Length < (slot + 1) * n)
            throw new ArgumentException("The voices file is too short.", nameof(original));
        var parts = mix.Normalized();
        if (parts.Count == 0) return;
        var blended = new float[n];
        foreach (var (voice, share) in parts)
        {
            var src = voice.Slot * n;
            var w = (float)share;
            for (var i = 0; i < n; i++) blended[i] += original[src + i] * w;
        }
        Array.Copy(blended, 0, target, slot * n, n);
    }

    /// <summary>
    /// Builds the voices file from <paramref name="originalPath"/> into <paramref name="targetPath"/>: mixes in order,
    /// the draft (if any) in the draft slot. The file is only written when it changes. Returns true if it was written.
    /// </summary>
    public static bool Build(string originalPath, string targetPath, IReadOnlyList<VoiceMix> mixes, VoiceMix? draft)
    {
        var bytes = File.ReadAllBytes(originalPath);
        if (bytes.Length != KittenVoices.SlotCount * KittenVoices.StyleFloats * sizeof(float))
            throw new InvalidDataException($"{Path.GetFileName(originalPath)} is not a KittenTTS v0.8 voices file ({bytes.Length:#,0} bytes).");
        // Built from the original voices every time: a slot that held a deleted mix goes back to its own voice.
        var original = new float[bytes.Length / sizeof(float)];
        Buffer.BlockCopy(bytes, 0, original, 0, bytes.Length);
        var styles = (float[])original.Clone();
        for (var i = 0; i < mixes.Count && i < KittenVoices.MaxMixes; i++) Blend(original, styles, mixes[i], i);
        if (draft is not null) Blend(original, styles, draft, KittenVoices.DraftSlot);
        Buffer.BlockCopy(styles, 0, bytes, 0, bytes.Length);

        if (File.Exists(targetPath) && new FileInfo(targetPath).Length == bytes.Length && File.ReadAllBytes(targetPath).AsSpan().SequenceEqual(bytes))
            return false;
        var tmp = targetPath + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, targetPath, overwrite: true);
        return true;
    }
}
