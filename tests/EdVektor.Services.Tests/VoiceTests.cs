using System.Formats.Tar;
using System.Net;
using System.Net.Http.Headers;
using EdVektor.Voice;
using ICSharpCode.SharpZipLib.BZip2;

namespace EdVektor.Services.Tests;

public class VoiceSettingsTests
{
    [Fact]
    public void Normalize_repairs_bad_values()
    {
        var s = new VoiceSettings
        {
            Engine = "nonsense", Model = "nope", Voice = "nobody", Speed = double.NaN, Volume = 7, SampleText = " ",
        }.Normalize();
        Assert.Equal(VoiceSettings.KittenEngineId, s.Engine);
        Assert.Equal(KittenModels.Nano.Id, s.Model);
        Assert.Equal(KittenVoices.DefaultVoice, s.Voice);
        Assert.Equal(1, s.Speed);
        Assert.Equal(1, s.Volume);
        Assert.Equal(VoiceSettings.DefaultSample, s.SampleText);
    }

    [Fact]
    public void Settings_from_the_kokoro_days_become_kittentts_defaults()
    {
        const string old = """
            {"Enabled":true,"Engine":"kokoro","Model":"full","Voice":"mix:Ship","Speed":1.1,"Volume":0.6,
             "WindowsVoice":"Microsoft Aria (Natural)","Mixes":[{"Name":"Ship","Parts":[{"Voice":"af_heart","Weight":60}]}],
             "Draft":null,"SampleText":"Hello"}
            """;
        var s = System.Text.Json.JsonSerializer.Deserialize<VoiceSettings>(old)!.Normalize();
        Assert.Equal(VoiceSettings.KittenEngineId, s.Engine);
        Assert.Equal(KittenModels.Nano.Id, s.Model);
        Assert.Equal(KittenVoices.DefaultVoice, s.Voice);
        Assert.Equal(1.1, s.Speed);
        Assert.Equal("Microsoft Aria (Natural)", s.WindowsVoice);
        Assert.Equal("Hello", s.SampleText);
    }

    [Fact]
    public void Settings_survive_a_round_trip_through_json()
    {
        var s = new VoiceSettings
        {
            Engine = VoiceSettings.WindowsEngineId, Model = KittenModels.Mini.Id, Voice = "hugo", Speed = 1.25, Volume = 0.5,
            WindowsVoice = "Microsoft Zira Desktop", SampleText = "Hello",
        };
        var back = System.Text.Json.JsonSerializer.Deserialize<VoiceSettings>(System.Text.Json.JsonSerializer.Serialize(s))!.Normalize();
        Assert.Equal(s.Engine, back.Engine);
        Assert.Equal(s.Model, back.Model);
        Assert.Equal(s.Voice, back.Voice);
        Assert.Equal(1.25, back.Speed);
        Assert.Equal(0.5, back.Volume);
        Assert.Equal(s.WindowsVoice, back.WindowsVoice);
        Assert.Equal("Hello", back.SampleText);
    }

    [Fact]
    public void Eight_voices_four_of_each_in_speaker_order()
    {
        Assert.Equal(Enumerable.Range(0, KittenVoices.SlotCount), KittenVoices.All.Select(v => v.Slot));
        Assert.Equal(4, KittenVoices.All.Count(v => v.Female));
        Assert.NotNull(KittenVoices.Find(KittenVoices.DefaultVoice));
        Assert.Equal(KittenVoices.All.Count, KittenVoices.All.Select(v => v.Id).Distinct().Count());
    }
}

public class VoiceServiceTests
{
    private sealed class RecordingAudio : IAudioOut
    {
        public int Played;
        public Task PlayAsync(byte[] wav, CancellationToken ct) { Played++; return Task.CompletedTask; }
        public void Stop() { }
    }

