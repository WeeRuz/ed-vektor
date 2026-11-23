using System.Formats.Tar;
using System.Net;
using System.Net.Http.Headers;
using EdVektor.Voice;
using ICSharpCode.SharpZipLib.BZip2;

namespace EdVektor.Services.Tests;

public class VoiceMixTests
{
    private static VoiceMix Mix(params (string Voice, double Weight)[] parts) =>
        new() { Name = "Test", Parts = parts.Select(p => new VoiceMixPart { Voice = p.Voice, Weight = p.Weight }).ToList() };

    [Fact]
    public void Shares_add_up_to_one_and_unknown_or_zero_voices_are_left_out()
    {
        var mix = Mix(("af_heart", 30), ("bm_george", 10), ("nobody", 50), ("af_bella", 0));
        var parts = mix.Normalized();
        Assert.Equal(2, parts.Count);
        Assert.Equal(0.75, parts.Single(p => p.Voice.Id == "af_heart").Share, 9);
        Assert.Equal(0.25, parts.Single(p => p.Voice.Id == "bm_george").Share, 9);
        Assert.Equal("75% Heart · 25% George", mix.Recipe);
    }

    [Fact]
    public void The_same_voice_twice_counts_once_with_both_weights()
    {
        var parts = Mix(("af_heart", 10), ("af_heart", 10), ("bm_george", 20)).Normalized();
        Assert.Equal(0.5, parts.Single(p => p.Voice.Id == "af_heart").Share, 9);
    }

    [Fact]
    public void The_heaviest_voice_decides_the_accent()
    {
        Assert.Equal(VoiceAccent.British, Mix(("af_heart", 40), ("bm_george", 60)).Accent);
        Assert.Equal(VoiceAccent.American, Mix(("af_heart", 60), ("bm_george", 40)).Accent);
    }

    [Fact]
    public void A_mix_with_nothing_in_it_is_not_usable()
    {
        Assert.False(Mix().IsUsable);
        Assert.False(Mix(("af_heart", 0)).IsUsable);
        Assert.True(Mix(("af_heart", 1)).IsUsable);
    }

    [Fact]
    public void Same_sound_ignores_name_and_scale()
    {
        var a = Mix(("af_heart", 60), ("bm_george", 40));
        var b = Mix(("bm_george", 2), ("af_heart", 3));
        b.Name = "Other";
        Assert.True(a.SameSound(b));
        Assert.False(a.SameSound(Mix(("af_heart", 50), ("bm_george", 50))));
    }

    [Fact]
    public void Grades_sort_best_first()
    {
        Assert.True(KokoroVoices.GradeRank("A") < KokoroVoices.GradeRank("A-"));
        Assert.True(KokoroVoices.GradeRank("A-") < KokoroVoices.GradeRank("B-"));
        Assert.True(KokoroVoices.GradeRank("C+") < KokoroVoices.GradeRank("C"));
        Assert.True(KokoroVoices.GradeRank("D-") < KokoroVoices.GradeRank("F+"));
        Assert.Equal("af_heart", KokoroVoices.ByGrade().First().Id);
    }

    [Fact]
    public void The_voice_list_matches_the_slots_of_kokoro_v1()
    {
        Assert.Equal(28, KokoroVoices.All.Count);
        Assert.Equal(Enumerable.Range(0, 28), KokoroVoices.All.Select(v => v.Slot));
        Assert.Equal(3, KokoroVoices.Find("af_heart")!.Slot);
        Assert.Equal(26, KokoroVoices.Find("bm_george")!.Slot);
        // Own voices go where the Mandarin voices were, never on an English one.
        Assert.All(KokoroVoices.MixSlots.Append(KokoroVoices.DraftSlot), s => Assert.InRange(s, 45, 52));
        Assert.Equal(KokoroVoices.MixSlots.Count, KokoroVoices.MixSlots.Distinct().Count());
        Assert.DoesNotContain(KokoroVoices.DraftSlot, KokoroVoices.MixSlots);
    }
}

public class VoiceBankTests
{
    private static float[] Styles()
    {
        var n = KokoroVoices.StyleFloats;
        var styles = new float[KokoroVoices.SlotCount * n];
        // Every voice is a constant, its slot number, so a blend is easy to check.
        for (var slot = 0; slot < KokoroVoices.SlotCount; slot++) Array.Fill(styles, slot, slot * n, n);
        return styles;
    }

