using GameAgent.Vision;

namespace GameAgent.Session;

public enum LightReading { Waiting, Candidate, Confirmed, Reverted, Lost }

/// <summary>
/// Watches a fixed, player-selected button. Brightness changes can break optical flow.
/// The caller owns the selection and must invalidate it on a window or selection change.
/// No pixels outside these sparse luminance samples are retained.
/// </summary>
public sealed class LightWatch
{
    private const int Inside = 16 * 10, Ring = 4 * 10, Scene = 10 * 6;
    private const int MaxGapMs = 1200;
    private readonly byte[] baseline = new byte[Inside + Ring + Scene];
    private Region anchor;
    private int width, height, count;
    private long last, since;
    private bool lit;
    private LightReading reading;

    public void Reset()
    {
        width = height = count = 0;
        lit = false;
        reading = LightReading.Waiting;
        anchor = default;
        Array.Clear(baseline);
    }

    private static bool Valid(Frame f) => f.Width > 0 && f.Height > 0 && f.Bgra is { } data &&
        data.Length % 4 == 0 && (long)f.Width * f.Height == data.Length / 4;

    public bool Arm(Frame frame, Region box)
    {
        Reset();
        if (!Valid(frame) || !TrackingSession.Valid(box) ||
            box.Width * frame.Width < 8 || box.Height * frame.Height < 8) return false;
        anchor = box;
        width = frame.Width;
        height = frame.Height;
        last = frame.Timestamp;
        Sample(frame, baseline);
        return true;
    }

    private bool SameButton(Region r) => TrackingSession.Valid(r) &&
        Math.Abs(r.Width - anchor.Width) <= anchor.Width * .12 &&
        Math.Abs(r.Height - anchor.Height) <= anchor.Height * .12 &&
        Math.Abs(r.X - anchor.X + (r.Width - anchor.Width) / 2) <= Math.Max(anchor.Width * .08, 2d / width) &&
        Math.Abs(r.Y - anchor.Y + (r.Height - anchor.Height) / 2) <= Math.Max(anchor.Height * .08, 2d / height);

    public LightReading Observe(Frame frame, Region? box)
    {
        if (width == 0 || box is not { } r || !SameButton(r) || !Valid(frame) ||
            frame.Width != width || frame.Height != height ||
            frame.Timestamp < last || (ulong)(frame.Timestamp - last) > MaxGapMs)
            return Lose();
        if (frame.Timestamp == last) return reading == LightReading.Reverted ? LightReading.Waiting : reading;
        last = frame.Timestamp;

        Span<byte> sample = stackalloc byte[Inside + Ring + Scene];
        Sample(frame, sample);
        return reading = Evaluate(sample);
    }

    private LightReading Evaluate(ReadOnlySpan<byte> sample)
    {
        // Compare the local surround and wider scene independently. Both must support
        // a *local* rise. Flash, fade and camera exposure changes are not button events.
        int nearby = Reference(sample, Inside, Ring, out bool moved);
        int global = Reference(sample, Inside + Ring, Scene, out bool cut);
        if (moved || cut) return Lose();
        int offset = Math.Max(0, Math.Max(nearby, global));
        int brighter = 0, total = 0, minimum = 255, maximum = 0, oldMin = 255, oldMax = 0;
        for (int i = 0; i < Inside; i++)
        {
            int delta = sample[i] - baseline[i];
            if (delta >= 30 + offset) brighter++;
            total += delta;
            minimum = Math.Min(minimum, sample[i]);
            maximum = Math.Max(maximum, sample[i]);
            oldMin = Math.Min(oldMin, baseline[i]);
            oldMax = Math.Max(oldMax, baseline[i]);
        }

        bool exposure = Math.Abs(global) > 12 && Math.Abs(nearby) > 12;
        if (!exposure && maximum - minimum < 8)
        {
            // A disappearing dark button can expose a bright, featureless panel.
            int vanished = 0;
            for (int i = Inside; i < Inside + Ring; i++)
                if (Math.Abs(sample[i] - minimum) < 8 && Math.Abs(baseline[i] - oldMin) >= 24) vanished++;
            if (oldMax - oldMin > 50 || vanished >= Ring * 3 / 4) return Lose();
        }

        bool bright = brighter >= Inside * .55 && total >= (26 + offset) * Inside;
        if (exposure || (lit ? total > 12 * Inside : !bright))
        {
            count = 0;
            return !exposure && lit && bright ? LightReading.Confirmed : LightReading.Waiting;
        }

        if (count++ == 0) since = last;
        if (!lit && (count < 3 || last - since < 300)) return LightReading.Candidate;
        // Withhold a delayed notification immediately, but require stable darkness to re-arm.
        if (lit && (count < 2 || last - since < 150)) return LightReading.Waiting;
        count = 0;
        lit = !lit;
        return lit ? LightReading.Confirmed : LightReading.Reverted;
    }

    private LightReading Lose()
    {
        Reset();
        return LightReading.Lost;
    }

    private int Reference(ReadOnlySpan<byte> sample, int start, int size, out bool changed)
    {
        Span<int> differences = stackalloc int[size];
        for (int i = 0; i < size; i++) differences[i] = sample[start + i] - baseline[start + i];
        differences.Sort();
        int shift = differences[size / 2], inconsistent = 0;
        foreach (int delta in differences)
            if (Math.Abs(delta - shift) > 40) inconsistent++;
        changed = inconsistent * 5 >= size * 2;
        return shift;
    }

    private static byte Light(Frame f, double x, double y)
    {
        int px = Math.Clamp((int)(x * f.Width), 0, f.Width - 1);
        int py = Math.Clamp((int)(y * f.Height), 0, f.Height - 1);
        int i = (py * f.Width + px) * 4;
        return (byte)((f.Bgra[i] * 19 + f.Bgra[i + 1] * 183 + f.Bgra[i + 2] * 54) >> 8);
    }

    private void Sample(Frame frame, Span<byte> values)
    {
        var (x, y, w, h) = anchor;
        int i = 0;
        for (int row = 0; row < 10; row++)
            for (int col = 0; col < 16; col++)
                values[i++] = Light(frame, x + w * (.1 + .8 * (col + .5) / 16), y + h * (.1 + .8 * (row + .5) / 10));

        // At a screen edge use the opposite strip rather than sampling inside the button.
        double left = x - Math.Min(.035, w * .2), right = x + w + Math.Min(.035, w * .2);
        double top = y - Math.Min(.05, h * .2), bottom = y + h + Math.Min(.05, h * .2);
        for (int p = 0; p < 10; p++)
        {
            double u = x + w * (p + .5) / 10, v = y + h * (p + .5) / 10;
            byte above = Light(frame, u, top >= 0 ? top : bottom);
            byte below = Light(frame, u, bottom < 1 ? bottom : top);
            byte before = Light(frame, left >= 0 ? left : right, v);
            byte after = Light(frame, right < 1 ? right : left, v);
            values[i++] = top < 0 && bottom >= 1 ? before : above;
            values[i++] = top < 0 && bottom >= 1 ? after : below;
            values[i++] = left < 0 && right >= 1 ? above : before;
            values[i++] = left < 0 && right >= 1 ? below : after;
        }
        for (int row = 0; row < 6; row++)
            for (int col = 0; col < 10; col++)
            {
                double u = (col + .5) / 10, v = (row + .5) / 6;
                // Never let a large button supply evidence of a global exposure change.
                values[i] = u >= x && u <= x + w && v >= y && v <= y + h
                    ? values[Inside + i % Ring] : Light(frame, u, v);
                i++;
            }
    }
}
