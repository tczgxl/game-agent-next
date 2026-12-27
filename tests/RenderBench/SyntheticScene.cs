using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using GameAgent.Desktop;

namespace PresentationBench;

internal sealed record Ready(long Hwnd, int Width, int Height, string Renderer, int? DriverSwapInterval);
internal sealed record LoadStarted(long Start);
internal sealed record Stage(string Name, long Start, long End, int Updates, double P95Ms,
    double MaxMs, int Over16Ms, int Over33Ms, int Paced, bool DeadlineReached)
{
    public double Seconds => Stopwatch.GetElapsedTime(Start, End).TotalSeconds;
    public double Hz => Updates / Seconds;
}

internal sealed class SyntheticScene(bool play) : Form
{
    internal const int PixelWidth = 1920, PixelHeight = 1080, WarmupSeconds = 2;
    private const int LimitHz = 300;
    private const int UncappedSeconds = 20;
    internal static bool Uncapped { get; private set; }

    // The same parser handles the public CLI and the private child's arguments.
    internal static string[] ParsePacing(string[] args)
    {
        int i = Array.IndexOf(args, "--uncapped");
        if (i < 0) return args;
        if ((i & 1) != 0) throw new ArgumentException("Missing option value before --uncapped.");
        Uncapped = true;
        var rest = args.Where((_, index) => index != i).ToArray();
        for (int j = 0; j + 1 < rest.Length; j += 2)
            if (rest[j] is "--seconds" or "--synthetic-child" && int.TryParse(rest[j + 1], out int duration)
                && duration > UncappedSeconds)
                throw new ArgumentException("--uncapped allows at most 20 seconds per phase.");
        return rest;
    }
    protected override bool ShowWithoutActivation => !play;
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x20; // CS_OWNDC
            if (!play) cp.ExStyle |= 0x08000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            return cp;
        }
    }

    internal static void AddTimings(JsonObject report, Stage baseline, Stage capture, Stage? live)
    {
        void Include(string key, Stage stage, double? samples)
        {
            var node = report[key]!.AsObject();
            node["maxIntervalMs"] = stage.MaxMs;
            node["intervalsOver60HzBudget"] = stage.Over16Ms;
            node["intervalsOver30HzBudget"] = stage.Over33Ms;
            node["pacedFrames"] = stage.Paced;
            node["deadlineReached"] = stage.DeadlineReached;
            if (samples.HasValue) node["samplingBelow90Percent"] = samples.Value < 13.5;
        }
        report["pacingLimitHz"] = Uncapped ? null : LimitHz;
        Include("baseline", baseline, null);
        Include("capture", capture, report["sampledFps"]!.GetValue<double>());
        if (live != null) Include("liveLoad", live, report["liveLoad"]!["sampledFps"]!.GetValue<double>());
    }

    internal static int Play() => Open(true, 30);
    internal static int Run(int seconds) =>
        !Console.IsInputRedirected || !Console.IsOutputRedirected ? 2 : Open(false, seconds);

    private static int Open(bool play, int seconds)
    {
        using var window = new SyntheticScene(play)
        {
            AutoScaleMode = AutoScaleMode.None,
            FormBorderStyle = play ? FormBorderStyle.FixedSingle : FormBorderStyle.None,
            MaximizeBox = false,
            ShowInTaskbar = play,
            StartPosition = play ? FormStartPosition.CenterScreen : FormStartPosition.Manual,
            Location = new(0, 0),
            ClientSize = play ? new(960, 540) : new(PixelWidth, PixelHeight),
            Text = "寻迹 · 夜航"
        };
        window.SetStyle(ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint, true);
        bool closing = false;
        window.FormClosing += (_, e) => { closing = true; e.Cancel = true; }; // release GL first
        window.Show();
        if (!play && !Native.SetWindowPos(window.Handle, 0, 0, 0, PixelWidth, PixelHeight, 0x14))
            throw new InvalidOperationException("Could not size the OpenGL scene.");
        using var gl = new Gl(window.Handle);
        var course = new Course(window.ClientSize.Width, window.ClientSize.Height);
        bool Pump()
        {
            Application.DoEvents();
            return !closing && window.WindowState != FormWindowState.Minimized;
        }
        if (play) return window.Practice(gl, course, Pump);
        course.Draw(0, 1, true);
        gl.Present();
        Send(new Ready(window.Handle.ToInt64(), window.ClientSize.Width, window.ClientSize.Height, gl.Renderer, gl.DriverSwapInterval()));
        return Measure(seconds, gl, course, Pump);
    }

    private static void Send<T>(T packet)
    {
        Console.WriteLine(JsonSerializer.Serialize(packet));
        Console.Out.Flush();
    }

    private static int Measure(int seconds, Gl gl, Course course, Func<bool> pump)
    {
        var commands = new ConcurrentQueue<string>();
        _ = Task.Run(() =>
        {
            try
            {
                while (Console.ReadLine() is { } line && line is "baseline" or "capture" or "load" or "finish" or "hidden")
                    commands.Enqueue(line);
            }
            finally { commands.Enqueue("quit"); }
        });
        string phase = "idle";
        long warm = 0, first = 0, previous = 0;
        int paced = 0;
        bool finish = false;
        double turns = Math.Max(1, Math.Round(seconds / 8d)), progress = 0;
        var intervals = new List<double>();
        var lifetime = Stopwatch.StartNew();
        while (pump() && lifetime.Elapsed.TotalSeconds < 3 * seconds + 300)
        {
            if (commands.TryDequeue(out var command))
            {
                if (command == "quit") return 0;
                if (command == "finish") finish = true;
                else
                {
                    phase = command;
                    warm = Stopwatch.GetTimestamp();
                    first = previous = phase == "hidden" ? warm : 0;
                    finish = false;
                    paced = 0;
                    progress = 0;
                    intervals.Clear();
                }
            }
            if (first != 0) progress = Stopwatch.GetElapsedTime(first).TotalSeconds / seconds;
            bool idle = phase is "idle" or "done";
            course.Draw(progress, turns, phase is not ("hidden" or "done"));
            // Pace only an unusually fast loop. Count such waits so capped rates are identifiable.
            if (previous != 0 && (!Uncapped || first == 0) && Stopwatch.GetElapsedTime(previous).TotalSeconds < 1d / LimitHz)
            {
                paced++;
                do Thread.Sleep(1); while (Stopwatch.GetElapsedTime(previous).TotalSeconds < 1d / LimitHz);
            }
            gl.Present();
            long now = Stopwatch.GetTimestamp();
            if (idle) { Thread.Sleep(15); continue; }
            if (first == 0)
            {
                previous = now;
                if (Stopwatch.GetElapsedTime(warm, now).TotalSeconds < WarmupSeconds) continue;
                first = now;
                paced = 0;
                if (phase == "load") Send(new LoadStarted(first));
                continue;
            }
            intervals.Add(Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds);
            previous = now;
            double elapsed = Stopwatch.GetElapsedTime(first, now).TotalSeconds;
            bool deadline = phase == "load" && !finish && Uncapped && elapsed >= UncappedSeconds;
            if (phase == "load" ? !finish && !deadline : elapsed < (phase == "hidden" ? 1.5 : seconds))
                continue;
            Send(new Stage(phase, first, now, intervals.Count, Program.P95(intervals), intervals.Max(),
                intervals.Count(ms => ms > 1000d / 60), intervals.Count(ms => ms > 1000d / 30), paced, deadline));
            phase = phase == "hidden" ? "done" : "idle";
            first = previous = 0;
        }
        return 2;
    }

    // Interactive mode is separate. It never opens WGC, launches a model or writes a measurement.
    private int Practice(Gl gl, Course course, Func<bool> pump)
    {
        var clock = Stopwatch.StartNew();
        int score = 0, lastSecond = -1;
        double lastHit = -1;
        MouseDown += (_, e) =>
        {
            double t = clock.Elapsed.TotalSeconds;
            if (e.Button != MouseButtons.Left || t >= 30 || t - lastHit < .4) return;
            if (!course.Hit((double)e.X / ClientSize.Width, (double)e.Y / ClientSize.Height)) return;
            lastHit = t;
            score++;
            lastSecond = -1;
        };
        while (pump() && clock.Elapsed.TotalSeconds < 33)
        {
            double t = clock.Elapsed.TotalSeconds;
            int remaining = Math.Max(0, 30 - (int)t);
            if (lastSecond != remaining)
            {
                lastSecond = remaining;
                Text = remaining > 0 ? $"夜航  ·  点击橙色信标    {remaining} 秒    {score} 分" : $"夜航  ·  练习结束    {score} 分";
            }
            course.Draw(t / 30, 5, remaining > 0, t - lastHit < .25);
            gl.Present();
            Thread.Sleep(6);
        }
        return 0;
    }
}
