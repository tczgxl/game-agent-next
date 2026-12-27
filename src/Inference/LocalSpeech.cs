using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Win32.SafeHandles;
using NAudio.Wave;

namespace GameAgent.Inference;

/// <summary>Push-to-talk only. Captures up to 30 seconds of mono PCM in memory.</summary>
public sealed class LocalSpeech(string directory) : ISpeechRecognizer
{
    private const int SampleRate = 16000;
    private readonly string root = Path.GetFullPath(directory);
    private readonly object sync = new();
    private readonly object modelLock = new();
    private Clip? current;
    private Native.Model? model;
    private volatile bool disposed;

    /// <summary>Raised on the decoder worker. Marshal updates to the UI asynchronously.</summary>
    public event Action<string>? Partial;
    public bool AllowDownloads { get; set; } = true;

    public bool IsInstalled => File.Exists(Path.Combine(root, InstalledArchive.Speech.Folder, "am", "final.mdl"))
        && File.Exists(Path.Combine(root, InstalledArchive.Speech.Folder, "graph", "HCLr.fst"));

    public Task InstallAsync(IProgress<string> progress, CancellationToken ct) =>
        Task.Run(() => InstalledArchive.Speech.InstallAsync(root, progress, ct, AllowDownloads), ct);

    public void Begin() => Begin(() => new WaveInEvent
    {
        DeviceNumber = -1,
        WaveFormat = new WaveFormat(SampleRate, 16, 1),
        BufferMilliseconds = 50
    });

