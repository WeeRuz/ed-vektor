using System.Runtime.Versioning;
using System.Speech.Synthesis;

namespace EdVektor.Voice;

/// <summary>
/// The voices Windows comes with (SAPI). They need no download, so they speak until KittenTTS is downloaded,
/// and whenever KittenTTS cannot start. Elsewhere than Windows there are none.
/// </summary>
public static class WindowsVoice
{
    public static bool IsAvailable => OperatingSystem.IsWindows();

    /// <summary>Names of the installed voices ("Microsoft Zira Desktop"), English first.</summary>
    public static IReadOnlyList<string> Installed()
    {
        if (!OperatingSystem.IsWindows()) return [];
        try { return InstalledOnWindows(); }
        catch (Exception ex) when (ex is PlatformNotSupportedException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return [];
        }
    }

    [SupportedOSPlatform("windows")]
    private static IReadOnlyList<string> InstalledOnWindows()
    {
        using var synth = new SpeechSynthesizer();
        return synth.GetInstalledVoices()
            .Where(v => v.Enabled)
            .Select(v => v.VoiceInfo)
            .OrderByDescending(v => v.Culture.TwoLetterISOLanguageName == "en")
            .ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
            .Select(v => v.Name)
            .ToList();
    }

    /// <summary>
    /// Speaks into a WAV in memory. <paramref name="voice"/> null: Windows' default voice.
    /// <paramref name="speed"/> 1 is normal (0.5 to 4; Windows itself goes no faster than about 3).
    /// </summary>
    public static byte[] Synthesize(string text, string? voice, double speed)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("The Windows voice is only on Windows.");
        return SynthesizeOnWindows(text, voice, speed);
    }

    private static readonly object Gate = new();
    private static SpeechSynthesizer? _synth;
    private static string? _synthVoice;

    /// <summary>
    /// One synthesizer, kept: making a new one and choosing its voice costs most of a second with some voices
    /// (Aria), which is most of the wait before the Windows voice speaks.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static byte[] SynthesizeOnWindows(string text, string? voice, double speed)
    {
        lock (Gate)
        {
            var synth = _synth ??= new SpeechSynthesizer();
            if (_synthVoice != voice)
            {
                if (!string.IsNullOrEmpty(voice))
                {
                    try { synth.SelectVoice(voice); }
                    catch (ArgumentException) { } // uninstalled since: the default voice speaks
                }
                _synthVoice = voice;
            }
            // SAPI's rate runs from -10 to 10; about 10 steps per doubling.
            synth.Rate = (int)Math.Clamp(Math.Round(Math.Log(Math.Clamp(speed, 0.5, 4)) / Math.Log(3) * 10), -10, 10); // SAPI: 10 is about 3x
            using var ms = new MemoryStream();
            try
            {
                synth.SetOutputToWaveStream(ms);
                synth.Speak(text);
            }
            catch
            {
                // Start over with a new one next time rather than keep a broken one.
                synth.Dispose();
                _synth = null;
                _synthVoice = null;
                throw;
            }
            finally { _synth?.SetOutputToNull(); }
            return ms.ToArray();
        }
    }

    /// <summary>Lets the kept synthesizer go (when the app closes).</summary>
    public static void Release()
    {
        if (!OperatingSystem.IsWindows()) return;
        lock (Gate)
        {
            _synth?.Dispose();
            _synth = null;
            _synthVoice = null;
        }
    }
}
