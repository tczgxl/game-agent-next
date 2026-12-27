using System.Diagnostics;
using GameAgent.Inference;
using NAudio.Wave;
using Xunit.Abstractions;

namespace Inference.Tests;

public sealed class WhaleVoiceTests(ITestOutputHelper log)
{
    [Fact]
    public void SpeakOnlyACompactPlainAnswer()
    {
        Assert.Equal("往左走。 找蓝灯。", WhaleVoice.Spoken("  往左走。\r\n  找蓝灯。\t"));
        string first = new string('字', 26) + "。";
        Assert.Equal(first, WhaleVoice.Spoken(first + new string('字', 190)));
        Assert.InRange(WhaleVoice.Spoken(new string('字', 1000)).Length, 1, 180);
    }

    [Fact]
    public void FirstInstructionCanPlayBeforeLongAnswerFinishes()
    {
        string text = "往左边走两步，找到墙上的按钮。按住按钮等门打开。";
        var chunks = WhaleVoice.Chunks(text);
        Assert.Equal("往左边走两步，", chunks[0]);
        Assert.Equal(text, string.Concat(chunks));
        Assert.Single(WhaleVoice.Chunks("按住 Shift 键。"));
    }

    [Fact]
    public void RejectUnexpectedWorkerFormats()
    {
        static byte[] Example(int rate, int samples)
        {
            using var memory = new MemoryStream();
            using (var writer = new WaveFileWriter(memory, new WaveFormat(rate, 16, 1)))
                writer.Write(new byte[samples * 2], 0, samples * 2);
            return memory.ToArray();
        }
        WhaleVoice.CheckAudio(Example(32000, 20000));
        Assert.Throws<InvalidDataException>(() => WhaleVoice.CheckAudio(Example(16000, 16000)));
        Assert.Throws<InvalidDataException>(() => WhaleVoice.CheckAudio(Example(32000, 16)));
    }

    [Fact]
    public async Task CannotSpeakAfterCancellationOrBeforeStartup()
    {
        using var voice = new WhaleVoice();
        Assert.False(voice.Ready);
        await Assert.ThrowsAsync<IOException>(() => voice.RenderAsync("你好", default));
        await Assert.ThrowsAsync<ArgumentException>(() => voice.RenderAsync(" ", default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => voice.RenderAsync("测试", new(true)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WhaleVoice.WindowsVoiceAsync("取消", new(true)));
    }

    private sealed class InstalledWhaleFact : FactAttribute
    {
        public InstalledWhaleFact()
        {
            if (Environment.GetEnvironmentVariable("GA_WHALE_ROOT") == null ||
                Environment.GetEnvironmentVariable("GA_WHALE_PYTHON") == null)
                Skip = "Set GA_WHALE_ROOT and GA_WHALE_PYTHON to a trusted local OhWhale install.";
        }
    }

    [InstalledWhaleFact]
    public async Task OriginalVoiceAndSystemFallbackWithoutAudioDevice()
    {
        using var voice = new WhaleVoice();
        string root = Environment.GetEnvironmentVariable("GA_WHALE_ROOT")!;
        Assert.NotNull(OhWhalePersona.Load(root));
        var clock = Stopwatch.StartNew();
        await voice.StartAsync(root, Environment.GetEnvironmentVariable("GA_WHALE_PYTHON")!);
        Assert.True(voice.Ready);
        log.WriteLine($"OhWhale ready in {clock.Elapsed.TotalSeconds:F2}s");
        using var cancel = new CancellationTokenSource();
        var interrupted = voice.RenderAsync("这句会被打断。", cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => interrupted);
        Assert.True(voice.Ready);
        foreach (string line in new[] { WhaleVoice.Greeting, "先去左边，看看那盏灯。", "按住 Shift 和 W 往前走，按 Esc 可以取消。" })
        {
            clock.Restart();
            var bytes = await voice.RenderAsync(line, default);
            using var audio = new WaveFileReader(new MemoryStream(bytes));
            Assert.True(audio.TotalTime.TotalSeconds > 0.5);
            Assert.Contains(bytes.Skip(128), b => b != 0);
            log.WriteLine($"Generated {audio.TotalTime.TotalSeconds:F2}s in {clock.Elapsed.TotalSeconds:F2}s");
        }
        voice.Dispose();
        Assert.False(voice.Ready);
        using var fallback = new WaveFileReader(new MemoryStream(await WhaleVoice.WindowsVoiceAsync("你好呀", default)));
        Assert.True(fallback.TotalTime.TotalSeconds > 0.1);
    }
}