    [Fact]
    public async Task Without_kittentts_and_without_windows_nothing_can_speak()
    {
        if (OperatingSystem.IsWindows()) return; // there the Windows voice speaks instead
        using var dir = new TempDir();
        var audio = new RecordingAudio();
        using var voice = new VoiceService(new VoiceSettings(), new ModelInstaller(dir.Path, new HttpClient()), audio);
        Assert.False(voice.KittenInstalled);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => voice.SpeakAsync("Hello"));
        Assert.Contains("not downloaded", ex.Message);
        Assert.Equal(0, audio.Played);
    }

    [Fact]
    public void The_current_voice_follows_the_settings()
    {
        using var dir = new TempDir();
        var settings = new VoiceSettings { Voice = "hugo" };
        using var voice = new VoiceService(settings, new ModelInstaller(dir.Path, new HttpClient()), new RecordingAudio());
        Assert.Equal("hugo", Assert.IsType<VoiceChoice.Kitten>(voice.Current()).Voice.Id);
        settings.Engine = VoiceSettings.WindowsEngineId;
        settings.WindowsVoice = "Zira";
        Assert.Equal("Zira", Assert.IsType<VoiceChoice.Windows>(voice.Current()).Name);
    }
}

public class WavTests
{
    [Fact]
    public void Samples_become_a_16_bit_mono_wav()
    {
        var audio = new SpeechAudio([0f, 0.5f, -1f, 2f], 24000);
        var wav = Wav.FromSamples(audio, 1);
        Assert.Equal(44 + 8, wav.Length);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal(24000, BitConverter.ToInt32(wav, 24));
        Assert.Equal((short)16384, BitConverter.ToInt16(wav, 46));
        Assert.Equal((short)-32767, BitConverter.ToInt16(wav, 48));
        Assert.Equal(short.MaxValue, BitConverter.ToInt16(wav, 50)); // clipped
        Assert.Equal(4 / 24000.0, Wav.Duration(wav).TotalSeconds, 6);
    }

    [Fact]
    public void Volume_scales_the_samples()
    {
        var wav = Wav.FromSamples(new SpeechAudio([0.5f], 24000), 1);
        Wav.Scale(wav, 0.5);
        Assert.Equal((short)8192, BitConverter.ToInt16(wav, 44));
    }
}

