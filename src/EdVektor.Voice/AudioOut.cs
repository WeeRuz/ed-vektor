using System.Diagnostics;
using System.Runtime.InteropServices;

namespace EdVektor.Voice;

/// <summary>WAV in memory: 16-bit mono PCM.</summary>
public static class Wav
{
    /// <summary>The samples as a WAV file, at <paramref name="volume"/> (0 to 1), with <paramref name="silenceAfter"/> seconds of quiet at the end.</summary>
    public static byte[] FromSamples(SpeechAudio audio, double volume, double silenceAfter = 0)
    {
        var gain = (float)Math.Clamp(volume, 0, 1);
        var n = audio.Samples.Length + (int)Math.Round(Math.Max(0, silenceAfter) * audio.SampleRate);
        var bytes = new byte[44 + n * 2];
        using var w = new BinaryWriter(new MemoryStream(bytes));
        w.Write("RIFF"u8);
        w.Write(36 + n * 2);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1); // PCM
        w.Write((short)1); // mono
        w.Write(audio.SampleRate);
        w.Write(audio.SampleRate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(n * 2);
        foreach (var s in audio.Samples)
            w.Write((short)Math.Clamp(MathF.Round(s * gain * 32767f), -32768, 32767));
        return bytes;
    }

    /// <summary>Scales the 16-bit samples of a PCM WAV in place (for the Windows voice, which has its own volume too).</summary>
    public static void Scale(byte[] wav, double volume)
    {
        var gain = Math.Clamp(volume, 0, 1);
        if (gain >= 0.999) return;
        var data = DataOffset(wav);
        if (data < 0) return;
        for (var i = data; i + 1 < wav.Length; i += 2)
        {
            var s = (short)(wav[i] | (wav[i + 1] << 8));
            var v = (short)Math.Round(s * gain);
            wav[i] = (byte)v;
            wav[i + 1] = (byte)(v >> 8);
        }
    }

    /// <summary>Playing time of a PCM WAV.</summary>
    public static TimeSpan Duration(byte[] wav)
    {
        if (wav.Length < 44) return TimeSpan.Zero;
        var byteRate = BitConverter.ToInt32(wav, 28);
        var data = DataOffset(wav);
        return byteRate > 0 && data > 0 ? TimeSpan.FromSeconds((wav.Length - data) / (double)byteRate) : TimeSpan.Zero;
    }

    private static int DataOffset(byte[] wav)
    {
        var i = 12;
        while (i + 8 <= wav.Length)
        {
            var size = BitConverter.ToInt32(wav, i + 4);
            if (wav[i] == 'd' && wav[i + 1] == 'a' && wav[i + 2] == 't' && wav[i + 3] == 'a') return i + 8;
            i += 8 + Math.Max(size, 0) + (size & 1);
        }
        return -1;
    }
}

/// <summary>Plays one sound at a time; a new one stops the one before.</summary>
public interface IAudioOut
{
    /// <summary>Plays the WAV and returns when it has played or was stopped.</summary>
    Task PlayAsync(byte[] wav, CancellationToken ct);
    void Stop();
}

public static class AudioOut
{
    public static IAudioOut Create() => OperatingSystem.IsWindows() ? new WinMmAudioOut() : new CommandAudioOut();
}

/// <summary>Windows: PlaySound from memory (winmm), nothing to install.</summary>
internal sealed class WinMmAudioOut : IAudioOut
{
    private const uint SND_ASYNC = 0x0001, SND_NODEFAULT = 0x0002, SND_MEMORY = 0x0004, SND_PURGE = 0x0040;
    private readonly object _gate = new();
    private GCHandle _pinned;
    private int _generation;

    [DllImport("winmm.dll", SetLastError = true)]
    private static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);

    public async Task PlayAsync(byte[] wav, CancellationToken ct)
    {
        int mine;
        lock (_gate)
        {
            PlaySound(IntPtr.Zero, IntPtr.Zero, SND_PURGE);
            if (_pinned.IsAllocated) _pinned.Free();
            // PlaySound reads the memory while it plays: keep it where it is until the next sound or Stop.
            _pinned = GCHandle.Alloc(wav, GCHandleType.Pinned);
            mine = ++_generation;
            if (!PlaySound(_pinned.AddrOfPinnedObject(), IntPtr.Zero, SND_MEMORY | SND_ASYNC | SND_NODEFAULT))
                throw new InvalidOperationException("Windows could not play the sound.");
        }
        try { await Task.Delay(Wav.Duration(wav) + TimeSpan.FromMilliseconds(80), ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { lock (_gate) if (mine == _generation) Stop(); throw; }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _generation++;
            PlaySound(IntPtr.Zero, IntPtr.Zero, SND_PURGE);
            if (_pinned.IsAllocated) _pinned.Free();
        }
    }
}

/// <summary>Linux and macOS (for development): a temporary file played with paplay, aplay or afplay.</summary>
internal sealed class CommandAudioOut : IAudioOut
{
    private Process? _process;

    public async Task PlayAsync(byte[] wav, CancellationToken ct)
    {
        Stop();
        var player = new[] { "paplay", "aplay", "afplay" }.FirstOrDefault(OnPath)
                     ?? throw new InvalidOperationException("No sound player found (paplay, aplay or afplay).");
        var file = Path.Combine(Path.GetTempPath(), $"edvektor-voice-{Environment.ProcessId}.wav");
        await File.WriteAllBytesAsync(file, wav, ct).ConfigureAwait(false);
        var p = Process.Start(new ProcessStartInfo(player, [file]) { UseShellExecute = false, RedirectStandardError = true })!;
        _process = p;
        try { await p.WaitForExitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { Stop(); throw; }
    }

    public void Stop()
    {
        try { if (_process is { HasExited: false } p) p.Kill(); } catch (InvalidOperationException) { }
        _process = null;
    }

    private static bool OnPath(string exe) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Any(dir => dir.Length > 0 && File.Exists(Path.Combine(dir, exe)));
}
