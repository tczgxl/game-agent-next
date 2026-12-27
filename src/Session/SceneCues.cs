namespace GameAgent.Session;

/// <summary>Detect a large visual change that settles. Feed fresh foreground frames at 2–4 Hz.</summary>
public sealed class SceneCues
{
    private const int Columns = 16, Rows = 9, Tiles = Columns * Rows;
    private const int MaxGapMs = 1200, SettleMs = 2500;
    private readonly byte[] baseline = new byte[Tiles * 3], candidate = new byte[Tiles * 3];
    private int width, height;
    private long lastAt, baselineAt, candidateAt;
    private bool ready, pending;

    public void Reset()
    {
        width = height = 0;
        ready = pending = false;
        Array.Clear(baseline);
        Array.Clear(candidate);
    }

    public bool Observe(Frame frame)
    {
        if (frame.Width < 2 || frame.Height < 2 || (long)frame.Width * frame.Height * 4 != frame.Bgra.Length)
        {
            Reset();
            return false;
        }
        long now = frame.Timestamp;
        if (width != frame.Width || height != frame.Height || now < lastAt || now - lastAt > MaxGapMs)
            Reset();
        else if (now == lastAt) return false;

        width = frame.Width;
        height = frame.Height;
        lastAt = now;
        Span<byte> sample = stackalloc byte[Tiles * 3];
        if (!SampleVisible(frame, sample))
        {
            // Look past black loading screens without treating them as new locations.
            pending = false;
            return false;
        }

        if (!ready || ChangedTiles(baseline, sample, 42) < Tiles * .35)
        {
            // Follow gradual lighting drift, but don't move the reference during a cut.
            if (!ready || now - baselineAt >= 1000)
            {
                sample.CopyTo(baseline);
                baselineAt = now;
                ready = true;
            }
            pending = false;
            return false;
        }

        // Compare to the start of the settling period so slow camera motion still resets it.
        if (!pending || ChangedTiles(candidate, sample, 24) > Tiles * .15)
        {
            sample.CopyTo(candidate);
            candidateAt = now;
            pending = true;
            return false;
        }
        if (now - candidateAt < SettleMs) return false;
        sample.CopyTo(baseline);
        baselineAt = now;
        pending = false;
        return true;
    }

    private static int ChangedTiles(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, int threshold)
    {
        int changed = 0;
        for (int i = 0; i < a.Length; i += 3)
        {
            int distance = Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) +
                Math.Abs(a[i + 2] - b[i + 2]);
            if (distance >= threshold * 3) changed++;
        }
        return changed;
    }

    // Average four samples per tile. No frame references or full-resolution scans.
    private static bool SampleVisible(Frame frame, Span<byte> sample)
    {
        int light = 0, i = 0;
        for (int y = 0; y < Rows; y++)
        for (int x = 0; x < Columns; x++)
        {
            int b = 0, g = 0, r = 0;
            for (int dy = 1; dy <= 3; dy += 2)
            for (int dx = 1; dx <= 3; dx += 2)
            {
                int u = (int)((4L * x + dx) * frame.Width / (4 * Columns));
                int v = (int)((4L * y + dy) * frame.Height / (4 * Rows));
                int p = (v * frame.Width + u) * 4;
                b += frame.Bgra[p];
                g += frame.Bgra[p + 1];
                r += frame.Bgra[p + 2];
            }
            sample[i++] = (byte)(b / 4);
            sample[i++] = (byte)(g / 4);
            sample[i++] = (byte)(r / 4);
            light += b + g * 6 + r * 3;
        }
        return light >= Tiles * 4 * 10 * 18;
    }
}
