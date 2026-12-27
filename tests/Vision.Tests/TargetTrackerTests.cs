using System.Diagnostics;
using GameAgent.Vision;
using Xunit;
using Xunit.Abstractions;
using static GameAgent.Vision.Tests.SyntheticReplay;

namespace GameAgent.Vision.Tests;

public sealed class TargetTrackerTests(ITestOutputHelper log)
{
    [Fact]
    public void RejectsInvalidOrFeaturelessSelections()
    {
        using var tracker = new TargetTracker();
        var replay = new SyntheticReplay(0);
        var box = replay.Render(0);
        Assert.False(tracker.Start([], Width, Height, box));
        Assert.False(tracker.Start(replay.Pixels, int.MaxValue, int.MaxValue, box));
        Assert.False(tracker.Start(replay.Pixels, Width, Height, box with { X = double.NaN }));
        Assert.False(tracker.Start(replay.Pixels, Width, Height, box with { Y = -0.1 }));
        Assert.False(tracker.Start(replay.Pixels, Width, Height, box with { Width = 0.001 }));
        Assert.False(tracker.Start(replay.Pixels, Width, Height, box with { Height = 1 }));
        Assert.False(tracker.Start(new byte[Width * Height * 4], Width, Height, box));
        Assert.Null(tracker.Update(replay.Pixels, Width, Height));
    }

    [Fact]
    public void RequiresExplicitRestartAfterResetFailureOrResize()
    {
        using ITargetTracker tracker = new TargetTracker();
        var replay = new SyntheticReplay(1);
        var box = replay.Render(0);
        Assert.True(tracker.Start(replay.Pixels, Width, Height, box));
        Assert.NotNull(tracker.Update(replay.Pixels, Width, Height));
        tracker.Reset();
        Assert.Null(tracker.Update(replay.Pixels, Width, Height));
        Assert.True(tracker.Start(replay.Pixels, Width, Height, box));
        Assert.Null(tracker.Update(replay.Pixels, Height, Width));
        Assert.Null(tracker.Update(replay.Pixels, Width, Height));
        Assert.True(tracker.Start(replay.Pixels, Width, Height, box));
        Assert.Null(tracker.Update([], Width, Height));
        Assert.Null(tracker.Update(replay.Pixels, Width, Height));
        Assert.True(tracker.Start(replay.Pixels, Width, Height, box));
        Assert.False(tracker.Start(replay.Pixels, Width, Height, default));
        Assert.Null(tracker.Update(replay.Pixels, Width, Height));
        tracker.Dispose();
        Assert.Throws<ObjectDisposedException>(() => tracker.Start(replay.Pixels, Width, Height, box));
    }