    internal void Begin(Func<IWaveIn> source)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (current != null) return;
            if (!IsInstalled) throw new InvalidOperationException("请先安装离线中文语音模型。");
            // WaveInEvent posts RecordingStopped to the constructor's synchronization context.
            // Construct on a worker so synchronous End on the UI thread can wait for the last buffer.
            var clip = new Clip(Task.Run(source).GetAwaiter().GetResult());
            current = clip;
            try
            {
                clip.Input.StartRecording();
                clip.Transcript = Task.Run(() => Decode(clip));
            }
            catch
            {
                clip.Dispose();
                current = null;
                throw;
            }
        }
    }

    public string End() => EndAsync().GetAwaiter().GetResult();

    // Claim this exact clip before returning to the UI. A late worker must never stop
    // the next recording if the player cancels and immediately starts over.
    public Task<string> EndAsync()
    {
        lock (sync)
        {
            if (current is not { Finishing: false } clip) return Task.FromResult("");
            clip.Finishing = true;
            return FinishAsync(clip);
        }
    }

    private async Task<string> FinishAsync(Clip clip)
    {
        try
        {
            await clip.StopAsync().ConfigureAwait(false);
            string text = await clip.Transcript.ConfigureAwait(false);
            return clip.Cancelled.IsCancellationRequested ? "" : text;
        }
        catch (OperationCanceledException) { return ""; }
        finally
        {
            lock (sync) { if (current == clip) current = null; }
            clip.Dispose();
        }
    }

    public void Cancel()
    {
        lock (sync)
        {
            if (current is null) return;
            var clip = current;
            current = null;
            clip.Cancelled.Cancel();
            if (!clip.Finishing)
            {
                try { clip.StopAsync().GetAwaiter().GetResult(); }
                finally { clip.Dispose(); }
            }
        }
    }

    public void Dispose()
    {
        lock (sync)
        {
            disposed = true;
            try { Cancel(); }
            finally { lock (modelLock) model?.Dispose(); }
        }
    }

    private Native.Recognizer CreateRecognizer(CancellationToken ct)
    {
        lock (modelLock)
        {
            ct.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(disposed, this);
            if (model is null)
            {
                if (!InstalledArchive.Speech.Valid(root)) throw new InvalidDataException("中文语音模型不完整，请重新安装。");
                Vosk.Vosk.SetLogLevel(-1);
                var candidate = Native.Load(Path.Combine(root, InstalledArchive.Speech.Folder));
                if (candidate.IsInvalid)
                {
                    candidate.Dispose();
                    throw new InvalidDataException("无法加载中文语音模型，请检查模型目录。");
                }
                model = candidate;
            }
            ct.ThrowIfCancellationRequested();
            return Native.Create(model, SampleRate);
        }
    }

    private async Task<string> Decode(Clip clip)
    {
        var ct = clip.Cancelled.Token;
        using var recognizer = CreateRecognizer(ct);
        if (recognizer.IsInvalid) throw new InvalidOperationException("无法初始化语音识别。");
        var text = new StringBuilder();
        string previous = "";
        int pending = 0;
        await foreach (var block in clip.Pcm.Reader.ReadAllAsync(ct).ConfigureAwait(false))
        {
            ct.ThrowIfCancellationRequested();
            int state = Native.Accept(recognizer, block, block.Length);
            Array.Clear(block);
            if (state < 0) throw new InvalidDataException("语音解码失败。");
            pending += block.Length;
            if (state == 1) text.Append(Segment(Native.Result(recognizer)));
            else if (pending < SampleRate / 4) continue;
            pending = 0;
            string partial = text + (state == 1 ? "" : Segment(Native.Partial(recognizer), "partial"));
            if (partial.Length > 0 && partial != previous && !ct.IsCancellationRequested)
            {
                previous = partial;
                Partial?.Invoke(partial);
            }
        }
        ct.ThrowIfCancellationRequested();
        return text.Append(Segment(Native.Final(recognizer))).ToString();

        static string Segment(IntPtr ptr, string field = "text")
        {
            using var json = JsonDocument.Parse(Marshal.PtrToStringUTF8(ptr) ?? "{}");
            return json.RootElement.TryGetProperty(field, out var segment)
                ? segment.GetString()?.Replace(" ", "", StringComparison.Ordinal).Trim() ?? "" : "";
        }
    }

    private sealed class Clip : IDisposable
    {
        private const int Limit = SampleRate * 2 * 30;
        private readonly TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int received, stopping;
        internal readonly IWaveIn Input;
        internal readonly Channel<byte[]> Pcm = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(120)
        { SingleReader = true, SingleWriter = true });
        internal readonly CancellationTokenSource Cancelled = new();
        internal Task<string> Transcript = Task.FromResult("");
        internal bool Finishing;

        internal Clip(IWaveIn input)
        {
            Input = input;
            Input.DataAvailable += (_, e) =>
            {
                int n = Math.Min(e.BytesRecorded, Limit - received);
                if (n <= 0 || Cancelled.IsCancellationRequested) return;
                received += n;
                // NAudio reuses its callback buffer. Never wait for the model on the recording thread.
                if (!Pcm.Writer.TryWrite(e.Buffer.AsSpan(0, n).ToArray()))
                {
                    Pcm.Writer.TryComplete(new IOException("识别处理过慢，请缩短录音后重试。"));
                    RequestStop();
                }
                if (received == Limit) RequestStop();
            };
            Input.RecordingStopped += (_, e) =>
            {
                Pcm.Writer.TryComplete(e.Exception);
                stopped.TrySetResult();
            };
        }

        private void RequestStop()
        {
            if (Interlocked.Exchange(ref stopping, 1) == 0 && !stopped.Task.IsCompleted) Input.StopRecording();
        }

        public Task StopAsync()
        {
            RequestStop();
            return stopped.Task.WaitAsync(TimeSpan.FromSeconds(2));
        }

        public void Dispose()
        {
            Cancelled.Cancel();
            Pcm.Writer.TryComplete();
            Input.Dispose();
            _ = Transcript.ContinueWith(done =>
            {
                _ = done.Exception;
                while (Pcm.Reader.TryRead(out var block)) Array.Clear(block);
                Cancelled.Dispose();
            }, TaskScheduler.Default);
        }
    }

    // The NuGet wrapper doesn't check for a null native model. Never pass a failed load
    // to vosk_recognizer_new, which would crash the host on an unsupported Windows path.
    private static class Native
    {
        private const string Dll = "libvosk";
        internal sealed class Model() : SafeHandleZeroOrMinusOneIsInvalid(true)
        {
            protected override bool ReleaseHandle() { FreeModel(handle); return true; }
        }
        internal sealed class Recognizer() : SafeHandleZeroOrMinusOneIsInvalid(true)
        {
            protected override bool ReleaseHandle() { FreeRecognizer(handle); return true; }
        }
        [DllImport(Dll, EntryPoint = "vosk_model_new", CharSet = CharSet.Ansi, ExactSpelling = true)]
        internal static extern Model Load(string path);
        [DllImport(Dll, EntryPoint = "vosk_model_free")]
        private static extern void FreeModel(IntPtr model);
        [DllImport(Dll, EntryPoint = "vosk_recognizer_new")]
        internal static extern Recognizer Create(Model model, float sampleRate);
        [DllImport(Dll, EntryPoint = "vosk_recognizer_free")]
        private static extern void FreeRecognizer(IntPtr recognizer);
        [DllImport(Dll, EntryPoint = "vosk_recognizer_accept_waveform")]
        internal static extern int Accept(Recognizer recognizer, byte[] data, int length);
        [DllImport(Dll, EntryPoint = "vosk_recognizer_result")]
        internal static extern IntPtr Result(Recognizer recognizer);
        [DllImport(Dll, EntryPoint = "vosk_recognizer_partial_result")]
        internal static extern IntPtr Partial(Recognizer recognizer);
        [DllImport(Dll, EntryPoint = "vosk_recognizer_final_result")]
        internal static extern IntPtr Final(Recognizer recognizer);
    }
}
