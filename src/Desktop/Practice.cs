using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameAgent.Desktop;

// A deterministic source, not a simulated model reply. The marker is driven by real tracking.
internal sealed class Practice
{
    public const int Width = 960, Height = 540;
    private readonly byte[] sky;
    private readonly byte[] beacon;
    private int frame;
    private const int Size = 86;

    public Practice()
    {
        static Brush ColorOf(string rgb) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(rgb));
        var visual = new DrawingVisual();
        using (var d = visual.RenderOpen())
        {
            var rect = new Rect(0, 0, Width, Height);
            d.DrawRectangle(new LinearGradientBrush(Color.FromRgb(9, 22, 45), Color.FromRgb(52, 100, 122), 90), null, rect);
            var rng = new Random(71);
            for (int i = 0; i < 214; i++)
            {
                double r = .45 + rng.NextDouble() * 1.1;
                d.DrawEllipse(ColorOf(i % 4 == 0 ? "#74E2DE" : "#7F99BA"), null, new(rng.Next(Width), rng.Next(Height - 140)), r, r);
            }
            d.DrawEllipse(ColorOf("#FFCC99"), null, new(742, 129), 54, 54);
            d.DrawEllipse(ColorOf("#214361"), null, new(728, 115), 49, 49);
            d.DrawGeometry(ColorOf("#1F415D"), null, Geometry.Parse("M0,342 L141,228 280,386 339,325 380,358 510,250 606,343 760,229 960,389 960,540 0,540 Z"));
            d.DrawGeometry(ColorOf("#112C40"), null, Geometry.Parse("M0,376 L195,297 377,436 567,370 650,402 887,296 960,334 960,540 0,540 Z"));
            d.DrawGeometry(ColorOf("#0E2135"), null, Geometry.Parse("M0,469 L86,444 260,469 489,429 689,469 960,411 960,540 0,540 Z"));
            var ring = new Pen(ColorOf("#388493"), 1.5);
            for (int i = 1; i <= 3; i++) d.DrawEllipse(null, ring, new(165, 430), i * 27, i * 9);
            d.DrawLine(new Pen(ColorOf("#7AC0CD"), 4), new(165, 426), new(165, 375));
            d.DrawEllipse(ColorOf("#62E4CB"), null, new(165, 375), 6, 6);
        }
        sky = Pixels(visual, Width, Height);
        using (var d = visual.RenderOpen())
        {
            var center = new Point(43, 43);
            d.DrawEllipse(ColorOf("#121C2A"), new Pen(ColorOf("#FFC67C"), 3), center, 39, 39);
            d.DrawEllipse(ColorOf("#FF7447"), null, center, 32, 32);
            d.DrawGeometry(ColorOf("#391F37"), null, Geometry.Parse("M43,13 L66,60 43,49 20,60 Z"));
            d.DrawGeometry(ColorOf("#FFEBBF"), null, Geometry.Parse("M43,23 L54,47 43,41 32,47 Z"));
            for (int i = 0; i < 8; i++)
            {
                double a = Math.PI * i / 4;
                d.DrawEllipse(Brushes.White, null, new(43 + Math.Sin(a) * 35, 43 + Math.Cos(a) * 35), 2, 2);
            }
        }
        beacon = Pixels(visual, Size, Size);
    }
    private static byte[] Pixels(Visual visual, int w, int h)
    {
        var map = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        map.Render(visual);
        byte[] data = new byte[w * h * 4]; map.CopyPixels(data, w * 4, 0); return data;
    }
    public Frame Next(out Region position, bool occluded = false)
    {
        int x = (int)(434 + 285 * Math.Sin(frame * .027)), y = (int)(186 + 65 * Math.Sin(frame * .053));
        position = new((double)x / Width, (double)y / Height, (double)Size / Width, (double)Size / Height);
        var data = (byte[])sky.Clone();
        if (!occluded)
            for (int v = 0; v < Size; v++)
                for (int u = 0; u < Size; u++)
                {
                    int a = (v * Size + u) * 4, b = ((y + v) * Width + x + u) * 4;
                    if (beacon[a + 3] > 128) Buffer.BlockCopy(beacon, a, data, b, 4);
                }
        frame++;
        return new(data, Width, Height, Environment.TickCount64);
    }
}
