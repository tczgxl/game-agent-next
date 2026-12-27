using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using GameAgent.Desktop;
using GameAgent.Inference;
using GameAgent.Session;
using GameAgent.Vision;

namespace PresentationBench;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            bool probe = true;
            int option = Array.IndexOf(args, "--no-probe");
            if (option >= 0 && option % 2 == 0)
            {
                probe = false;
                args = args.Where((_, i) => i != option).ToArray();
            }
#if RENDER_BENCH
            // dotnet RenderBench.dll has no apphost manifest. Request physical pixel coordinates
            // before creating either the parent or child HWNDs.
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            if (args is ["--play"]) return SyntheticScene.Play();
            args = SyntheticScene.ParsePacing(args);
#endif
            int? duration = null;
            string? models = null;
            if (args is ["--synthetic-child", var length] &&
                int.TryParse(length, out int childSeconds) && childSeconds is >= 4 and <= 120)
                return SyntheticScene.Run(childSeconds);
            for (int i = 0; i < args.Length; i += 2)
            {
                if (i + 1 < args.Length && args[i] == "--seconds" && duration == null &&
                    int.TryParse(args[i + 1], out int seconds) && seconds is >= 4 and <= 120)
                    duration = seconds;
                else if (i + 1 < args.Length && args[i] == "--models" && models == null)
                    models = args[i + 1];
                else
                {
                    Console.Error.WriteLine($"Usage: {typeof(Program).Assembly.GetName().Name} [--seconds 4..120] [--models <absolute-local-folder>] [--no-probe]");
                    return 2;
                }
            }
            return Compare(duration ?? 10, models, probe).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"{ex.GetType().Name}: {ex.Message}");
            return 2;
        }
    }

    private static Process LaunchScene(int seconds)
    {
        var path = Environment.ProcessPath ?? throw new InvalidOperationException("Missing host path.");
        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true
        };
        if (Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        start.ArgumentList.Add("--synthetic-child");
        start.ArgumentList.Add(seconds.ToString());
#if RENDER_BENCH
        if (SyntheticScene.Uncapped) start.ArgumentList.Add("--uncapped");
#endif
        return Process.Start(start) ?? throw new InvalidOperationException("Could not launch the synthetic scene.");
    }

    private static async Task<int> Compare(int seconds, string? models, bool probe)
    {
        await using var model = models == null ? null : LiveLoad.OpenLocal(models);
        using var child = LaunchScene(seconds);
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<T> Read<T>(int timeout) where T : class
        {
            var line = child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(timeout));
            if (await Task.WhenAny(line, failed.Task) == failed.Task) await failed.Task;
            return JsonSerializer.Deserialize<T>(await line ?? throw new EndOfStreamException("Scene stopped."))
                ?? throw new InvalidDataException("Missing scene report.");
        }

        try
        {
            var ready = await Read<Ready>(15);
            var window = new GameWindow((nint)ready.Hwnd, (uint)child.Id, "Synthetic 1080p");
            void Validate()
            {
                if (child.HasExited) throw new InvalidOperationException($"Scene process ended with code {child.ExitCode}.");
                if (!window.Alive) throw new InvalidOperationException("Scene window missing or ownership changed.");
                if (Native.IsIconic(window.Handle)) throw new InvalidOperationException("Scene window minimized.");
                if (!Native.Bounds(window.Handle, out var bounds)) throw new InvalidOperationException("Scene bounds unavailable.");
                if (bounds.Width != SyntheticScene.PixelWidth || bounds.Height != SyntheticScene.PixelHeight ||
                    ready.Width != SyntheticScene.PixelWidth || ready.Height != SyntheticScene.PixelHeight)
                    throw new InvalidOperationException($"Expected 1920x1080, got frame {bounds.Width}x{bounds.Height}, client {ready.Width}x{ready.Height}.");
            }
            async Task<Stage> ReadStage(string phase)
            {
                var result = await Read<Stage>(seconds + 15);
                Validate();
                if (result.Name != phase || result.End <= result.Start || result.Updates == 0)
                    throw new InvalidDataException("Invalid stage response.");
                return result;
            }
            async Task<Stage> Measure(string phase)
            {
                Validate();
                await child.StandardInput.WriteLineAsync(phase);
                return await ReadStage(phase);
            }

            // Start no capture until the baseline has finished. The child supplies its own HWND
            // on a private pipe, and GameWindow.Alive verifies ownership immediately before WGC.
            Stage baseline = await Measure("baseline");
            using var observer = new Observer();
            using var stopped = new CancellationTokenSource();
            using var capture = new WindowCapture(window);
            capture.Captured += observer.OnFrame;
            capture.Lost += message =>
            {
                failed.TrySetException(new InvalidOperationException(message));
                stopped.Cancel();
            };
            Validate();
            capture.Start();
            await Task.WhenAny(observer.Initialized, failed.Task).Unwrap().WaitAsync(TimeSpan.FromSeconds(12));
            Stage active = await Measure("capture");
            LiveLoad? load = null;
            if (model != null)
            {
                load = new LiveLoad(model, observer.Tracking, probe);
                await load.Warmup(stopped.Token);
                Validate();
                await child.StandardInput.WriteLineAsync("load");
                var started = await Read<LoadStarted>(15);
                await load.Run(started.Start, seconds, stopped.Token);
                await child.StandardInput.WriteLineAsync("finish");
                load.Stage = await ReadStage("load");
                if (load.Stage.Start != started.Start) throw new InvalidDataException("Mismatched load interval.");
            }
            Stage hidden = await Measure("hidden");
            if (failed.Task.IsCompleted) await failed.Task;
            return observer.Report(ready, baseline, active, hidden, load);
        }
        finally
        {
            child.StandardInput.Close();
            if (!child.WaitForExit(3000)) child.Kill();
        }
    }

    internal static double P95(IEnumerable<double> values)
    {
        var list = values.Order().ToArray();
        return list.Length == 0 ? 0 : list[(int)Math.Ceiling(list.Length * .95) - 1];
    }
}

