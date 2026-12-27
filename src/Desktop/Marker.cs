using System.Windows;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Input;
using System.Windows.Controls;
using GameAgent.Session;

namespace GameAgent.Desktop;

public sealed class Marker : FrameworkElement
{
    private Region? target;
    private bool selecting, bright;
    private MarkNote? note;
    private StickyNote? sticker;
    private readonly MarkContrast contrast = new();
    private double reserveTop, reserveBottom;
    private Rect clipped;
    private RectangleGeometry? clip;
    public double Aspect { get; set; }
    private static readonly Geometry Arrow = MakeArrow();

    private static Geometry MakeArrow()
    {
        var shape = Geometry.Parse("M0,0 L-10,11 -7,14 -2,9 -2,25 2,25 2,9 7,14 10,11 Z");
        shape.Freeze();
        return shape;
    }

    internal void Decorate(MarkNote? value, Frame? frame)
    {
        contrast.Sample(frame);
        if (note == value) return;
        note = value;
        sticker = null;
        InvalidateVisual();
    }

    internal bool BrightAt(Region box, bool previous) => contrast.Bright(box, previous);

    internal void Reserve(double top, double bottom)
    {
        if (reserveTop == top && reserveBottom == bottom) return;
        reserveTop = top;
        reserveBottom = bottom;
        InvalidateVisual();
    }

    public Rect ImageArea()
    {
        double w = ActualWidth, h = ActualHeight;
        if (Aspect > 0) { w = Math.Min(w, h * Aspect); h = w / Aspect; }
        return new Rect((ActualWidth - w) / 2, (ActualHeight - h) / 2, w, h);
    }

    public void Set(Region? box, bool drag = false)
    {
        bool light = box is { } area && contrast.Bright(area, bright);
        if (target == box && selecting == drag && bright == light) return;
        bool enter = box != null && (target == null || selecting) && !drag;
        bright = light;
        target = box;
        selecting = drag;
        if (enter && IsLoaded && SystemParameters.ClientAreaAnimation)
            BeginAnimation(OpacityProperty, new DoubleAnimation(.4, 1, TimeSpan.FromMilliseconds(160))
                { FillBehavior = FillBehavior.Stop });
        InvalidateVisual();
    }

    public Region? Box(Point from, Point to)
    {
        var bounds = ImageArea();
        var region = Rect.Intersect(new Rect(from, to), bounds);
        if (region.IsEmpty || region.Width < 1 || region.Height < 1) return null;
        return new((region.X - bounds.X) / bounds.Width, (region.Y - bounds.Y) / bounds.Height,
            region.Width / bounds.Width, region.Height / bounds.Height);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (target is not { } b) return;
        var area = ImageArea();
        if (area.Width < 1 || area.Height < 1) return;
        if (clip == null || clipped != area)
        {
            clip = new RectangleGeometry(clipped = area);
            clip.Freeze();
        }
        dc.PushClip(clip);
        var r = new Rect(area.X + b.X * area.Width, area.Y + b.Y * area.Height, b.Width * area.Width, b.Height * area.Height);
        var theme = bright ? MarkTheme.Day : MarkTheme.Night;
        var style = selecting || note == null ? MarkStyle.Arrow : note.Style;
        if (style == MarkStyle.Auto)
            style = r.Width / r.Height is >= .48 and <= 1.9 ? MarkStyle.Circle : MarkStyle.Arrow;
        if (style == MarkStyle.Circle)
        {
            Point center = new(r.Left + r.Width / 2, r.Top + r.Height / 2);
            double rx = r.Width * .54 + 4, ry = r.Height * .54 + 4;
            dc.DrawEllipse(null, theme.Edge, center, rx, ry);
            dc.DrawEllipse(null, theme.Stroke, center, rx, ry);
        }
        else if (style == MarkStyle.Button && note != null)
        {
            r.Inflate(3, 3);
            dc.DrawRoundedRectangle(null, theme.Edge, r, 7, 7);
            dc.DrawRoundedRectangle(null, theme.Stroke, r, 7, 7);
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            if (sticker == null || sticker.Theme != theme || sticker.Dpi != dpi)
                sticker = new StickyNote(note.Text, theme, dpi);
            if (area.Width > 12 && area.Height > 12 + reserveTop + reserveBottom)
                sticker.Draw(dc, new Rect(area.Left + 6, area.Top + 6 + reserveTop, area.Width - 12,
                    area.Height - 12 - reserveTop - reserveBottom), r);
        }
        else
        {
            dc.DrawRoundedRectangle(null, theme.Edge, r, 5, 5);
            dc.DrawRoundedRectangle(null, theme.Stroke, r, 5, 5);
            bool above = r.Top >= area.Top + reserveTop + 36;
            if (!selecting && (above || r.Bottom + 36 <= area.Bottom - reserveBottom) && area.Width >= 28)
            {
                double x = Math.Clamp(r.X + r.Width / 2, area.Left + 14, area.Right - 14);
                dc.PushTransform(new MatrixTransform(1, 0, 0, above ? -1 : 1, x, above ? r.Top - 5 : r.Bottom + 5));
                dc.DrawGeometry(theme.Ink, theme.Leader, Arrow);
                dc.Pop();
            }
        }
        dc.Pop();
    }
}