    [Fact]
    public void A_blend_is_the_weighted_average_of_the_voices()
    {
        var styles = Styles();
        var mix = new VoiceMix { Parts = [new() { Voice = "af_heart", Weight = 60 }, new() { Voice = "bm_george", Weight = 40 }] };
        VoiceBank.Blend(styles, mix, 45);
        var n = KokoroVoices.StyleFloats;
        Assert.Equal(3 * 0.6f + 26 * 0.4f, styles[45 * n], 4);
        Assert.Equal(3 * 0.6f + 26 * 0.4f, styles[46 * n - 1], 4);
        Assert.Equal(46f, styles[46 * n]); // the next slot is untouched
        Assert.Equal(3f, styles[3 * n]);   // and so are the voices it came from
    }

    [Fact]
    public void Build_puts_mixes_in_their_slots_and_writes_only_on_change()
    {
        using var dir = new TempDir();
        var original = Path.Combine(dir.Path, "voices.bin");
        var styles = Styles();
        var bytes = new byte[styles.Length * 4];
        Buffer.BlockCopy(styles, 0, bytes, 0, bytes.Length);
        File.WriteAllBytes(original, bytes);
        var target = Path.Combine(dir.Path, "voices-own.bin");

        var mixes = new List<VoiceMix>
        {
            new() { Name = "A", Parts = [new() { Voice = "af_alloy", Weight = 1 }] },            // slot 0
            new() { Name = "B", Parts = [new() { Voice = "af_bella", Weight = 1 }, new() { Voice = "af_heart", Weight = 1 }] },
        };
        var draft = new VoiceMix { Parts = [new() { Voice = "bm_lewis", Weight = 1 }] };
        Assert.True(VoiceBank.Build(original, target, mixes, draft));
        Assert.False(VoiceBank.Build(original, target, mixes, draft));

        var built = File.ReadAllBytes(target);
        Assert.Equal(bytes.Length, built.Length);
        float At(int slot) => BitConverter.ToSingle(built, slot * KokoroVoices.StyleFloats * 4);
        Assert.Equal(0f, At(KokoroVoices.MixSlots[0]));
        Assert.Equal(2.5f, At(KokoroVoices.MixSlots[1]), 4);
        Assert.Equal(27f, At(KokoroVoices.DraftSlot));
        Assert.Equal(47f, At(KokoroVoices.MixSlots[2])); // no third mix: the slot keeps its voice
        Assert.Equal(3f, At(3));

        mixes[0].Parts[0].Voice = "af_aoede";
        Assert.True(VoiceBank.Build(original, target, mixes, draft));
        Assert.Equal(1f, BitConverter.ToSingle(File.ReadAllBytes(target), KokoroVoices.MixSlots[0] * KokoroVoices.StyleFloats * 4));
    }

    [Fact]
    public void Build_refuses_a_file_of_the_wrong_size()
    {
        using var dir = new TempDir();
        var original = Path.Combine(dir.Path, "voices.bin");
        File.WriteAllBytes(original, new byte[1000]);
        Assert.Throws<InvalidDataException>(() => VoiceBank.Build(original, Path.Combine(dir.Path, "out.bin"), [], null));
    }
}

public class VoiceSettingsTests
{
    [Fact]
    public void Normalize_repairs_bad_values()
    {
        var s = new VoiceSettings
        {
            Engine = "nonsense", Model = "nope", Voice = "mix:Gone", Speed = double.NaN, Volume = 7,
            SampleText = " ", Mixes = null!,
        }.Normalize();
        Assert.Equal(VoiceSettings.PiperEngineId, s.Engine);
        Assert.Equal(KokoroModels.HighQuality.Id, s.Model);
        Assert.Equal(KokoroVoices.DefaultVoice, s.Voice);
        Assert.Equal(1, s.Speed);
        Assert.Equal(1, s.Volume);
        Assert.Equal(VoiceSettings.DefaultSample, s.SampleText);
        Assert.Empty(s.Mixes);
    }

    [Fact]
    public void Normalize_keeps_an_own_voice_that_exists()
    {
        var s = new VoiceSettings { Voice = "mix:Ship", Mixes = [new() { Name = "Ship", Parts = [new() { Voice = "af_heart" }] }] }.Normalize();
        Assert.Equal("mix:Ship", s.Voice);
    }

