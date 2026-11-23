// Voice bench: how long each voice engine takes to work out a line on this computer, at 2, 4 and 8 threads.
// Downloads what it needs (Piper Cori 67 MB, KittenTTS nano 27 MB) into the temp folder, and uses the Kokoro models
// already downloaded by ED Vektor. Nothing is played. Run:  dotnet run -c Release --project tools/VoiceBench
using System.Diagnostics;
using System.Runtime.Intrinsics.X86;
using EdVektor.Voice;
using SherpaOnnx;

var lines = new[] { "Frame shift drive charging.", "Jumping to Colonia in five seconds, Commander." };
var benchRoot = Path.Combine(Path.GetTempPath(), "edvektor-voicebench");
var installer = new ModelInstaller(benchRoot);
var appVoice = new ModelInstaller(); // ED Vektor's own voice folder (Kokoro)

Console.WriteLine($"CPU: {Environment.ProcessorCount} logical cores, AVX {Avx.IsSupported}, AVX2 {Avx2.IsSupported}, AVX-512 {Avx512F.IsSupported}, FMA {Fma.IsSupported}");
Console.WriteLine($"Line: \"{lines[0]}\" (and \"{lines[1]}\")");
Console.WriteLine();

var kitten = new KokoroModel("kitten-nano", "KittenTTS nano", "", "https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/kitten-nano-en-v0_2-fp16.tar.bz2",
    26_586_708, "model.fp16.onnx") { Kind = VoiceKind.Kitten };
var cori = PiperVoices.Find("cori")!;

await Fetch(cori.Download);
await Fetch(kitten);

int[] threads = [2, 4, 8];
foreach (var t in threads)
    Run($"Piper Cori      t={t}", () =>
    {
        var c = new OfflineTtsConfig();
        var dir = installer.FolderOf(cori.Download);
        c.Model.Vits.Model = Path.Combine(dir, cori.ModelFile);
        c.Model.Vits.Tokens = Path.Combine(dir, "tokens.txt");
        c.Model.Vits.DataDir = Path.Combine(dir, "espeak-ng-data");
        c.Model.NumThreads = t;
        return c;
    }, 0);

foreach (var t in threads)
    Run($"KittenTTS nano  t={t}", () =>
    {
        var c = new OfflineTtsConfig();
        var dir = installer.FolderOf(kitten);
        c.Model.Kitten.Model = Path.Combine(dir, kitten.ModelFile);
        c.Model.Kitten.Voices = Path.Combine(dir, "voices.bin");
        c.Model.Kitten.Tokens = Path.Combine(dir, "tokens.txt");
        c.Model.Kitten.DataDir = Path.Combine(dir, "espeak-ng-data");
        c.Model.NumThreads = t;
        return c;
    }, 0);

foreach (var model in KokoroModels.All)
{
    if (!appVoice.IsInstalled(model)) { Console.WriteLine($"Kokoro {model.Title}: not downloaded in ED Vektor, skipped."); continue; }
    foreach (var t in threads)
        Run($"Kokoro {model.Title,-8} t={t}", () =>
        {
            var c = new OfflineTtsConfig();
            var dir = appVoice.FolderOf(model);
            c.Model.Kokoro.Model = Path.Combine(dir, model.ModelFile);
            c.Model.Kokoro.Voices = Path.Combine(dir, "voices.bin");
            c.Model.Kokoro.Tokens = Path.Combine(dir, "tokens.txt");
            c.Model.Kokoro.DataDir = Path.Combine(dir, "espeak-ng-data");
            c.Model.Kokoro.Lexicon = Path.Combine(dir, "lexicon-us-en.txt");
            c.Model.Kokoro.Lang = "en-us";
            c.Model.NumThreads = t;
            return c;
        }, 3);
}

Console.WriteLine();
Console.WriteLine("Done. Copy everything above into the chat.");
Console.WriteLine($"(The downloads are in {benchRoot}; delete the folder when done.)");

async Task Fetch(KokoroModel model)
{
    if (installer.IsInstalled(model)) return;
    Console.Write($"Downloading {model.Title} ({model.SizeText})… ");
    await installer.InstallAsync(model, null, default);
    Console.WriteLine("done.");
}

void Run(string name, Func<OfflineTtsConfig> config, int speaker)
{
    try
    {
        var clock = Stopwatch.StartNew();
        using var tts = new OfflineTts(config());
        var load = clock.Elapsed;
        tts.Generate("Ready.", 1f, speaker).Dispose(); // the first line is always slow: not counted
        var results = new List<string>();
        foreach (var line in lines)
        {
            // Best of two, so a hiccup elsewhere does not count.
            var best = double.MaxValue;
            double length = 0;
            for (var i = 0; i < 2; i++)
            {
                clock.Restart();
                var audio = tts.Generate(line, 1f, speaker);
                best = Math.Min(best, clock.Elapsed.TotalSeconds);
                length = audio.NumSamples / (double)audio.SampleRate;
                audio.Dispose();
            }
            results.Add($"{best:0.00} s for {length:0.0} s of speech");
        }
        Console.WriteLine($"{name}: load {load.TotalSeconds:0.0} s | {string.Join(" | ", results)}");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"{name}: failed ({ex.Message})");
    }
}