internal sealed class Overlay : Window, IOverlayRenderer
{
    private readonly Marker mark = new();
    private readonly HudCapsule badge = new();
    private readonly Grid surface = new() { Background = Brushes.Transparent };
    internal FrameworkElement View => surface;
    private nint handle;
    private Point? start;
    private Native.Rect last;
    private HudMood mood;
    private string? detail;
    private bool top, bright;
    public bool Selecting { get; private set; }
    public event Action? SelectionStarted;
    public event Action<Region?>? Selected;

    internal Overlay()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true; ShowActivated = false; ShowInTaskbar = false;
        Width = 1; Height = 1;
        badge.SizeChanged += (_, _) => ReserveCaption();
        surface.Children.Add(mark); surface.Children.Add(badge); Content = surface;
        SourceInitialized += (_, _) => { handle = new WindowInteropHelper(this).Handle; Styles(); };
        surface.MouseLeftButtonDown += (_, e) =>
        {
            if (!Selecting) return;
            start = e.GetPosition(mark); surface.CaptureMouse(); SelectionStarted?.Invoke();
        };
        surface.MouseMove += (_, e) => { if (Selecting && start is { } a) mark.Set(mark.Box(a, e.GetPosition(mark)), true); };
        surface.MouseLeftButtonUp += (_, e) =>
        {
            if (!Selecting || start is not { } a) return;
            var box = mark.Box(a, e.GetPosition(mark));
            EndSelection(); Selected?.Invoke(box);
        };
    }

    private void Styles()
    {
        if (handle == 0) return;
        const int ex = -20;
        nint flags = Native.GetStyle(handle, ex) | 0x08000080; // NOACTIVATE, TOOLWINDOW
        Native.SetStyle(handle, ex, Selecting ? flags & ~0x20 : flags | 0x20);
        surface.Cursor = Selecting ? Cursors.Cross : Cursors.Arrow;
    }
    public void Follow(GameWindow game)
    {
        if (!game.Focused || !Native.Bounds(game.Handle, out var bounds) || bounds.Width <= 0 || bounds.Height <= 0)
        { Clear(); return; }
        bool show = !IsVisible;
        if (show) Show();
        if (show || !bounds.Equals(last))
        {
            Native.SetWindowPos(handle, -1, bounds.Left, bounds.Top, bounds.Width, bounds.Height, 0x10);
            last = bounds;
        }
    }
    public void BeginSelection()
    {
        Selecting = true;
        // A non-zero alpha allows mouse events on the otherwise transparent window.
        surface.Background = new SolidColorBrush(Color.FromArgb(24, 0, 0, 0));
        Styles(); mark.Set(null);
        Caption(null, "按住左键拖出范围");
    }
    private void EndSelection()
    {
        Selecting = false; start = null; surface.ReleaseMouseCapture(); surface.Background = Brushes.Transparent; Styles();
    }
    internal void Decorate(MarkNote? note, Frame? frame) => mark.Decorate(note, frame);

    internal void SetMood(HudMood mood, string? detail = null)
    {
        this.mood = mood;
        this.detail = detail;
    }

    private void ReserveCaption()
    {
        double height = badge.Visibility == Visibility.Visible ? badge.ActualHeight + badge.Margin.Top : 0;
        mark.Reserve(top ? height : 0, top ? 0 : height);
    }

    private void Caption(Region? target, string text)
    {
        // Keep dialogue opposite the target. A dead band avoids moving it for every small wobble.
        bool placeTop = target is { } b && b.Y + b.Height / 2 > (top ? .44 : .56);
        top = placeTop;
        bright = mark.BrightAt(new(.28, top ? .04 : .86, .44, .10), bright);
        // A recording prompt must preserve the destination and sharing scope.
        badge.LimitHeight(mood != HudMood.Listen && target is { } box && surface.ActualHeight > 0
            ? surface.ActualHeight * (top ? box.Y : 1 - box.Y - box.Height)
            : double.PositiveInfinity);
        badge.Display(Selecting ? HudMood.Select : mood, Selecting ? "Esc 取消" : detail, text, top, bright);
        ReserveCaption();
    }

    public void Render(Region? target, string text)
    {
        if (Selecting) return;
        mark.Set(target);
        Caption(target, text);
    }
    public void Clear()
    {
        if (Selecting) { EndSelection(); Selected?.Invoke(null); }
        if (IsVisible) Hide();
        SetMood(HudMood.Answer);
        mark.Decorate(null, null);
        mark.Set(null);
        Caption(null, "");
    }
}