internal sealed class Observer : IDisposable
{
    private sealed record Sample(long Received, long Finished, bool Visible, bool Marked, double? Error);
    private readonly TrackingSession _tracking = new(new TargetTracker());
    private readonly TaskCompletionSource _initialized = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _gate = new();
    private readonly List<Sample> _frames = [];
    private bool _closed;

    internal Task Initialized => _initialized.Task;
    internal TrackingSession Tracking => _tracking;

    internal void OnFrame(Frame frame)
    {
        lock (_gate)
        {
            if (_closed) return;
            if (frame.Width != 960 || frame.Height != 540)
                throw new InvalidOperationException("Unexpected WGC processing resolution.");
            long received = Stopwatch.GetTimestamp();
            if (!_tracking.Push(frame)) throw new InvalidOperationException("Rejected frame.");
            var scene = _tracking.Snapshot();
            long finished = Stopwatch.GetTimestamp();
            Region? truth = LocateOrange(frame);
            if (!_initialized.Task.IsCompleted)
            {
                if (truth is null) return;
                if (!_tracking.Mark(scene, truth.Value)) throw new InvalidOperationException("Initial mark failed.");
                _initialized.TrySetResult();
                return;
            }

            double? error = null;
            if (truth is { } expected && scene.Target is { } actual)
            {
                double dx = (actual.X + actual.Width / 2 - expected.X - expected.Width / 2) * frame.Width;
                double dy = (actual.Y + actual.Height / 2 - expected.Y - expected.Height / 2) * frame.Height;
                error = Math.Sqrt(dx * dx + dy * dy);
            }
            _frames.Add(new(received, finished, truth.HasValue, scene.Target.HasValue, error));
        }
    }

    // Only the synthetic square has this hue. Seed once, then compare against this independent
    // reference after each update. Never correct or restart the production tracker.
    private static Region? LocateOrange(Frame frame)
    {
        int left = frame.Width, right = -1, top = frame.Height, bottom = -1;
        var data = frame.Bgra;
        for (int y = 0; y < frame.Height; y += 2)
            for (int x = 0; x < frame.Width; x += 2)
            {
                int offset = (y * frame.Width + x) * 4;
                if (data[offset + 2] < 205 || data[offset + 1] is < 70 or > 170 || data[offset] > 90) continue;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
            }
        if (right < 0) return null;
        int w = right - left + 2, h = bottom - top + 2;
        if (w is < 74 or > 86 || h is < 74 or > 86)
            throw new InvalidOperationException($"Unexpected reference size {w}x{h}.");
        return new((double)left / frame.Width, (double)top / frame.Height,
            (double)w / frame.Width, (double)h / frame.Height);
    }

