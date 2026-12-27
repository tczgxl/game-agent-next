using OpenCvSharp;

namespace GameAgent.Vision;

/// <summary>Checks an existing model proposal against explicit visual evidence on that same frame.</summary>
public static class AppearanceVerifier
{
    private enum Shape { Any, Round, Square, Rectangle }

    // OpenCV represents hue in half-degrees. The red interval wraps through zero.
    private readonly record struct Band(string Name, int Low, int High);
    private static readonly Band[] Bands =
    [
        new("红色", 173, 6), new("橙色", 7, 21), new("黄色", 22, 36),
        new("绿色", 37, 81), new("青色", 82, 96), new("蓝色", 97, 131),
        new("紫色", 132, 154), new("粉色", 155, 172)
    ];

    public static Region? Refine(string question, byte[] bgra, int width, int height, Region proposed)
    {
        if (string.IsNullOrWhiteSpace(question))
            return proposed;
        question = question.Replace("橘色", "橙色");
        var colors = Bands.Where(b => question.Contains(b.Name)).ToArray();
        if (colors.Length != 1 || IsAmbiguous(question, colors[0].Name))
            return proposed;
        if (bgra is null || width <= 0 || height <= 0 || bgra.Length % 4 != 0 ||
            (long)width * height != bgra.Length / 4 ||
            !(proposed.X >= 0 && proposed.Y >= 0 && proposed.Width > 0 && proposed.Height > 0 &&
              proposed.X + proposed.Width <= 1.00001 && proposed.Y + proposed.Height <= 1.00001))
            return null;

        var hint = new Rect((int)Math.Round(proposed.X * width), (int)Math.Round(proposed.Y * height),
            (int)Math.Round(proposed.Width * width), (int)Math.Round(proposed.Height * height));
        if (hint.Width < 1 || hint.Height < 1)
            return null;
        var bounds = SearchArea(hint, width, height);
        using var frame = Mat.FromPixelData(height, width, MatType.CV_8UC4, bgra);
        using var crop = frame.SubMat(bounds);
        using var hsv = new Mat();
        using var mask = new Mat();
        Cv2.CvtColor(crop, hsv, ColorConversionCodes.BGR2HSV);
        Threshold(hsv, colors[0], mask);
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Ellipse, new Size(3, 3));
        Cv2.MorphologyEx(mask, mask, MorphTypes.Close, kernel);

        // CComp keeps colored islands within outlined objects while excluding the empty holes.
        Cv2.FindContours(mask, out Point[][] contours, out var hierarchy,
            RetrievalModes.CComp, ContourApproximationModes.ApproxSimple);
        var shape = RequestedShape(question);
        Rect? match = null;
        for (int i = 0; i < contours.Length; i++)
        {
            if (hierarchy[i].Parent >= 0)
                continue;
            var contour = contours[i];
            var r = Cv2.BoundingRect(contour);
            if (r.Width < 10 || r.Height < 10 || r.X <= 0 || r.Y <= 0 ||
                r.Right >= bounds.Width || r.Bottom >= bounds.Height)
                continue;
            var box = new Rect(r.X + bounds.X, r.Y + bounds.Y, r.Width, r.Height);
            if (!NearProposal(box, hint) || !FitsShape(contour, shape, r))
                continue;
            using var support = mask.SubMat(r);
            if (Cv2.CountNonZero(support) < Area(r) * .07)
                continue;
            if (match is { } other)
            {
                if (!Concentric(other, box))
                    return null;
                if (Area(other) > Area(box))
                    continue;
            }
            match = box;
        }
        return match is { } found ? new Region((double)found.X / width, (double)found.Y / height,
            (double)found.Width / width, (double)found.Height / height) : null;
    }

    private static bool IsAmbiguous(string text, string color)
    {
        // Avoid guessing which object is described by a compound, negative or multicolor phrase.
        foreach (string prefix in new[] { "不是", "不要", "除了", "非", "红", "橙", "橘", "黄", "绿", "青", "蓝", "紫", "粉" })
            if (text.Contains(prefix + color))
                return true;
        return text.Contains("白色") || text.Contains("黑色") || text.Contains("灰色") || text.Contains("棕色");
    }

    private static Shape RequestedShape(string text)
    {
        bool round = text.Contains("圆形") || text.Contains("圆圈") || text.Contains("圆环") ||
            text.Contains("圆点") || text.Contains("圆盘");
        bool rect = text.Contains("长方形") || text.Contains("矩形");
        bool square = !rect && (text.Contains("方形") || text.Contains("方块"));
        if (round && (square || rect))
            return Shape.Any;
        return round ? Shape.Round : square ? Shape.Square : rect ? Shape.Rectangle : Shape.Any;
    }

    private static void Threshold(Mat hsv, Band band, Mat mask)
    {
        bool wraps = band.Low > band.High;
        Cv2.InRange(hsv, new Scalar(band.Low, 65, 55), new Scalar(wraps ? 179 : band.High, 255, 255), mask);
        if (wraps)
        {
            using var low = new Mat();
            Cv2.InRange(hsv, new Scalar(0, 65, 55), new Scalar(band.High, 255, 255), low);
            Cv2.BitwiseOr(mask, low, mask);
        }
    }

    private static bool FitsShape(Point[] contour, Shape shape, Rect bounds)
    {
        double area = Cv2.ContourArea(contour);
        if (area < Area(bounds) * .15)
            return false;
        if (shape == Shape.Any)
            return true;
        if (shape == Shape.Round)
        {
            // The enclosing disk rejects crescents and squares even when their bounds are square.
            Cv2.MinEnclosingCircle(contour, out _, out float radius);
            return area >= .80 * Math.PI * radius * radius;
        }
        var size = Cv2.MinAreaRect(contour).Size;
        return area >= size.Width * size.Height * .86 &&
            (shape == Shape.Rectangle || Math.Min(size.Width, size.Height) >= .8 * Math.Max(size.Width, size.Height));
    }

    private static Rect SearchArea(Rect hint, int width, int height)
    {
        int dx = Math.Max(6, 3 * hint.Width / 4), dy = Math.Max(6, 3 * hint.Height / 4);
        int x = Math.Max(0, hint.X - dx), y = Math.Max(0, hint.Y - dy);
        return new Rect(x, y, Math.Min(width, hint.Right + dx) - x, Math.Min(height, hint.Bottom + dy) - y);
    }

    private static double Area(Rect box) => (double)box.Width * box.Height;

    private static double Overlap(Rect a, Rect b) =>
        (double)Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X)) *
        Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y));

    private static bool NearProposal(Rect box, Rect hint) =>
        Area(box) >= .08 * Area(hint) && Area(box) <= 5 * Area(hint) &&
        Overlap(box, hint) >= .25 * Math.Min(Area(box), Area(hint));

    private static bool Concentric(Rect a, Rect b) =>
        Overlap(a, b) >= .90 * Math.Min(Area(a), Area(b)) &&
        Math.Abs(a.X + a.Right - b.X - b.Right) <= .30 * Math.Max(a.Width, b.Width) &&
        Math.Abs(a.Y + a.Bottom - b.Y - b.Bottom) <= .30 * Math.Max(a.Height, b.Height);
}
