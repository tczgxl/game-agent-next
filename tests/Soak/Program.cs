using System.Diagnostics;
using System.Text.Json;
using GameAgent.Session;
using GameAgent.Vision;
using GameAgent.Vision.Tests;
using static GameAgent.Vision.Tests.SyntheticReplay;

// dotnet run --project tests/Soak -c Release -- 7200
// One JSON object per report. No screen capture, model, image or guide data is written.
int seconds = 30;
if (args.Length > 1 || (args.Length == 1 && !int.TryParse(args[0], out seconds)) || seconds <= 0)
{
    Console.Error.WriteLine("Usage: Soak [positive-duration-in-seconds]");
    return 2;
}

using var process = Process.GetCurrentProcess();
using var session = new TrackingSession(new TargetTracker());
var clock = Stopwatch.StartNew();
long frames = 0, rejected = 0, visible = 0, hits = 0, missed = 0, wrong = 0;
long selections = 0, started = 0, interrupted = 0, cleared = 0, stale = 0, relocks = 0;
double iouSum = 0, maxClearMs = 0, maxGapToClearMs = 0, maxPushMs = 0;
double dueMs = 0, reportAt = 5;
long lastVisible = 0, pendingSince = 0;
SyntheticReplay? replay = null;
Report("start");

while (dueMs < seconds * 1000d - .001 && clock.Elapsed.TotalSeconds < seconds)
{
    int index = (int)(frames % (VisibleFrames + 6));
    if (index == 0)
    {
        session.Clear(forgetFrames: true);
        replay = new SyntheticReplay((int)(selections % 100));
        selections++;
        pendingSince = 0;
    }
    if (index == VisibleFrames && session.Snapshot().Target.HasValue)
    {
        interrupted++;
        pendingSince = Stopwatch.GetTimestamp();
    }

    var truth = replay!.Render(index);
    // TrackingSession retains keyframes, so the renderer's mutable array cannot be passed through.
    var input = new Frame((byte[])replay.Pixels.Clone(), Width, Height, clock.ElapsedMilliseconds);
    long stamp = Stopwatch.GetTimestamp();
    if (!session.Push(input))
        rejected++;
    maxPushMs = Math.Max(maxPushMs, Stopwatch.GetElapsedTime(stamp).TotalMilliseconds);
    var scene = session.Snapshot();
    if (index == 0)
    {
        if (session.Mark(scene, truth))
            started++;
    }
    else if (index < VisibleFrames)
    {
        visible++;
        if (scene.Target is { } box)
        {
            double iou = IoU(box, truth);
            iouSum += iou;
            if (iou >= .5)
                hits++;
            else
                wrong++;
        }
        else
            missed++;
        lastVisible = Stopwatch.GetTimestamp();
    }
    else if (scene.Target.HasValue)
    {
        if (index == VisibleFrames + 5)
            relocks++;
        else
            stale++;
    }
    else if (pendingSince != 0)
    {
        maxClearMs = Math.Max(maxClearMs, Stopwatch.GetElapsedTime(pendingSince).TotalMilliseconds);
        maxGapToClearMs = Math.Max(maxGapToClearMs, Stopwatch.GetElapsedTime(lastVisible).TotalMilliseconds);
        pendingSince = 0;
        cleared++;
    }

    frames++;
    if (clock.Elapsed.TotalSeconds >= reportAt)
    {
        Report("sample");
        reportAt = reportAt < 60 ? 60 : reportAt + 60;
    }
    // Pace by the monotonic clock. Skip missed deadlines after sleep instead of replaying a backlog.
    dueMs = Math.Max(dueMs + 1000d / Fps, clock.Elapsed.TotalMilliseconds);
    double waitMs = Math.Min(dueMs, seconds * 1000d) - clock.Elapsed.TotalMilliseconds;
    if (waitMs > 0)
        await Task.Delay((int)Math.Ceiling(waitMs));
}
Report("end");
return rejected == 0 && hits >= .85 * visible && stale == 0 && relocks == 0 &&
    cleared == interrupted && maxClearMs <= 300 ? 0 : 1;

void Report(string status)
{
    process.Refresh();
    double elapsed = clock.Elapsed.TotalSeconds;
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        status,
        utc = DateTimeOffset.UtcNow,
        pid = process.Id,
        source = "synthetic",
        seconds,
        elapsed = Math.Round(elapsed, 3),
        width = Width,
        height = Height,
        targetFps = Fps,
        fps = Math.Round(frames / elapsed, 3),
        frames,
        rejected,
        selections,
        started,
        visible,
        hits,
        missed,
        wrong,
        success = visible == 0 ? (double?)null : Math.Round((double)hits / visible, 6),
        meanIoU = visible == 0 ? (double?)null : Math.Round(iouSum / visible, 6),
        interrupted,
        cleared,
        stale,
        relocks,
        maxClearMs = Math.Round(maxClearMs, 3),
        maxGapToClearMs = Math.Round(maxGapToClearMs, 3),
        maxPushMs = Math.Round(maxPushMs, 3),
        cpuSeconds = Math.Round(process.TotalProcessorTime.TotalSeconds, 3),
        privateMiB = MiB(process.PrivateMemorySize64),
        workingSetMiB = MiB(process.WorkingSet64),
        peakWorkingSetMiB = MiB(process.PeakWorkingSet64),
        managedMiB = MiB(GC.GetTotalMemory(false)),
        gen2Collections = GC.CollectionCount(2)
    }));
}

static double MiB(long bytes) => Math.Round(bytes / 1048576d, 2);

static double IoU(Region a, Region b)
{
    double w = Math.Max(0, Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X));
    double h = Math.Max(0, Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y));
    return w * h / (a.Width * a.Height + b.Width * b.Height - w * h);
}
