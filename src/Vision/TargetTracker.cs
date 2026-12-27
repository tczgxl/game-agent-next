using OpenCvSharp;

namespace GameAgent.Vision;

/// <summary>Tracks one user-selected patch. A rejected frame permanently drops the selection.</summary>
public sealed class TargetTracker : ITargetTracker
{
    private const int MinSide = 20;
    private const int MinPoints = 5;
    private Session? _session;
    private bool _disposed;

    public bool Start(byte[] bgra, int width, int height, Region box)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Reset();
        if (!IsFrame(bgra, width, height) ||
            !(box.X >= 0 && box.Y >= 0 && box.Width > 0 && box.Height > 0 &&
              box.X + box.Width <= 1.000000001 && box.Y + box.Height <= 1.000000001))
            return false;

        int x = (int)Math.Round(box.X * width), y = (int)Math.Round(box.Y * height);
        var pixels = new Rect(x, y, (int)Math.Round((box.X + box.Width) * width) - x,
            (int)Math.Round((box.Y + box.Height) * height) - y);
        if (pixels.Width < MinSide || pixels.Height < MinSide)
            return false;

        using var frame = Mat.FromPixelData(height, width, MatType.CV_8UC4, bgra);
        var session = new Session(pixels);
        try
        {
            if (!session.Initialize(frame))
                return false;
            _session = session;
            return true;
        }
        finally
        {
            if (_session is null)
                session.Dispose();
        }
    }

    public Region? Update(byte[] bgra, int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_session is null)
            return null;

        Region? result = null;
        try
        {
            if (!IsFrame(bgra, width, height))
                return null;
            using var frame = Mat.FromPixelData(height, width, MatType.CV_8UC4, bgra);
            result = _session.Advance(frame);
            return result;
        }
        finally
        {
            if (result is null)
                Reset();
        }
    }

    private static bool IsFrame(byte[]? data, int width, int height) =>
        data is not null && width > 0 && height > 0 &&
        data.Length % 4 == 0 && (long)width * height == data.Length / 4;

    public void Reset()
    {
        _session?.Dispose();
        _session = null;
    }

    public void Dispose()
    {
        Reset();
        _disposed = true;
    }

    private sealed class Session(Rect selection) : IDisposable
    {
        // No Mat that aliases the caller's array survives Start or Update.
        private Mat _gray = new(), _next = new();
        private Mat _scene = new(), _nextScene = new();
        private readonly Mat _template = new(), _colors = new();
        private Rect _box = selection;
        private Point2f[] _points = [];

        public bool Initialize(Mat frame)
        {
            Prepare(frame, _gray, _scene);
            if (!FindCorners(_gray, _box))
                return false;
            using var patch = _gray.SubMat(Interior(_box));
            patch.CopyTo(_template);
            SampleColors(frame, _box, _colors);
            return true;
        }

        public Region? Advance(Mat frame)
        {
            if (frame.Size() != _gray.Size())
                return null;

            Prepare(frame, _next, _nextScene);
            if (Cv2.Norm(_scene, _nextScene, NormTypes.L1) > 46 * _scene.Total())
                return null;

            var prediction = Predict();
            if (prediction is null || !Verify(frame, prediction.Value, out var box) || !FindCorners(_next, box))
                return null;

            _box = box;
            (_gray, _next) = (_next, _gray);
            (_scene, _nextScene) = (_nextScene, _scene);
            return new Region((double)box.X / frame.Width, (double)box.Y / frame.Height,
                (double)box.Width / frame.Width, (double)box.Height / frame.Height);
        }

        private static void Prepare(Mat frame, Mat gray, Mat scene)
        {
            Cv2.CvtColor(frame, gray, ColorConversionCodes.BGRA2GRAY);
            Cv2.Resize(gray, scene, new Size(32, 18), interpolation: InterpolationFlags.Area);
        }

        // Keep background near the edge of a hand-drawn selection out of the model.
        private static Rect Interior(Rect box)
        {
            int x = box.Width / 10, y = box.Height / 10;
            return new Rect(box.X + x, box.Y + y, box.Width - 2 * x, box.Height - 2 * y);
        }

        private bool FindCorners(Mat gray, Rect box)
        {
            var inner = Interior(box);
            using var patch = gray.SubMat(inner);
            using var noMask = new Mat();
            _points = Cv2.GoodFeaturesToTrack(patch, 64, 0.015, 3, noMask, 3, false, 0.04);
            if (_points.Length < MinPoints)
                return false;
            for (int i = 0; i < _points.Length; i++)
                _points[i] = new Point2f(_points[i].X + inner.X, _points[i].Y + inner.Y);
            return true;
        }

        private Rect? Predict()
        {
            int maxStep = Math.Clamp(Math.Min(_box.Width, _box.Height) * 2 / 3, 14, 80);
            var search = Expand(_box, maxStep + 16, _gray.Size());
            using var before = _gray.SubMat(search);
            using var after = _next.SubMat(search);
            var source = _points.Select(p => new Point2f(p.X - search.X, p.Y - search.Y)).ToArray();
            Point2f[] forward = [], backward = [];
            var window = new Size(17, 17);
            Cv2.CalcOpticalFlowPyrLK(before, after, source, ref forward, out var ok, out var error, window, 3);
            Cv2.CalcOpticalFlowPyrLK(after, before, forward, ref backward, out var backOk, out _, window, 3);

            // Discard tracks that cannot return to their starting corner within 1.5 px.
            var from = new List<Point2f>();
            var to = new List<Point2f>();
            for (int i = 0; i < source.Length; i++)
            {
                float dx = backward[i].X - source[i].X, dy = backward[i].Y - source[i].Y;
                if (ok[i] != 0 && backOk[i] != 0 && error[i] < 32 && dx * dx + dy * dy <= 2.25)
                {
                    from.Add(source[i]);
                    to.Add(forward[i]);
                }
            }

            int required = Math.Max(MinPoints, (source.Length + 1) / 2);
            if (from.Count < required)
                return null;
            using var src = InputArray.Create(from);
            using var dst = InputArray.Create(to);
            using var inliers = new Mat();
            using var affine = Cv2.EstimateAffinePartial2D(src, dst, inliers, ransacReprojThreshold: 2);
            if (affine is null || affine.Empty() || Cv2.CountNonZero(inliers) < required)
                return null;

            double cx = _box.X - search.X + _box.Width * 0.5, cy = _box.Y - search.Y + _box.Height * 0.5;
            double a = affine.At<double>(0, 0), b = affine.At<double>(1, 0);
            double scale = Math.Sqrt(a * a + b * b);
            double x = a * cx - b * cy + affine.At<double>(0, 2);
            double y = b * cx + a * cy + affine.At<double>(1, 2);
            if (!(scale is >= 0.85 and <= 1.15 && Math.Abs(x - cx) <= maxStep && Math.Abs(y - cy) <= maxStep))
                return null;

            int w = (int)Math.Round(_box.Width * scale), h = (int)Math.Round(_box.Height * scale);
            var candidate = new Rect(search.X + (int)Math.Round(x - w * 0.5),
                search.Y + (int)Math.Round(y - h * 0.5), w, h);
            return w >= MinSide && h >= MinSide && Inside(candidate, _next.Size()) ? candidate : null;
        }

        private bool Verify(Mat frame, Rect predicted, out Rect box)
        {
            // Only refine a motion-supported location. Never search the full screen for a replacement.
            box = predicted;
            var inner = Interior(predicted);
            var area = Expand(inner, 3, frame.Size());
            using var search = _next.SubMat(area);
            using var scaled = new Mat();
            using var scores = new Mat();
            Cv2.Resize(_template, scaled, new Size(inner.Width, inner.Height));
            Cv2.MatchTemplate(search, scaled, scores, TemplateMatchModes.CCoeffNormed);
            Cv2.MinMaxLoc(scores, out _, out double score, out _, out var peak);
            if (!(score >= 0.70))
                return false;
            box.X += area.X + peak.X - inner.X;
            box.Y += area.Y + peak.Y - inner.Y;
            if (!Inside(box, frame.Size()))
                return false;

            // Grayscale correlation alone can accept a differently colored lookalike or a partial cover.
            using var colors = new Mat();
            SampleColors(frame, box, colors);
            using var difference = new Mat();
            Cv2.Absdiff(_colors, colors, difference);
            if (Cv2.Norm(difference, NormTypes.L1) > 30 * 3 * 20 * 20)
                return false;
            for (int y = 0; y < 20; y += 10)
                for (int x = 0; x < 20; x += 10)
                {
                    using var quadrant = difference.SubMat(new Rect(x, y, 10, 10));
                    if (Cv2.Norm(quadrant, NormTypes.L1) > 48 * 3 * 10 * 10)
                        return false;
                }
            return true;
        }

        private static void SampleColors(Mat frame, Rect box, Mat colors)
        {
            using var patch = frame.SubMat(Interior(box));
            using var small = new Mat();
            Cv2.Resize(patch, small, new Size(20, 20), interpolation: InterpolationFlags.Area);
            Cv2.CvtColor(small, colors, ColorConversionCodes.BGRA2BGR);
        }

        private static bool Inside(Rect box, Size bounds) =>
            box.X >= 0 && box.Y >= 0 && box.Right <= bounds.Width && box.Bottom <= bounds.Height;

        private static Rect Expand(Rect box, int padding, Size bounds)
        {
            int x = Math.Max(0, box.X - padding), y = Math.Max(0, box.Y - padding);
            return new Rect(x, y, Math.Min(bounds.Width, box.Right + padding) - x,
                Math.Min(bounds.Height, box.Bottom + padding) - y);
        }

        public void Dispose()
        {
            _gray.Dispose();
            _next.Dispose();
            _scene.Dispose();
            _nextScene.Dispose();
            _template.Dispose();
            _colors.Dispose();
        }
    }
}