    [Fact]
    public void Settings_survive_a_round_trip_through_json()
    {
        var s = new VoiceSettings
        {
            Engine = VoiceSettings.WindowsEngineId, Model = KokoroModels.HighQuality.Id, Voice = "bm_george", Speed = 1.25, Volume = 0.5,
            WindowsVoice = "Microsoft Zira Desktop", SampleText = "Hello",
            Mixes = [new() { Name = "Ship", Parts = [new() { Voice = "af_heart", Weight = 70 }, new() { Voice = "am_puck", Weight = 30 }] }],
            Draft = new() { Name = "Draft", Parts = [new() { Voice = "bf_emma", Weight = 20 }] },
        };
        var back = System.Text.Json.JsonSerializer.Deserialize<VoiceSettings>(System.Text.Json.JsonSerializer.Serialize(s))!.Normalize();
        Assert.Equal(s.Engine, back.Engine);
        Assert.Equal(s.Model, back.Model);
        Assert.Equal(s.Voice, back.Voice);
        Assert.Equal(1.25, back.Speed);
        Assert.Equal(0.5, back.Volume);
        Assert.Equal(s.WindowsVoice, back.WindowsVoice);
        Assert.Equal("Hello", back.SampleText);
        Assert.Equal("70% Heart · 30% Puck", back.Mixes.Single().Recipe);
        Assert.Equal("Draft", back.Draft!.Name);
        Assert.Equal(20, back.Draft.Parts.Single().Weight);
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
    public async Task Without_kokoro_and_without_windows_nothing_can_speak()
    {
        if (OperatingSystem.IsWindows()) return; // there the Windows voice speaks instead
        using var dir = new TempDir();
        var audio = new RecordingAudio();
        using var voice = new VoiceService(new VoiceSettings(), new ModelInstaller(dir.Path, new HttpClient()), audio);
        Assert.False(voice.KokoroInstalled);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => voice.SpeakAsync("Hello"));
        Assert.Contains("not downloaded", ex.Message);
        Assert.Equal(0, audio.Played);
    }

