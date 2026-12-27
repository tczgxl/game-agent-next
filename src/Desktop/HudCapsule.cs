using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using GameAgent.Session;

namespace GameAgent.Desktop;

internal enum HudMood { Answer, Listen, Think, Watch, Alert, Verify, Speak, Select, Ready }

/// <summary>Drawn at device scale. Shared by the passive HUD and the keyboard prompt.</summary>
internal sealed class WhaleSignal : FrameworkElement
{
    private static readonly Geometry Body = Shape(
        "M5,26 C5,18 10,13 19,13 C28,13 29,21 34,23 Q36,19 33,14 Q39,14 40,19 Q42,15 47,16 " +
        "Q46,24 38,26 C35,35 28,39 18,39 Q5,39 5,26 Z");
    private static readonly Geometry Belly = Shape("M6,31 Q20,38 33,33 Q28,39 18,39 Q9,39 6,31 Z");
    private static readonly Geometry Fin = Shape("M22,28 Q29,27 30,32 Q24,33 22,28 Z");
    private static readonly Geometry Smile = Shape("M6,28 Q12,31 15,28");
    private static readonly Geometry Spray = Shape("M18,10 Q11,6 14,4 Q17,2 18,10 M20,10 Q20,2 24,3 Q27,5 20,10");
    private static readonly Brush Navy = new SolidColorBrush(Color.FromRgb(29,29,29));
    private static readonly Pen Lip = MarkTheme.Line(Navy, 1.4);
    private bool alert;

    private static Geometry Shape(string data)
    {
        var shape = Geometry.Parse(data);
        shape.Freeze();
        return shape;
    }

    internal void Alert(bool value)
    {
        if (alert == value) return;
        alert = value;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.PushTransform(new ScaleTransform(ActualWidth / 48, ActualHeight / 48));
        var accent = alert ? Brushes.White : Brushes.WhiteSmoke;
        dc.DrawEllipse(Navy, null, new(24, 24), 24, 24);
        dc.DrawGeometry(accent, null, Spray);
        dc.DrawGeometry(accent, null, Body);
        dc.DrawGeometry(Brushes.Silver, null, Belly);
        dc.DrawGeometry(Brushes.DarkGray, null, Fin);
        dc.DrawGeometry(null, Lip, Smile);
        dc.DrawEllipse(Navy, null, new(15, 23), 2, 2.4);
        dc.DrawEllipse(Brushes.White, null, new(15.5, 22.4), .7, .7);
        dc.Pop();
    }
}

internal sealed class HudCapsule : Border
{
    private readonly WhaleSignal signal = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock title = new() { FontWeight = FontWeights.Bold };
    private readonly TextBlock context = new() { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(12, 0, 0, 0) };
    private readonly TextBlock body = new()
    {
        TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
        FontWeight = FontWeights.Medium, LineStackingStrategy = LineStackingStrategy.BlockLineHeight
    };
    private readonly TranslateTransform shift = new();
    private (HudMood Mood, string? Detail, string Text, bool Top, bool Bright) shown;
    private bool? compact;
    private double room = double.PositiveInfinity;

    internal HudCapsule()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        RenderTransform = shift;
        HorizontalAlignment = HorizontalAlignment.Center;
        MaxWidth = 660;
        BorderThickness = new(1.25);
        Margin = new(12, 16, 12, 16);
        var row = new DockPanel();
        DockPanel.SetDock(signal, Dock.Left);
        row.Children.Add(signal);
        var header = new DockPanel();
        header.Children.Add(title);
        header.Children.Add(context);
        var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        copy.Children.Add(header);
        copy.Children.Add(body);
        row.Children.Add(copy);
        Child = row;
        TextElement.SetFontFamily(this, new FontFamily("Microsoft YaHei UI, Segoe UI"));
    }

    protected override Size MeasureOverride(Size constraint)
    {
        bool small = constraint.Width < 610 || constraint.Height < 400;
        if (small != compact)
        {
            compact = small;
            Padding = small ? new(9, 6, 12, 7) : new(14, 10, 22, 12);
            CornerRadius = new(small ? 17 : 24);
            signal.Width = signal.Height = small ? 36 : 48;
            signal.Margin = new(0, 0, small ? 8 : 13, 0);
            title.FontSize = context.FontSize = small ? 12 : 14;
            body.FontSize = small ? 15 : 19;
            body.LineHeight = small ? 21 : 27;
            body.Margin = new(0, small ? 1 : 3, 0, 0);
            LimitHeight(room);
        }
        return base.MeasureOverride(constraint);
    }

    // Cap whole lines, not pixels. Small movements of a tracked target should
    // not reflow the subtitle on every video frame.
    internal void LimitHeight(double available)
    {
        room = available;
        if (compact is not bool small) return;
        double lines = Math.Floor((available - Margin.Top - (small ? 40 : 56)) / body.LineHeight);
        double height = body.LineHeight * Math.Clamp(lines, 1, small ? 3 : 5);
        if (height != body.MaxHeight) body.MaxHeight = height;
    }

    internal void Display(HudMood mood, string? detail, string text, bool top, bool bright)
    {
        var next = (mood, detail, text, top, bright);
        if (shown == next) return;
        bool enter = shown.Mood != mood || Visibility != Visibility.Visible;
        shown = next;
        if (text.Length == 0)
        {
            Visibility = Visibility.Collapsed;
            body.Text = context.Text = "";
            return;
        }

        var theme = bright ? MarkTheme.Day : MarkTheme.Night;
        bool alert = mood == HudMood.Alert;
        Background = theme.Paper;
        BorderBrush = alert ? theme.Ink : theme.Hairline;
        title.Foreground = body.Foreground = theme.Ink;
        body.FontWeight = alert ? FontWeights.SemiBold : FontWeights.Normal;
        context.Foreground = theme.Secondary;
        signal.Alert(alert);
        title.Text = "鲸鲸  ·  " + (mood switch
        {
            HudMood.Listen => "正在听", HudMood.Think => "正在思考",
            HudMood.Watch => "持续观察", HudMood.Alert => "委托提醒",
            HudMood.Verify => "已复核", HudMood.Speak => "正在说话",
            HudMood.Select => "框选", HudMood.Ready => "就绪", _ => "回答"
        });
        context.Text = detail == null ? "" : Callout.Shorten(detail, 24);
        context.Visibility = context.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        body.Text = Callout.Shorten(text, 130);
        VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        Visibility = Visibility.Visible;

        // Leave the text at full opacity, including on the very first frame. Never
        // animate a measured layout or keep an animation ticking while the HUD is idle.
        if (enter && SystemParameters.ClientAreaAnimation && PresentationSource.FromVisual(this) != null)
        {
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(top ? -6 : 6, 0, TimeSpan.FromMilliseconds(145))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
        }
    }
}