    internal int Report(Ready ready, Stage baseline, Stage active, Stage hidden, LiveLoad? load)
    {
        Sample[] all;
        lock (_gate) all = _frames.ToArray();
        var measured = all.Where(f => f.Received >= active.Start && f.Received < active.End).ToArray();
        var removed = all.Where(f => f.Received >= hidden.Start && f.Received < hidden.End && !f.Visible).ToArray();
        var lastVisible = all.LastOrDefault(f => f.Visible && f.Received < (removed.FirstOrDefault()?.Received ?? hidden.End));
        var cleared = removed.FirstOrDefault(f => !f.Marked);
        double? clearMs = lastVisible?.Marked == true && cleared is not null
            ? Stopwatch.GetElapsedTime(hidden.Start, cleared.Finished).TotalMilliseconds : null;
        int good = measured.Count(f => f.Error <= 8);
        int stale = removed.Count(f => f.Marked);
        bool valid = measured.Length > 0 && measured.All(f => f.Visible) &&
            good >= .85 * measured.Length && stale == 0 && clearMs is >= 0 and <= 300;
        var errors = measured.Where(f => f.Error is not null).Select(f => f.Error!.Value).ToArray();
        var report = JsonSerializer.SerializeToNode(new
        {
#if RENDER_BENCH
            source = "OpenGL SwapBuffers, generated 3D course only",
            ready.Renderer,
            ready.DriverSwapInterval,
#else
            source = "WPF CompositionTarget.Rendering, synthetic window only",
#endif
            utc = DateTimeOffset.UtcNow,
            ready.Width,
            ready.Height,
#if !RENDER_BENCH
            ready.WpfTier,
#endif
            warmupSeconds = SyntheticScene.WarmupSeconds,
            baseline = new { baseline.Seconds, baseline.Updates, baseline.Hz, baseline.P95Ms },
            capture = new { active.Seconds, active.Updates, active.Hz, active.P95Ms },
            updateLossPercent = 100 * (1 - active.Hz / baseline.Hz),
            sampledFrames = measured.Length,
            sampledFps = measured.Length / active.Seconds,
            markedFrames = measured.Count(f => f.Marked),
            goodFrames = good,
            goodFps = good / active.Seconds,
            referenceMissing = measured.Count(f => !f.Visible),
            p95CenterErrorPx = errors.Length == 0 ? (double?)null : Program.P95(errors),
            p95PushMs = Program.P95(measured.Select(f => Stopwatch.GetElapsedTime(f.Received, f.Finished).TotalMilliseconds)),
            absentFrames = removed.Length,
            staleFrames = stale,
            markedBeforeRemoval = lastVisible?.Marked,
            clearMs,
            valid
        })!.AsObject();
        if (load != null)
        {
            var stage = load.Stage;
            var samples = all.Where(f => f.Received >= stage.Start && f.Received < stage.End).ToArray();
            int tracked = samples.Count(f => f.Error <= 8);
            bool trackingValid = samples.Length > 0 && samples.All(f => f.Visible) && tracked >= .85 * samples.Length;
            report["liveLoad"] = JsonSerializer.SerializeToNode(new
            {
                stage.Seconds, stage.Updates, stage.Hz, stage.P95Ms,
                updateLossPercent = 100 * (1 - stage.Hz / baseline.Hz),
                sampledFrames = samples.Length,
                sampledFps = samples.Length / stage.Seconds,
                goodFrames = tracked,
                goodFps = tracked / stage.Seconds,
                trackingValid,
                questions = load.Metrics,
                vram = load.Vram
            });
            valid &= trackingValid;
            report["valid"] = valid;
        }
#if RENDER_BENCH
        SyntheticScene.AddTimings(report, baseline, active, load?.Stage);
#endif
        Console.WriteLine(report.ToJsonString());
        return valid ? 0 : 1;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _closed = true;
            _tracking.Dispose();
        }
    }
}