    [Fact]
    public void The_current_voice_follows_the_settings()
    {
        using var dir = new TempDir();
        var settings = new VoiceSettings { Engine = VoiceSettings.KokoroEngineId, Voice = "bm_george" };
        using var voice = new VoiceService(settings, new ModelInstaller(dir.Path, new HttpClient()), new RecordingAudio());
        Assert.Equal("bm_george", Assert.IsType<VoiceChoice.Kokoro>(voice.Current()).Voice.Id);
        settings.Voice = "mix:Ship";
        Assert.Equal("Ship", Assert.IsType<VoiceChoice.Own>(voice.Current()).Name);
        settings.Engine = VoiceSettings.PiperEngineId;
        settings.PiperVoice = "ljspeech";
        Assert.Equal("ljspeech", Assert.IsType<VoiceChoice.Piper>(voice.Current()).Voice.Id);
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
    private static byte[] Archive() => Archive(null);

    private static byte[] PiperArchive() => Archive([
        ("vits-piper-en_GB-cori-medium/en_GB-cori-medium.onnx", "model"),
        ("vits-piper-en_GB-cori-medium/en_GB-cori-medium.onnx.json", "{}"),
        ("vits-piper-en_GB-cori-medium/tokens.txt", "tokens"),
        ("vits-piper-en_GB-cori-medium/MODEL_CARD", "public domain"),
        ("vits-piper-en_GB-cori-medium/espeak-ng-data/en_dict", "en"),
        ("vits-piper-en_GB-cori-medium/other.txt", "no"),
    ]);

    private static byte[] Archive((string Name, string Text)[]? entries)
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
            if (entries is not null)
            {
                foreach (var (name, text) in entries) Add(name, text);
                goto done;
            }
            Add("kokoro-int8-multi-lang-v1_0/model.int8.onnx", "model");
            Add("kokoro-int8-multi-lang-v1_0/voices.bin", "voices");
            Add("kokoro-int8-multi-lang-v1_0/tokens.txt", "tokens");
            Add("kokoro-int8-multi-lang-v1_0/lexicon-us-en.txt", "us");
            Add("kokoro-int8-multi-lang-v1_0/lexicon-gb-en.txt", "gb");
            Add("kokoro-int8-multi-lang-v1_0/lexicon-zh.txt", "zh");
            Add("kokoro-int8-multi-lang-v1_0/dict/jieba.dict.utf8", "zh");
            Add("kokoro-int8-multi-lang-v1_0/espeak-ng-data/en_dict", "en");
            Add("kokoro-int8-multi-lang-v1_0/espeak-ng-data/lang/gmw/en-US", "en-us");
            Add("kokoro-int8-multi-lang-v1_0/../../escape.txt", "no");
            done:;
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

    private static KokoroModel Model(byte[] archive) =>
        KokoroModels.Standard with { Url = "https://example.invalid/kokoro.tar.bz2", DownloadBytes = archive.Length };

    [Fact]
    public async Task A_piper_voice_installs_its_model_tokens_and_espeak_data()
    {
        using var dir = new TempDir();
        var archive = PiperArchive();
        var cori = PiperVoices.Find("cori")!;
        var model = cori.Download with { Url = "https://example.invalid/cori.tar.bz2", DownloadBytes = archive.Length };
        var installer = new ModelInstaller(Path.Combine(dir.Path, "voice"), new HttpClient(new FileServer(archive)));
        await installer.InstallAsync(model, null, default);

        Assert.True(installer.IsInstalled(model));
        var folder = installer.FolderOf(model);
        Assert.EndsWith("piper-cori", folder);
        Assert.True(File.Exists(Path.Combine(folder, "en_GB-cori-medium.onnx")));
        Assert.True(File.Exists(Path.Combine(folder, "en_GB-cori-medium.onnx.json")));
        Assert.True(File.Exists(Path.Combine(folder, "MODEL_CARD")));
        Assert.True(File.Exists(Path.Combine(folder, "espeak-ng-data", "en_dict")));
        Assert.False(File.Exists(Path.Combine(folder, "other.txt")));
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
    public void Only_piper_voices_free_to_use_are_offered()
    {
        Assert.Equal(["cori", "ljspeech"], PiperVoices.All.Select(v => v.Id));
        Assert.All(PiperVoices.All, v =>
        {
            Assert.Equal(VoiceKind.Piper, v.Download.Kind);
            Assert.Contains("Public domain", v.Licence);
            Assert.EndsWith(".onnx", v.ModelFile);
        });
        Assert.Equal(PiperVoices.DefaultVoice, new VoiceSettings().PiperVoice);
        Assert.Equal(PiperVoices.DefaultVoice, new VoiceSettings { PiperVoice = "lessac" }.Normalize().PiperVoice);
    }

    [Fact]
    public async Task Installs_only_the_english_parts_and_nothing_outside_its_folder()
    {
        using var dir = new TempDir();
        var archive = Archive();
        var model = Model(archive);
        var installer = new ModelInstaller(Path.Combine(dir.Path, "voice"), new HttpClient(new FileServer(archive)));
        var seen = new List<InstallProgress>();
        await installer.InstallAsync(model, new SyncProgress<InstallProgress>(seen.Add), default);

        Assert.True(installer.IsInstalled(model));
        var folder = installer.FolderOf(model);
        Assert.Equal("model", File.ReadAllText(Path.Combine(folder, "model.int8.onnx")));
        Assert.True(File.Exists(Path.Combine(folder, "lexicon-gb-en.txt")));
        Assert.True(File.Exists(Path.Combine(folder, "espeak-ng-data", "lang", "gmw", "en-US")));
        Assert.False(File.Exists(Path.Combine(folder, "lexicon-zh.txt")));
        Assert.False(Directory.Exists(Path.Combine(folder, "dict")));
        Assert.False(File.Exists(Path.Combine(dir.Path, "escape.txt")));
        Assert.False(File.Exists(Path.Combine(dir.Path, "voice", "standard.tar.bz2.part")));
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
    public void The_catalog_points_at_sherpa_onnx_kokoro_v1()
    {
        Assert.All(KokoroModels.All, m => Assert.StartsWith("https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/kokoro-", m.Url));
        Assert.Equal("132 MB", KokoroModels.Standard.SizeText);
        Assert.Same(KokoroModels.HighQuality, KokoroModels.Get("unknown"));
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
        Directory.CreateDirectory(installer.FolderOf(KokoroModels.HighQuality));
        File.WriteAllText(Path.Combine(installer.FolderOf(KokoroModels.HighQuality), ".installed"), "x");
        File.WriteAllText(Path.Combine(root, "full.tar.bz2.part"), "half");
        using var voice = new VoiceService(new VoiceSettings(), installer, new NullAudio());
        var removed = false;
        voice.Removed += (_, _) => removed = true;
        Assert.True(voice.KokoroInstalled);
        await voice.RemoveAllAsync();
        Assert.False(voice.KokoroInstalled);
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
    public void The_full_model_is_the_default_because_it_speaks_sooner()
    {
        Assert.Equal(KokoroModels.HighQuality.Id, new VoiceSettings().Model);
        Assert.Same(KokoroModels.HighQuality, KokoroModels.All[0]);
    }
}

public class PhraseStoreTests
{
    [Fact]
    public void A_kept_phrase_reads_back_the_same()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "phrases", PhraseStore.FileName("standard|af_heart|1.00|Hello"));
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
