using System.Globalization;
using System.Windows;
using System.Windows.Media;
using GameAgent.Session;

namespace GameAgent.Desktop;

internal enum MarkStyle { Auto, Circle, Button, Arrow }

internal sealed record MarkNote(MarkStyle Style, string Text)
{
    internal static MarkNote Infer(string query, string answer)
    {
        if (!Callout.RequestsLabel(query))
        {
            if (query.Contains("箭头") || query.Contains("arrow", StringComparison.OrdinalIgnoreCase))
                return new(MarkStyle.Arrow, "");
            if (query.Contains('圈') || query.Contains("circle", StringComparison.OrdinalIgnoreCase))
                return new(MarkStyle.Circle, "");
        }
        return Callout.Message(query, answer) is { } message ? new(MarkStyle.Button, message) : new(MarkStyle.Auto, "");
    }
}

/// <summary>Frozen resources shared by the preview and the click-through surface.</summary>
internal sealed class MarkTheme
{
    internal static readonly MarkTheme Night = new(0xFFFFFF, 0x111111, 0x191919, 0xC4C4C4, 0x535353);
    internal static readonly MarkTheme Day = new(0x171717, 0xFFFFFF, 0xFFFFFF, 0x606060, 0xD6D6D6);
    internal readonly SolidColorBrush Ink, Paper, Secondary, Hairline;
    internal readonly Pen Stroke, Edge, Border, Leader;

    private static SolidColorBrush Brush(int rgb, byte alpha = 255)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    internal static Pen Line(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    private MarkTheme(int ink, int rim, int paper, int secondary, int hairline)
    {
        Ink = Brush(ink);
        Paper = Brush(paper, 249);
        Secondary = Brush(secondary);
        Hairline = Brush(hairline);
        var outline = Brush(rim);
        Stroke = Line(Ink, 2);
        Edge = Line(outline, 4);
        Border = Line(Ink, 1.25);
        Leader = Line(outline, 3);
    }
}

internal sealed class StickyNote
{
    private static readonly Typeface Face = new(new FontFamily("Microsoft YaHei UI, Segoe UI"),
        FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private readonly FormattedText label;
    internal readonly MarkTheme Theme;
    internal readonly double Dpi;

    internal StickyNote(string message, MarkTheme theme, double dpi)
    {
        Theme = theme;
        Dpi = dpi;
        label = new(Callout.Compact(message), CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight, Face, 14, theme.Ink, dpi);
    }

    // Only draw when there is space for the whole note, outside the target and caption.
    internal void Draw(DrawingContext dc, Rect bounds, Rect target)
    {
        double w = Math.Ceiling(label.Width) + 22, h = Math.Ceiling(label.Height) + 12;
        const double gap = 18;
        if (bounds.Width < w || bounds.Height < h) return;
        double cx = target.X + target.Width / 2, cy = target.Y + target.Height / 2;
        double x = Math.Clamp(cx - w / 2, bounds.Left, bounds.Right - w);
        double y = Math.Clamp(cy - h / 2, bounds.Top, bounds.Bottom - h);
        Point from, to;
        // Wide controls tend to have their own title and status directly above
        // and below. Use the roomier side for short pins when possible.
        bool spaceRight = target.Right + gap + w <= bounds.Right;
        bool spaceLeft = target.Left - gap - w >= bounds.Left;
        bool lateral = target.Width >= 2 * target.Height && (spaceRight || spaceLeft);
        if (!lateral && (target.Top - gap - h >= bounds.Top || target.Bottom + gap + h <= bounds.Bottom))
        {
            bool above = target.Top - gap - h >= bounds.Top;
            y = above ? target.Top - gap - h : target.Bottom + gap;
            from = new(cx, above ? target.Top : target.Bottom);
            to = new(Math.Clamp(cx, x + 10, x + w - 10), above ? y + h : y);
        }
        else if (spaceRight || spaceLeft)
        {
            bool right = spaceRight && (!spaceLeft || bounds.Right - target.Right >= target.Left - bounds.Left);
            x = right ? target.Right + gap : target.Left - gap - w;
            from = new(right ? target.Right : target.Left, cy);
            to = new(right ? x : x + w, Math.Clamp(cy, y + 10, y + h - 10));
        }
        else return;

        dc.DrawLine(Theme.Leader, from, to);
        dc.DrawLine(Theme.Border, from, to);
        dc.DrawEllipse(Theme.Ink, Theme.Leader, from, 3, 3);
        var bubble = new Rect(x, y, w, h);
        dc.DrawRoundedRectangle(Theme.Paper, Theme.Border, bubble, 9, 9);
        dc.DrawText(label, new Point(x + 11, y + 6));
    }
}
