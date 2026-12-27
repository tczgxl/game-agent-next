using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameAgent.Desktop;

/// <summary>Self-drawn, immutable frames. No input handlers or external data source.</summary>
internal sealed class WatchPractice
{
    private const int Width = 640, Height = 360;
    private static readonly Rect Pad = new(40, 234, 560, 86);
    internal static Region Button { get; } = new(Pad.X / Width, Pad.Y / Height, Pad.Width / Width, Pad.Height / Height);
    private static readonly Typeface Face = new(new FontFamily("Microsoft YaHei UI, Segoe UI"),
        FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private Frame? last;
    private bool glowing;
    private int remaining;

    internal Frame At(long timestamp, bool lit, int oxygen)
    {
        oxygen = Math.Clamp(oxygen, 0, 100);
        if (last != null && glowing == lit && remaining == oxygen) return last with { Timestamp = timestamp };

        static SolidColorBrush Ink(int rgb) => new(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        var white = Ink(0xEDF7FF);
        var mint = Ink(0x67EDD4);
        var shade = Ink(0x092F37);
        var muted = Ink(0xA3BBCE);
        var visual = new DrawingVisual();
        using (var d = visual.RenderOpen())
        {
            void Write(string content, double size, Brush brush, double x, double y, bool right = false)
            {
                var text = new FormattedText(content, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    Face, size, brush, 1);
                d.DrawText(text, new Point(right ? x - text.Width : x, y));
            }
            d.DrawRectangle(new LinearGradientBrush(Ink(0x112A40).Color, Ink(0x0A1523).Color, 78),
                null, new Rect(0, 0, Width, Height));
            d.DrawRoundedRectangle(Ink(0x154849), null, new Rect(40, 26, 42, 42), 12, 12);
            d.DrawRoundedRectangle(mint, null, new Rect(57, 34, 8, 26), 2, 2);
            d.DrawRoundedRectangle(mint, null, new Rect(48, 43, 26, 8), 2, 2);
            Write("补给站", 30, white, 96, 24);
            d.DrawRoundedRectangle(Ink(0x1F3A50), null, new Rect(474, 26, 126, 42), 21, 21);
            Write("模拟练习", 22, Ink(0xABC9E7), 493, 31);
            d.DrawLine(new Pen(Ink(0x284259), 2), new Point(40, 90), new Point(600, 90));
            Write("氧气储量", 27, white, 40, 130);
            var level = oxygen <= 20 ? Ink(0xFFC182) : mint;
            Write(oxygen + "%", 54, level, 600, 102, right: true);
            for (int i = 0; i < 20; i++)
            {
                var segment = new Rect(40 + i * 28.25, 185, 23.25, 16);
                d.DrawRoundedRectangle(Ink(0x294255), null, segment, 4, 4);
                int amount = Math.Clamp(oxygen - i * 5, 0, 5);
                if (amount > 0)
                {
                    segment.Width *= amount / 5d;
                    d.DrawRoundedRectangle(level, null, segment, 4, 4);
                }
            }
            var text = lit ? shade : muted;
            d.DrawRoundedRectangle(lit ? mint : Ink(0x21384C), new Pen(lit ? Ink(0xA9FFF2) : Ink(0x365267), 2),
                Pad, 16, 16);
            d.DrawEllipse(null, new Pen(text, 3), new Point(90, 277), 21, 21);
            d.DrawGeometry(null, new Pen(text, 3.5), Geometry.Parse("M90,264 L90,290 M77,277 L103,277"));
            Write("补充氧气", 31, text, 129, 254);
            d.DrawEllipse(text, null, new Point(468, 277), 6, 6);
            Write(lit ? "已点亮" : "未就绪", 25, text, 489, 259);
        }
        var bitmap = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var bytes = new byte[Width * Height * 4];
        bitmap.CopyPixels(bytes, Width * 4, 0);
        glowing = lit;
        remaining = oxygen;
        return last = new Frame(bytes, Width, Height, timestamp);
    }
}