    [Fact]
    public void RejectsDifferentColorsEvenWithMatchingLuminance()
    {
        using var tracker = new TargetTracker();
        const int size = 96;
        var pixels = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int i = (y * size + x) * 4;
                pixels[i] = 20;
                pixels[i + 1] = (byte)(((x / 6 + y / 6) & 1) == 0 ? 30 : 215);
                pixels[i + 2] = 210;
                pixels[i + 3] = 255;
            }
        Assert.True(tracker.Start(pixels, size, size, new Region(.25, .25, .5, .5)));
        Assert.NotNull(tracker.Update(pixels, size, size));
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 210;
            pixels[i + 2] = 138;
        }
        Assert.Null(tracker.Update(pixels, size, size));
    }

    [Fact]
    public void DropsOnSceneCutEvenWhenSelectedPatchIsPreserved()
    {
        using var tracker = new TargetTracker();
        var replay = new SyntheticReplay(7);
        var box = replay.Render(0);
        Assert.True(tracker.Start(replay.Pixels, Width, Height, box));
        var cut = new byte[replay.Pixels.Length];
        Array.Fill(cut, (byte)224);
        int x = (int)Math.Round(box.X * Width), y = (int)Math.Round(box.Y * Height);
        for (int i = 0; i < (int)Math.Round(box.Height * Height); i++)
        {
            int start = ((y + i) * Width + x) * 4;
            Buffer.BlockCopy(replay.Pixels, start, cut, start, (int)Math.Round(box.Width * Width) * 4);
        }
        Assert.Null(tracker.Update(cut, Width, Height));
        Assert.Null(tracker.Update(replay.Pixels, Width, Height));
    }

    [Fact]
    public void FollowsVisibleSelectionAndStopsOnLossIn100SyntheticReplays()
    {
        const int clips = 100;
        const int visible = clips * (VisibleFrames - 1); // Exclude the manually labeled starting frame.
        int started = 0, complete = 0, hits = 0, missed = 0, wrong = 0, falsePositives = 0;
        int activeAtLoss = 0, firstFrameClears = 0, reappeared = 0;
        double iouSum = 0, maxClearMs = 0;
        List<double> times = [];
        using var tracker = new TargetTracker();
        for (int seed = 0; seed < clips; seed++)
        {
            var replay = new SyntheticReplay(seed);
            var initial = replay.Render(0);
            bool active = tracker.Start(replay.Pixels, Width, Height, initial);
            if (active)
                started++;
            int clipHits = 0;
            for (int t = 1; t < VisibleFrames; t++)
            {
                var truth = replay.Render(t);
                long stamp = Stopwatch.GetTimestamp();
                Region? predicted = tracker.Update(replay.Pixels, Width, Height);
                if (active)
                    times.Add(Stopwatch.GetElapsedTime(stamp).TotalMilliseconds);
                active = predicted.HasValue;
                if (predicted is not { } found)
                {
                    missed++;
                    continue;
                }
                double iou = IntersectionOverUnion(found, truth);
                iouSum += iou;
                if (iou >= 0.50)
                {
                    clipHits++;
                    hits++;
                }
                else
                    wrong++;
            }
            if (clipHits == VisibleFrames - 1)
                complete++;
            else
                log.WriteLine($"Seed {seed}: {clipHits}/{VisibleFrames - 1} visible hits");

            if (active)
                activeAtLoss++;
            for (int offset = 0; offset < 5; offset++)
            {
                replay.Render(VisibleFrames + offset);
                long stamp = Stopwatch.GetTimestamp();
                var predicted = tracker.Update(replay.Pixels, Width, Height);
                double elapsed = Stopwatch.GetElapsedTime(stamp).TotalMilliseconds;
                if (predicted.HasValue)
                    falsePositives++;
                else if (active)
                {
                    maxClearMs = Math.Max(maxClearMs, offset * 1000.0 / Fps + elapsed);
                    if (offset == 0)
                        firstFrameClears++;
                    active = false;
                }
            }
            replay.Render(VisibleFrames + 5);
            if (tracker.Update(replay.Pixels, Width, Height).HasValue)
                reappeared++;
        }

        Assert.NotEmpty(times);
        times.Sort();
        double p95 = times[(int)Math.Ceiling(0.95 * times.Count) - 1];
        log.WriteLine($"Synthetic {Width}x{Height} @ {Fps}fps, started={started}/{clips}, all-visible-hits={complete}/{clips}");
        log.WriteLine($"Visible hits={hits}/{visible} ({(double)hits / visible:P2}), mean IoU incl. misses={iouSum / visible:F4}, wrong={wrong}, missed={missed}");
        log.WriteLine($"Invalid frames marked={falsePositives}/{clips * 5}, first-frame clears={firstFrameClears}/{activeAtLoss}, max clear={maxClearMs:F3}ms, relocks={reappeared}/{clips}");
        log.WriteLine($"Active updates n={times.Count}, mean={times.Average():F3}ms, p50={times[times.Count / 2]:F3}ms, p95={p95:F3}ms, max={times[^1]:F3}ms");
        Assert.True(complete >= 85 && hits >= visible * 0.85);
        Assert.Equal(0, falsePositives);
        Assert.Equal(0, reappeared);
        Assert.Equal(activeAtLoss, firstFrameClears);
        Assert.True(maxClearMs <= 300);
        Assert.True(p95 <= 1000.0 / Fps);
    }

    private static double IntersectionOverUnion(Region a, Region b)
    {
        double w = Math.Max(0, Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X));
        double h = Math.Max(0, Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y));
        return w * h / (a.Width * a.Height + b.Width * b.Height - w * h);
    }
}
