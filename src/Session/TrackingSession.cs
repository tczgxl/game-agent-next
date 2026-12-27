using GameAgent.Vision;

namespace GameAgent.Session;

/// <summary>Pixels are owned by the frame. No code may recycle or mutate the buffer after submission.</summary>
public sealed record Frame(byte[] Bgra, int Width, int Height, long Timestamp);
public sealed record Scene(Frame? Latest, Frame? Previous, Region? Target, long Generation);

public interface IFrameSource : IDisposable
{
    event Action<Frame>? Captured;
    event Action<string>? Lost;
    void Start();
}

public interface IOverlayRenderer
{
    void Render(Region? target, string caption);
    void Clear();
}

public sealed class TrackingSession(ITargetTracker tracker) : IDisposable
{
    private readonly Lock gate = new();
    private Frame? current, previous, key;
    private Region? target;
    private long generation;
    private bool disposed;
    private Scene? pending;
    private readonly List<ReplayFrame> trail = [];
    private long trailBytes;
    private bool compact;

    // Only while a question is in flight. Bound retained BGRA to 96 MiB.
    public Scene BeginQuestion(bool compactReplay = false)
    {
        lock (gate)
        {
            trail.Clear();
            trailBytes = 0;
            compact = compactReplay;
            return pending = Snapshot();
        }
    }

    public void EndQuestion(Scene request)
    {
        lock (gate)
        {
            if (!ReferenceEquals(pending, request)) return;
            pending = null;
            trail.Clear();
        }
    }

    public bool Ground(Scene request, Region box)
    {
        lock (gate)
        {
            if (!ReferenceEquals(pending, request) || disposed || request.Generation != generation ||
                request.Latest is not { } source || !Valid(box)) return false;
            if (trail.Count == 0) return Mark(request, box);
            // Apply the late model coordinates to the original frame, then follow motion up to now.
            var follow = trail.ToArray();
            StopTracking();
            if (!tracker.Start(source.Bgra, source.Width, source.Height, box)) return false;
            byte[]? scratch = null;
            byte[] pixels = source.Bgra;
            foreach (var next in follow)
            {
                pixels = next.Restore(pixels, ref scratch);
                target = tracker.Update(pixels, source.Width, source.Height);
                if (target == null) return false;
            }
            return true;
        }
    }

    public Scene Snapshot()
    {
        lock (gate) return new(current, previous, target, generation);
    }

    // All state transitions, including manual correction, invalidate obsolete model coordinates.
    public bool Push(Frame frame)
    {
        lock (gate)
        {
            if (disposed || current is not null && frame.Timestamp < current.Timestamp) return false;
            if (frame.Width < 2 || frame.Height < 2 ||
                (long)frame.Width * frame.Height * 4 != frame.Bgra.Length) return false;
            bool discontinuity = current is not null &&
                (current.Width != frame.Width || current.Height != frame.Height ||
                 frame.Timestamp - current.Timestamp > 600 || Difference(current, frame) > 60);
            if (discontinuity)
            {
                StopTracking();
                previous = key = null;
            }
            if (target is not null)
            {
                target = tracker.Update(frame.Bgra, frame.Width, frame.Height);
                if (target is null) StopTracking();
            }
            if (key is null || frame.Timestamp - key.Timestamp >= 800 && Difference(key, frame) > 12)
            {
                previous = key;
                key = frame;
            }
            if (previous is not null && frame.Timestamp - previous.Timestamp > 12000) previous = null;
            if (pending is not null && pending.Generation == generation && pending.Latest is { } start)
            {
                if (compact && (trail.Count >= 300 || frame.Timestamp - start.Timestamp > 20000))
                    EndQuestion(pending);
                else
                {
                    var next = compact && current != null && current.Bgra.Length == frame.Bgra.Length
                        ? ReplayFrame.Capture(current.Bgra, frame.Bgra) : new ReplayFrame(frame.Bgra, null);
                    if (trailBytes + next.Size > 96 * 1024 * 1024) EndQuestion(pending);
                    else { trail.Add(next); trailBytes += next.Size; }
                }
            }
            current = frame;
            return true;
        }
    }

    public bool Mark(Scene request, Region box)
    {
        lock (gate)
        {
            if (disposed || current is null || request.Latest is not { } source ||
                request.Generation != generation || !Valid(box) ||
                source.Width != current.Width || source.Height != current.Height ||
                current.Timestamp - source.Timestamp > 20000) return false;
            if (current != source && (Difference(source, current) > 26 ||
                                      Difference(source, current, box) > 30)) return false;
            StopTracking();
            if (!tracker.Start(current.Bgra, current.Width, current.Height, box)) return false;
            target = box;
            return true;
        }
    }

    public void Clear(bool forgetFrames = false)
    {
        lock (gate)
        {
            if (disposed) return;
            StopTracking();
            if (forgetFrames) previous = current = key = null;
        }
    }

    private void StopTracking()
    {
        if (pending is not null) EndQuestion(pending);
        generation++;
        target = null;
        tracker.Reset();
    }

    public static bool Valid(Region b) => b is { X: >= 0, Y: >= 0, Width: >= 0.012, Height: >= 0.012 }
        && b.X + b.Width <= 1.00001 && b.Y + b.Height <= 1.00001 && b.Width * b.Height < .80;

    private static double Difference(Frame a, Frame b, Region? area = null)
    {
        var r = area ?? new Region(0, 0, 1, 1);
        long total = 0;
        for (int y = 0; y < 12; y++)
            for (int x = 0; x < 20; x++)
            {
                int p = Math.Clamp((int)((r.X + (x + .5) * r.Width / 20) * a.Width), 0, a.Width - 1);
                int q = Math.Clamp((int)((r.Y + (y + .5) * r.Height / 12) * a.Height), 0, a.Height - 1);
                int offset = (p + q * a.Width) * 4;
                for (int c = 0; c < 3; c++) total += Math.Abs(a.Bgra[offset + c] - b.Bgra[offset + c]);
            }
        return total / 720.0;
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            target = null;
            trail.Clear();
            pending = null;
            current = previous = key = null;
            tracker.Dispose();
        }
    }
}
