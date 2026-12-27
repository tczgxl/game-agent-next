using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using NAudio.Wave;
using Windows.Media.SpeechSynthesis;

namespace GameAgent.Inference;

/// <summary>An explicitly selected Python runtime hosts OhWhale privately, with no HTTP/control endpoints.</summary>
public sealed class WhaleVoice : IDisposable
{
    private readonly Lock sync = new();
    private readonly SemaphoreSlim serial = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private SafeFileHandle? job;
    private Process? worker;
    public bool Ready { get; private set; }
    public const string Greeting = "你好呀，我是鲸鲸。你负责探险，我来帮你找线索！";

    public static string Spoken(string text)
    {
        string cleaned = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (cleaned.Length <= 170) return cleaned;
        int end = cleaned.LastIndexOfAny(['。','！','？','；'], 159);
        if (end > 12) return cleaned[..(end + 1)];
        return cleaned[..(char.IsHighSurrogate(cleaned[149]) ? 149 : 150)] + "，后面还有，看看字幕吧。";
    }

    // Start playing the first useful clause while the rest of the answer is synthesized.
    public static string[] Chunks(string answer)
    {
        string text = Spoken(answer);
        var parts = new List<string>();
        while (text.Length > 16)
        {
            int split = text.IndexOfAny(['。','！','？','；','，','!','?',','], 5);
            if (split < 0 || split >= text.Length - 4) break;
            parts.Add(text[..(split + 1)]);
            text = text[(split + 1)..].TrimStart();
        }
        parts.Add(text);
        return parts.ToArray();
    }

    public async Task StartAsync(string root, string python)
    {
        var start = new ProcessStartInfo(python)
        {
            WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false)
        };
        using var file = typeof(WhaleVoice).Assembly.GetManifestResourceStream("WhaleWorker.py")!;
        using var reader = new StreamReader(file, Encoding.UTF8);
        foreach (string arg in new[] { "-I", "-B", "-u", "-X", "utf8", "-c", reader.ReadToEnd() })
            start.ArgumentList.Add(arg);
        // Never forward application credentials to the speech interpreter.
        start.Environment.Clear();
        foreach (string key in new[] { "SystemRoot", "WINDIR", "TEMP", "TMP", "LOCALAPPDATA",
            "APPDATA", "USERPROFILE", "SystemDrive", "ProgramFiles", "ProgramData", "COMSPEC", "NUMBER_OF_PROCESSORS" })
            if (Environment.GetEnvironmentVariable(key) is { } value) start.Environment[key] = value;
        start.Environment["PATH"] = Path.GetDirectoryName(python) + ";" + Environment.SystemDirectory + ";" +
            Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        timer.CancelAfter(TimeSpan.FromMinutes(3));
        Process instance;
        lock (sync)
        {
            timer.Token.ThrowIfCancellationRequested();
            if (worker != null) throw new InvalidOperationException("语音引擎已启动。");
            job = ChildJob.Create(5); // Windows virtual environments use a launcher and a Python child.
            instance = worker = Process.Start(start) ?? throw new IOException("无法启动本地语音。");
            try { ChildJob.Attach(job, instance); }
            catch { if (!instance.HasExited) instance.Kill(entireProcessTree: true); throw; }
        }
        _ = DrainErrors(instance.StandardError.BaseStream);
        using var timeout = timer.Token.Register(StopWorker);
        byte[] status = new byte[4];
        await instance.StandardOutput.BaseStream.ReadExactlyAsync(status, timer.Token).ConfigureAwait(false);
        if (!status.AsSpan().SequenceEqual("WV01"u8)) throw new InvalidDataException("音色加载失败。");
        lock (sync)
        {
            timer.Token.ThrowIfCancellationRequested();
            Ready = true;
        }
    }

    private static async Task DrainErrors(Stream stream)
    {
        try { await stream.CopyToAsync(Stream.Null).ConfigureAwait(false); }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
    }

    public async Task<byte[]> RenderAsync(string answer, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string text = Spoken(answer);
        if (text.Length == 0) throw new ArgumentException("没有可朗读的内容。");
        await serial.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var process = worker;
            if (!Ready || process == null || process.HasExited) throw new IOException("鲸鲸音色尚未就绪。");
            ct.ThrowIfCancellationRequested();
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timer.CancelAfter(TimeSpan.FromSeconds(55));
            // Drain an interrupted reply under the same lock. This keeps the voice warm and
            // prevents a subsequent question from receiving stale audio.
            using var timeout = timer.Token.Register(StopWorker);
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(text)).ConfigureAwait(false);
            Stream stream = process.StandardOutput.BaseStream;
            byte[] size = new byte[4];
            await stream.ReadExactlyAsync(size, timer.Token).ConfigureAwait(false);
            int length = BinaryPrimitives.ReadInt32LittleEndian(size);
            if (length is < 46 or > 6000000) throw new InvalidDataException("未收到有效的语音数据。");
            byte[] data = new byte[length];
            await stream.ReadExactlyAsync(data, timer.Token).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            CheckAudio(data);
            return data;
        }
        finally { serial.Release(); }
    }

    internal static void CheckAudio(byte[] data)
    {
        using var wav = new WaveFileReader(new MemoryStream(data, false));
        if (wav.WaveFormat.Encoding != WaveFormatEncoding.Pcm || wav.WaveFormat.BitsPerSample != 16 ||
            wav.WaveFormat.Channels != 1 || wav.WaveFormat.SampleRate != 32000 ||
            wav.Length < 3200 || wav.Length % 2 != 0)
            throw new InvalidDataException("鲸鲸音频格式异常。");
    }

    public static async Task<byte[]> WindowsVoiceAsync(string text, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var synth = new SpeechSynthesizer();
        synth.Voice = SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.Language == "zh-CN")
            ?? throw new InvalidOperationException("未安装 Windows 中文语音。");
        using var audio = await synth.SynthesizeTextToStreamAsync(Spoken(text)).AsTask(ct);
        using var input = audio.AsStreamForRead();
        using var output = new MemoryStream();
        await input.CopyToAsync(output, ct);
        return output.ToArray();
    }

    private void StopWorker()
    {
        lock (sync)
        {
            Ready = false;
            job?.Dispose();
            job = null;
        }
    }

    public void Dispose()
    {
        lifetime.Cancel();
        StopWorker();
        worker?.Dispose();
    }
}