public class ModelInstallerTests
{
    /// <summary>A small archive shaped like sherpa-onnx's: one top folder, the model files and some to leave out.</summary>
    private static byte[] Archive()
    {
        using var ms = new MemoryStream();
        using (var bz = new BZip2OutputStream(ms) { IsStreamOwner = false })
        using (var tar = new TarWriter(bz, TarEntryFormat.Pax, leaveOpen: true))
        {
            void Add(string name, string text)
            {
                var entry = new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)) };
                tar.WriteEntry(entry);
            }
            Add("kitten-nano-en-v0_8-fp32/model.fp32.onnx", "model");
            Add("kitten-nano-en-v0_8-fp32/voices.bin", "voices");
            Add("kitten-nano-en-v0_8-fp32/tokens.txt", "tokens");
            Add("kitten-nano-en-v0_8-fp32/LICENSE", "apache");
            Add("kitten-nano-en-v0_8-fp32/other.onnx", "no");
            Add("kitten-nano-en-v0_8-fp32/espeak-ng-data/en_dict", "en");
            Add("kitten-nano-en-v0_8-fp32/espeak-ng-data/lang/gmw/en-US", "en-us");
            Add("kitten-nano-en-v0_8-fp32/../../escape.txt", "no");
        }
        return ms.ToArray();
    }

    /// <summary>Serves the archive, honours Range, and can break off after some bytes.</summary>
    private sealed class FileServer(byte[] file) : HttpMessageHandler
    {
        public int? BreakAfter;
        public List<long?> RangesAsked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var from = request.Headers.Range?.Ranges.First().From ?? 0;
            RangesAsked.Add(request.Headers.Range?.Ranges.First().From);
            var body = file.AsSpan((int)from).ToArray();
            if (BreakAfter is { } cut && body.Length > cut) { body = body[..cut]; BreakAfter = null; }
            var response = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(body),
            };
            if (from > 0) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, file.Length - 1, file.Length);
            return Task.FromResult(response);
        }
    }

    private static KittenModel Model(byte[] archive) =>
        KittenModels.Nano with { Url = "https://example.invalid/kitten.tar.bz2", DownloadBytes = archive.Length };

    [Fact]
    public async Task Installs_only_the_parts_it_needs_and_nothing_outside_its_folder()
    {
        using var dir = new TempDir();
        var archive = Archive();
        var model = Model(archive);
        var installer = new ModelInstaller(Path.Combine(dir.Path, "voice"), new HttpClient(new FileServer(archive)));
        var seen = new List<InstallProgress>();
        await installer.InstallAsync(model, new SyncProgress<InstallProgress>(seen.Add), default);

        Assert.True(installer.IsInstalled(model));
        var folder = installer.FolderOf(model);
        Assert.Equal("model", File.ReadAllText(Path.Combine(folder, "model.fp32.onnx")));
        Assert.True(File.Exists(Path.Combine(folder, "voices.bin")));
        Assert.True(File.Exists(Path.Combine(folder, "LICENSE")));
        Assert.True(File.Exists(Path.Combine(folder, "espeak-ng-data", "lang", "gmw", "en-US")));
        Assert.False(File.Exists(Path.Combine(folder, "other.onnx")));
        Assert.False(File.Exists(Path.Combine(dir.Path, "escape.txt")));
        Assert.False(File.Exists(Path.Combine(dir.Path, "voice", "nano.tar.bz2.part")));
        Assert.Equal(InstallPhase.Done, seen[^1].Phase);
        Assert.Contains(seen, p => p.Phase == InstallPhase.Downloading);
        Assert.True(installer.SizeOnDisk(model) > 0);

        installer.Remove(model);
        Assert.False(installer.IsInstalled(model));
        Assert.Equal(0, installer.SizeOnDisk(model));
    }

    [Fact]
    public async Task A_broken_off_download_goes_on_where_it_stopped()
    {
        using var dir = new TempDir();
        var archive = Archive();
        var model = Model(archive);
        var server = new FileServer(archive) { BreakAfter = archive.Length / 2 };
        var installer = new ModelInstaller(Path.Combine(dir.Path, "voice"), new HttpClient(server));

        await Assert.ThrowsAsync<IOException>(() => installer.InstallAsync(model, null, default));
        Assert.False(installer.IsInstalled(model));
        await installer.InstallAsync(model, null, default);

        Assert.True(installer.IsInstalled(model));
        Assert.Equal([null, archive.Length / 2], server.RangesAsked);
    }

    [Fact]
    public async Task A_cancelled_download_leaves_nothing_installed()
    {
        using var dir = new TempDir();
        var archive = Archive();
        var installer = new ModelInstaller(Path.Combine(dir.Path, "voice"), new HttpClient(new FileServer(archive)));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => installer.InstallAsync(Model(archive), null, cts.Token));
        Assert.False(installer.IsInstalled(Model(archive)));
    }

    [Fact]
    public void Progress_runs_from_download_to_unpacking()
    {
        Assert.Equal(0.45, new InstallProgress(InstallPhase.Downloading, 50, 100, 10).Fraction, 9);
        Assert.Equal(0.95, new InstallProgress(InstallPhase.Unpacking, 50, 100, 0).Fraction, 9);
        Assert.Equal(1, new InstallProgress(InstallPhase.Done, 0, 0, 0).Fraction);
        Assert.Equal(TimeSpan.FromSeconds(5), new InstallProgress(InstallPhase.Downloading, 50, 100, 10).Remaining);
    }

    [Fact]
    public void The_catalog_points_at_sherpa_onnx_kittentts_v0_8()
    {
        Assert.All(KittenModels.All, m =>
        {
            Assert.StartsWith("https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/kitten-", m.Url);
            Assert.Contains("v0_8", m.Url);
        });
        Assert.Equal("64 MB", KittenModels.Nano.SizeText);
        Assert.Same(KittenModels.Nano, KittenModels.Get("full"));
        Assert.Same(KittenModels.Nano, KittenModels.All[0]);
    }

    [Fact]
    public void Kokoro_left_behind_by_an_older_version_is_deleted()
    {
        using var dir = new TempDir();
        var root = Path.Combine(dir.Path, "voice");
        var installer = new ModelInstaller(root, new HttpClient());
        Directory.CreateDirectory(Path.Combine(root, "full", "espeak-ng-data"));
        File.WriteAllText(Path.Combine(root, "full", "model.onnx"), "x");
        File.WriteAllText(Path.Combine(root, "standard.tar.bz2.part"), "half");
        Directory.CreateDirectory(Path.Combine(root, "nano"));
        Directory.CreateDirectory(Path.Combine(root, "phrases"));
        installer.RemoveLeftovers();
        Assert.False(Directory.Exists(Path.Combine(root, "full")));
        Assert.False(File.Exists(Path.Combine(root, "standard.tar.bz2.part")));
        Assert.True(Directory.Exists(Path.Combine(root, "nano")));
        Assert.True(Directory.Exists(Path.Combine(root, "phrases")));
    }

    /// <summary>IProgress that reports on the calling thread (Progress&lt;T&gt; posts, which a test would race).</summary>
    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}

internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "edvektor-voice-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch (IOException) { }
    }
}

public class StorageRemovalTests
{
    [Fact]
    public async Task Clearing_the_lookup_cache_deletes_its_file()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "system-lookups.json");
        File.WriteAllText(file, """{"Edsm":{},"Spansh":{}}""");
        await using var lookup = new EdVektor.Services.Systems.SystemLookup(new HttpClient(), new TestReporter(), new TestReporter(),
            cacheFile: file, autoStart: false);
        var changed = 0;
        lookup.Changed += () => changed++;
        lookup.ClearCache();
        Assert.False(File.Exists(file));
        Assert.Equal(1, changed);
    }

    [Fact]
    public async Task Removing_all_voice_downloads_empties_the_voice_folder()
    {
        using var dir = new TempDir();
        var root = Path.Combine(dir.Path, "voice");
        var installer = new ModelInstaller(root, new HttpClient());
        Directory.CreateDirectory(installer.FolderOf(KittenModels.Nano));
        File.WriteAllText(Path.Combine(installer.FolderOf(KittenModels.Nano), ".installed"), "x");
        File.WriteAllText(Path.Combine(root, "mini.tar.bz2.part"), "half");
        using var voice = new VoiceService(new VoiceSettings(), installer, new NullAudio());
        var removed = false;
        voice.Removed += (_, _) => removed = true;
        Assert.True(voice.KittenInstalled);
        await voice.RemoveAllAsync();
        Assert.False(voice.KittenInstalled);
        Assert.False(Directory.Exists(root));
        Assert.True(removed);
    }

    private sealed class NullAudio : IAudioOut
    {
        public Task PlayAsync(byte[] wav, CancellationToken ct) => Task.CompletedTask;
        public void Stop() { }
    }
}

public class SentenceTests
{
    [Fact]
    public void A_wav_is_handed_to_the_sound_card_whole()
    {
        var audio = new SpeechAudio(new float[2400], 24000);
        var wav = Wav.FromSamples(audio, 1, silenceAfter: 0.1);
        Assert.True(WaveOutAudioOut.TryParse(wav, out var format, out var offset, out var length));
        Assert.Equal(24000u, format.SamplesPerSec);
        Assert.Equal((ushort)1, format.Channels);
        Assert.Equal((ushort)16, format.BitsPerSample);
        Assert.Equal(44, offset);
        Assert.Equal((2400 + 2400) * 2, length);
        Assert.False(WaveOutAudioOut.TryParse(new byte[10], out _, out _, out _));
    }

