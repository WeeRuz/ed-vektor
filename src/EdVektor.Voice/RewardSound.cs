namespace EdVektor.Voice;

/// <summary>
/// The accolade sounds, made here as soft bell-like tones so no sound files are needed: a chime (two rising notes)
/// for a record or a milestone, and a fanfare (four rising notes, the last one ringing) for the big moments.
/// </summary>
public static class RewardSound
{
    private const int Rate = 44_100;

    public enum Kind { Chime, Fanfare }

    private static (double Hz, double Start, double Length)[] Notes(Kind kind) => kind switch
    {
        // E6, then A6.
        Kind.Chime => [(1318.5, 0.0, 0.25), (1760.0, 0.09, 0.5)],
        // C6, E6, G6, C7.
        _ => [(1046.5, 0.0, 0.3), (1318.5, 0.1, 0.3), (1568.0, 0.2, 0.35), (2093.0, 0.3, 0.8)],
    };

    /// <summary>The sound as a 16-bit mono WAV in memory, at <paramref name="volume"/> (0 to 1).</summary>
    public static byte[] Wav(Kind kind, double volume)
    {
        var notes = Notes(kind);
        var length = notes.Max(n => n.Start + n.Length) + 0.05;
        var n = (int)(length * Rate);
        var amp = 0.22 * Math.Clamp(volume, 0, 1);
        var samples = new double[n];
        foreach (var (hz, start, len) in notes)
        {
            var from = (int)(start * Rate);
            var count = (int)(len * Rate);
            for (var i = 0; i < count && from + i < n; i++)
            {
                var t = (double)i / Rate;
                var attack = Math.Min(t / 0.006, 1);
                var fade = Math.Exp(-t * 6 / len);
                var w = 2 * Math.PI * hz * t;
                samples[from + i] += attack * fade * (Math.Sin(w) + 0.25 * Math.Sin(2 * w) + 0.08 * Math.Sin(3 * w));
            }
        }
        using var ms = new MemoryStream(44 + n * 2);
        using var bw = new BinaryWriter(ms);
        bw.Write("RIFF"u8);
        bw.Write(36 + n * 2);
        bw.Write("WAVEfmt "u8);
        bw.Write(16);
        bw.Write((short)1);
        bw.Write((short)1);
        bw.Write(Rate);
        bw.Write(Rate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(n * 2);
        foreach (var s in samples) bw.Write((short)Math.Clamp(s * amp * short.MaxValue, short.MinValue, short.MaxValue));
        bw.Flush();
        return ms.ToArray();
    }
}
