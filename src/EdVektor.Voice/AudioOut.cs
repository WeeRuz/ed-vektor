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
    public static IAudioOut Create() => OperatingSystem.IsWindows() ? new WaveOutAudioOut() : new CommandAudioOut();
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

/// <summary>
/// Windows: the whole sound handed to the sound card at once (waveOut), so it plays smoothly even while KittenTTS
/// keeps every core busy working out the next sentence. PlaySound feeds the card bit by bit from a thread in this
/// app, which can be starved then, and the sound hitched. The end is also known exactly, so the next sentence follows
/// without being cut off or waited for. Falls back to PlaySound if the sound card cannot be opened this way.
/// </summary>
internal sealed class WaveOutAudioOut : IAudioOut
{
    private const uint WaveMapper = 0xFFFFFFFF, CallbackNull = 0, WhdrDone = 0x1;
    private static readonly int FlagsOffset = (int)Marshal.OffsetOf<WaveHeader>(nameof(WaveHeader.Flags));
    private static readonly int HeaderSize = Marshal.SizeOf<WaveHeader>();

    private readonly object _gate = new();
    private readonly WinMmAudioOut _fallback = new();
    private IntPtr _device;
    private WaveFormat _format;
    private int _generation;

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    internal struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint SamplesPerSec, AvgBytesPerSec;
        public ushort BlockAlign, BitsPerSample, Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public IntPtr Data;
        public uint BufferLength, BytesRecorded;
        public IntPtr User;
        public uint Flags, Loops;
        public IntPtr Next, Reserved;
    }

    [DllImport("winmm.dll")] private static extern int waveOutOpen(out IntPtr device, uint id, ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr device);
    [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutReset(IntPtr device);

    public async Task PlayAsync(byte[] wav, CancellationToken ct)
    {
        if (!TryParse(wav, out var format, out var offset, out var length))
        {
            await _fallback.PlayAsync(wav, ct).ConfigureAwait(false);
            return;
        }

        IntPtr device, header, data;
        int mine;
        lock (_gate)
        {
            mine = ++_generation;
            if (_device != IntPtr.Zero) waveOutReset(_device); // the sound before ends now (its own call tidies up)
            if (!Open(format)) device = IntPtr.Zero;
            else device = _device;
        }
        if (device == IntPtr.Zero)
        {
            await _fallback.PlayAsync(wav, ct).ConfigureAwait(false); // no waveOut here: PlaySound instead
            return;
        }
        lock (_gate)
        {
            if (mine != _generation) return; // stopped or replaced already
            data = Marshal.AllocHGlobal(length);
            Marshal.Copy(wav, offset, data, length);
            header = Marshal.AllocHGlobal(HeaderSize);
            Marshal.StructureToPtr(new WaveHeader { Data = data, BufferLength = (uint)length }, header, false);
            if (waveOutPrepareHeader(device, header, HeaderSize) != 0 || waveOutWrite(device, header, HeaderSize) != 0)
            {
                waveOutUnprepareHeader(device, header, HeaderSize);
                Marshal.FreeHGlobal(header);
                Marshal.FreeHGlobal(data);
                throw new InvalidOperationException("Windows could not play the sound.");
            }
        }

        try
        {
            while ((Marshal.ReadInt32(header, FlagsOffset) & WhdrDone) == 0)
                await Task.Delay(10, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            lock (_gate) if (mine == _generation) waveOutReset(device);
            throw;
        }
        finally
        {
            lock (_gate)
            {
                // Still playing only if the wait was cut short in an odd way: stop it before its memory goes.
                if ((Marshal.ReadInt32(header, FlagsOffset) & WhdrDone) == 0) waveOutReset(device);
                waveOutUnprepareHeader(device, header, HeaderSize);
            }
            Marshal.FreeHGlobal(header);
            Marshal.FreeHGlobal(data);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _generation++;
            if (_device != IntPtr.Zero) waveOutReset(_device);
        }
        _fallback.Stop();
    }

    /// <summary>The sound card, kept open between sounds (opening it again costs time), reopened for another format.</summary>
    private bool Open(WaveFormat format)
    {
        if (_device != IntPtr.Zero && _format.Equals(format)) return true;
        if (_device != IntPtr.Zero)
        {
            waveOutReset(_device);
            waveOutClose(_device);
            _device = IntPtr.Zero;
        }
        if (waveOutOpen(out var device, WaveMapper, ref format, IntPtr.Zero, IntPtr.Zero, CallbackNull) != 0) return false;
        _device = device;
        _format = format;
        return true;
    }

    /// <summary>The PCM format and where the samples are, from a WAV file in memory.</summary>
    internal static bool TryParse(byte[] wav, out WaveFormat format, out int offset, out int length)
    {
        format = default;
        offset = length = 0;
        if (wav.Length < 44 || wav[0] != 'R' || wav[1] != 'I' || wav[2] != 'F' || wav[3] != 'F') return false;
        var haveFormat = false;
        var i = 12;
        while (i + 8 <= wav.Length)
        {
            var size = BitConverter.ToInt32(wav, i + 4);
            if (size < 0) return false;
            var body = i + 8;
            if (wav[i] == 'f' && wav[i + 1] == 'm' && wav[i + 2] == 't' && size >= 16 && body + 16 <= wav.Length)
            {
                format = new WaveFormat
                {
                    Tag = BitConverter.ToUInt16(wav, body),
                    Channels = BitConverter.ToUInt16(wav, body + 2),
                    SamplesPerSec = BitConverter.ToUInt32(wav, body + 4),
                    AvgBytesPerSec = BitConverter.ToUInt32(wav, body + 8),
                    BlockAlign = BitConverter.ToUInt16(wav, body + 12),
                    BitsPerSample = BitConverter.ToUInt16(wav, body + 14),
                };
                haveFormat = format.Tag == 1; // plain PCM only
            }
            else if (wav[i] == 'd' && wav[i + 1] == 'a' && wav[i + 2] == 't' && wav[i + 3] == 'a')
            {
                offset = body;
                length = Math.Min(size, wav.Length - body);
                if (format.BlockAlign > 0) length -= length % format.BlockAlign;
                return haveFormat && length > 0;
            }
            i = body + size + (size & 1);
        }
        return false;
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