    [Fact]
    public void Older_cpus_without_avx2_use_all_their_cores()
    {
        Assert.Equal(4, VoiceThreads.For(16, fastMaths: true));
        Assert.Equal(2, VoiceThreads.For(4, fastMaths: true));
        Assert.Equal(2, VoiceThreads.For(1, fastMaths: true));
        Assert.Equal(8, VoiceThreads.For(8, fastMaths: false));
        Assert.Equal(8, VoiceThreads.For(16, fastMaths: false));
        Assert.Equal(4, VoiceThreads.For(4, fastMaths: false));
    }

    [Fact]
    public void A_line_is_split_into_sentences()
    {
        Assert.Equal(
            ["Jumped to Colonia.", "Three bodies worth mapping, one with bio!", "Fuel is at forty percent?"],
            Sentences.Split("Jumped to Colonia. Three bodies worth mapping, one with bio!  Fuel is at forty percent?"));
    }

    [Fact]
    public void Short_bits_stay_with_their_neighbour()
    {
        Assert.Equal(["Yes. Fuel scoop is now engaged."], Sentences.Split("Yes. Fuel scoop is now engaged."));
        Assert.Equal(["Fuel scoop is now engaged. Done."], Sentences.Split("Fuel scoop is now engaged. Done."));
        Assert.Equal(["Hi."], Sentences.Split("Hi."));
    }

    [Fact]
    public void Decimals_and_names_are_not_cut()
    {
        Assert.Equal(["Distance 4.5 light years to Sol A."], Sentences.Split("Distance 4.5 light years to Sol A."));
    }

    [Fact]
    public void A_long_first_sentence_is_split_at_a_comma_so_it_starts_sooner()
    {
        Assert.Equal(
            ["Three bodies worth mapping in this system,", "one of them with bio signals.", "Fuel is at forty percent."],
            Sentences.Split("Three bodies worth mapping in this system, one of them with bio signals. Fuel is at forty percent.", firstShort: true));
        // Only when asked, only the first sentence, and not when a piece would be tiny.
        Assert.Single(Sentences.Split("Three bodies worth mapping in this system, one of them with bio signals.", firstShort: false));
        Assert.Single(Sentences.Split("Three bodies worth mapping in this system and beyond, sure.", firstShort: true));
        Assert.Equal(["Frame shift drive charging.", "Jumping to Colonia in five seconds, Commander."],
            Sentences.Split(VoiceSettings.DefaultSample, firstShort: true));
    }

    [Fact]
    public void Nano_is_the_default_because_it_speaks_soonest()
    {
        Assert.Equal(KittenModels.Nano.Id, new VoiceSettings().Model);
        Assert.Equal(VoiceSettings.KittenEngineId, new VoiceSettings().Engine);
    }
}

public class PhraseStoreTests
{
    [Fact]
    public void A_kept_phrase_reads_back_the_same()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "phrases", PhraseStore.FileName("nano|bella|1.00|Hello"));
        PhraseStore.Write(file, new SpeechAudio([0.1f, -0.2f, 0.3f], 24000));
        var back = PhraseStore.Read(file)!;
        Assert.Equal(24000, back.SampleRate);
        Assert.Equal([0.1f, -0.2f, 0.3f], back.Samples);
        Assert.NotEqual(PhraseStore.FileName("a"), PhraseStore.FileName("b"));
        Assert.Null(PhraseStore.Read(Path.Combine(dir.Path, "missing.kv")));
    }

    [Fact]
    public void The_voice_is_on_by_default_and_the_switch_is_saved()
    {
        Assert.True(new VoiceSettings().Enabled);
        var back = System.Text.Json.JsonSerializer.Deserialize<VoiceSettings>(
            System.Text.Json.JsonSerializer.Serialize(new VoiceSettings { Enabled = false }))!;
        Assert.False(back.Enabled);
    }

    [Fact]
    public void A_wav_can_end_with_a_pause()
    {
        var wav = Wav.FromSamples(new SpeechAudio(new float[24000], 24000), 1, silenceAfter: 0.5);
        Assert.Equal(1.5, Wav.Duration(wav).TotalSeconds, 6);
    }
}
