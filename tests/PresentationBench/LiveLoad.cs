using System.Diagnostics;
using GameAgent.Desktop;
using GameAgent.Inference;
using GameAgent.Session;

namespace PresentationBench;

// Only the parent receives the model path. Its sole image source is the WGC tracking session.
internal sealed class LiveLoad(LocalEngine model, TrackingSession tracking, bool probe)
{
    private const string Prompt = "网格上的大方块外框是什么颜色？只回答颜色名，无需定位。";
    private readonly GameContext _context = new("自绘窗口", null, null);
    private readonly Questions _questions = new(model, FrameImages.Jpeg);
    private readonly List<double> _askMs = [];
    private double _startMs, _warmupMs;
    private int _orange, _visual;
    internal VramProbe Vram { get; } = new(probe);
    internal Stage Stage { get; set; } = null!;
    internal object Metrics => new
    {
        startMs = _startMs, warmupMs = _warmupMs, count = _askMs.Count,
        askMs = _askMs, meanMs = _askMs.Average(), p95Ms = Program.P95(_askMs),
        visualReplies = _visual, mentionsOrange = _orange
    };

    internal static LocalEngine OpenLocal(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.Length < 3 || !char.IsAsciiLetter(path[0]) ||
            path[1] != ':' || new DriveInfo(path[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new ArgumentException("--models requires an absolute local drive path.");

        static void Check(string item, bool directory)
        {
            var attrs = File.GetAttributes(item);
            if ((attrs & (FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.Device)) != 0 ||
                attrs.HasFlag(FileAttributes.Directory) != directory)
                throw new InvalidDataException("Use ordinary local files and folders without links.");
        }

        string root = Path.GetFullPath(path);
        string current = Path.GetPathRoot(root)!;
        foreach (string part in root[current.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            Check(current, true);
        }
        // Current desktop package layout. LocalEngine additionally verifies all SHA-256 digests.
        Check(Path.Combine(root, "Qwen3VL-4B-Instruct-Q4_K_M.gguf"), false);
        Check(Path.Combine(root, "mmproj-Qwen3VL-4B-Instruct-Q8_0.gguf"), false);
        string runtime = Path.Combine(root, "llama-b13368");
        Check(runtime, true);
        foreach (string entry in Directory.EnumerateFileSystemEntries(runtime)) Check(entry, false);
        return new LocalEngine(root) { AllowDownloads = false };
    }

    internal async Task Warmup(CancellationToken token)
    {
        if (!model.IsInstalled) throw new InvalidDataException("Missing local vision files.");
        Vram.BeforeStartMiB = await Vram.Read(token);
        long started = Stopwatch.GetTimestamp();
        await model.StartAsync(token);
        _startMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        (_, _warmupMs) = await Ask(token);
        Vram.AfterWarmupMiB = await Vram.Read(token);
    }

    internal async Task Run(long start, int seconds, CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var sampling = Vram.Sample(stop.Token);
        try
        {
            do
            {
                var (reply, elapsed) = await Ask(token);
                _askMs.Add(elapsed);
                if (reply.Evidence == "本地视觉")
                {
                    _visual++;
                    if (reply.Text.Contains('橙')) _orange++;
                }
            } while (Stopwatch.GetElapsedTime(start).TotalSeconds < seconds);
        }
        finally
        {
            await stop.CancelAsync();
            await sampling;
        }
    }

    private async Task<(Reply, double)> Ask(CancellationToken token)
    {
        long started = Stopwatch.GetTimestamp();
        var scene = tracking.BeginQuestion();
        try
        {
            var result = await _questions.Ask(Prompt, scene, _context, token);
            if (result.Evidence is not ("本地视觉" or "位置未通过画面验证"))
                throw new InvalidDataException("The question did not reach the local model.");
            return (result, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        finally { tracking.EndQuestion(scene); }
    }
}
