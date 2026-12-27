using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using GameAgent.Inference;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Windows.Graphics.Imaging;
using Windows.Media.SpeechSynthesis;
using Windows.Storage.Streams;
using Xunit.Abstractions;

namespace Inference.Tests;

// Deliberately opt-in: no microphone, no desktop capture, no network, no user's game files.
public sealed class OfflineTests(ITestOutputHelper output)
{
    private sealed class LocalFactAttribute : FactAttribute
    {
        public LocalFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GA_TEST_MODELS")))
                Skip = "Set GA_TEST_MODELS to a local verified model directory.";
        }
    }

    private static string DirectoryPath => Environment.GetEnvironmentVariable("GA_TEST_MODELS")!;

    [LocalFact]
    public async Task SyntheticShapesAndChildLifetime()
    {
        int id;
        await using (var engine = new LocalEngine(DirectoryPath))
        {
            if (!engine.IsInstalled)
            {
                foreach (var p in new[] { Packages.Model, Packages.Projector, Packages.Runtime })
                {
                    var local = Path.Combine(DirectoryPath, p.Name);
                    Assert.True(await p.MatchesAsync(local, default) || await p.MatchesAsync(local + ".part", default));
                }
                await engine.InstallAsync(new Progress<string>(), default);
            }
            var image = await Shapes();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            var timer = Stopwatch.StartNew();
            await engine.StartAsync(timeout.Token);
            id = engine.ServerId!.Value;
            output.WriteLine($"start took {timer.ElapsedMilliseconds} ms");
            timer.Restart();
            var answer = await engine.AskAsync("红色矩形在哪里？请标记。", "", image, timeout.Token);
            output.WriteLine($"first answer took {timer.ElapsedMilliseconds} ms, {answer.Text}, box [{string.Join(',', answer.Box ?? [])}]");
            timer.Restart();
            var missing = await engine.AskAsync("绿色圆形在哪里？", "", image, timeout.Token);
            output.WriteLine($"second answer took {timer.ElapsedMilliseconds} ms, {missing.Text}, box [{string.Join(',', missing.Box ?? [])}]");
            Assert.NotNull(answer.Box);
            Assert.InRange(answer.Box[0] + answer.Box[2] / 2, .625, .875);
            Assert.InRange(answer.Box[1] + answer.Box[3] / 2, .25, .50);
            Assert.Null(missing.Box);
        }
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(id));
    }

    [LocalFact]
    public async Task ChineseSpeechFromSyntheticVoice()
    {
        using var speech = new LocalSpeech(DirectoryPath);
        if (!speech.IsInstalled)
        {
            Assert.True(await Packages.Speech.MatchesAsync(Path.Combine(DirectoryPath, Packages.Speech.Name), default));
            await speech.InstallAsync(new Progress<string>(), default);
        }
        using var tts = new SpeechSynthesizer();
        tts.Voice = SpeechSynthesizer.AllVoices.First(v => v.Language == "zh-CN");
        using var audio = await tts.SynthesizeTextToStreamAsync("红色的按钮在哪里");
        using var wav = new WaveFileReader(audio.AsStreamForRead());
        var input = new SampleToWaveProvider16(new WdlResamplingSampleProvider(wav.ToSampleProvider(), 16000));
        byte[] pcm = new byte[32000 * 10];
        int length = input.Read(pcm, 0, pcm.Length);
        var partial = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        speech.Partial += value => partial.TrySetResult(value);
        var voice = new SyntheticInput();
        speech.Begin(() => voice);
        voice.Submit(pcm, length);
        var interim = await partial.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.NotEmpty(interim);
        var result = await speech.EndAsync();
        output.WriteLine($"{tts.Voice.DisplayName} / {length / 32} ms / partial = {interim} / Vosk = {result}");
        Assert.Contains("红色", result);
        Assert.Contains("哪里", result);
        var silence = new SyntheticInput();
        speech.Begin(() => silence);
        silence.Submit(new byte[32000], 32000);
        Assert.Equal("", speech.End());
        var cancelled = new SyntheticInput();
        speech.Begin(() => cancelled);
        cancelled.Submit(pcm, length);
        speech.Cancel();
        Assert.Equal("", speech.End());

        var delayed = new SyntheticInput { DelayStop = true };
        speech.Begin(() => delayed);
        delayed.Submit(pcm, length);
        Task<string> previous = speech.EndAsync();
        Assert.True(delayed.StopRequested);
        Assert.False(previous.IsCompleted);
        speech.Cancel();
        var next = new SyntheticInput();
        speech.Begin(() => next);
        delayed.Complete();
        Assert.Equal("", await previous);
        Assert.False(next.StopRequested);
        next.Submit(pcm, length);
        Assert.Contains("红色", await speech.EndAsync());
    }

    private sealed class SyntheticInput : IWaveIn
    {
        public WaveFormat WaveFormat { get; set; } = new(16000, 16, 1);
        public event EventHandler<WaveInEventArgs>? DataAvailable;
        public event EventHandler<StoppedEventArgs>? RecordingStopped;
        public bool DelayStop { get; init; }
        public bool StopRequested { get; private set; }
        public void StartRecording() { }
        public void StopRecording()
        {
            StopRequested = true;
            if (!DelayStop) Complete();
        }
        public void Complete() => RecordingStopped?.Invoke(this, new StoppedEventArgs());
        public void Dispose() { }
        public void Submit(byte[] data, int size)
        {
            var reusable = new byte[1600];
            for (int offset = 0; offset < size; offset += reusable.Length)
            {
                int count = Math.Min(reusable.Length, size - offset);
                System.Buffer.BlockCopy(data, offset, reusable, 0, count);
                DataAvailable?.Invoke(this, new WaveInEventArgs(reusable, count));
                Array.Clear(reusable);
            }
        }
    }

    internal static async Task<byte[]> Shapes()
    {
        const int width = 640, height = 384;
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                bool red = x is >= 400 and < 560 && y is >= 96 and < 192;
                bool blue = x is >= 80 and < 176 && y is >= 192 and < 288;
                int i = (y * width + x) * 4;
                pixels[i] = blue ? (byte)0 : (byte)255;
                pixels[i + 1] = red || blue ? (byte)0 : (byte)255;
                pixels[i + 2] = red ? (byte)0 : (byte)255;
                pixels[i + 3] = 255;
            }
        using var buffer = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, buffer);
        encoder.SetPixelData(BitmapPixelFormat.Rgba8, BitmapAlphaMode.Ignore, width, height, 96, 96, pixels);
        await encoder.FlushAsync();
        buffer.Seek(0);
        var jpeg = new byte[buffer.Size];
        await buffer.AsStreamForRead().ReadExactlyAsync(jpeg);
        return jpeg;
    }
}
