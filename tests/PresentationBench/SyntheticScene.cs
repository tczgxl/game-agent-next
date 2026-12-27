using GameAgent.Desktop;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace PresentationBench;

internal sealed record Ready(long Hwnd, int Width, int Height, int WpfTier);
internal sealed record LoadStarted(long Start);
internal sealed record Stage(string Name, long Start, long End, int Updates, double P95Ms)
{
    public double Seconds => Stopwatch.GetElapsedTime(Start, End).TotalSeconds;
    public double Hz => Updates / Seconds;
}

// This process draws its own opaque content. Its only commands arrive over the parent's pipe.
internal sealed class SyntheticScene(int seconds) : FrameworkElement
{
    public const int PixelWidth = 1920, PixelHeight = 1080;
    public const int WarmupSeconds = 2;
    private readonly List<double> _intervals = [];
    private readonly Stopwatch _motion = Stopwatch.StartNew();
    private string _stage = "idle";
    private TimeSpan _lastRendering = TimeSpan.MinValue;
    private long _warm, _start, _previous;
    private double _progress;
    private int _stripe;
    private static readonly Brush Orange = MakeBrush(253, 122, 36);
    private static readonly Brush Ocean = MakeBrush(12, 29, 51);
    private static readonly Brush Sky = MakeBrush(84, 222, 219);
    private static readonly Pen GridLines = new(MakeBrush(32, 63, 87), 2);
    private static readonly int[] Pattern = [0b101110, 0b010100, 0b110011, 0b001101, 0b100100, 0b011011];

    private static Brush MakeBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    internal static int Run(int seconds)
    {
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected) return 2;
        var app = new Application();
        var scene = new SyntheticScene(seconds) { IsHitTestVisible = false };
        var window = new Window
        {
            Title = "Game Agent Next · Synthetic 1080p",
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = 0,
            Top = 0,
            Width = PixelWidth,
            Height = PixelHeight,
            ShowActivated = false,
            ShowInTaskbar = false,
            Focusable = false,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            Background = Ocean,
            Content = scene
        };
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        const int exStyle = -20;
        const long noActivate = 0x08000000, toolWindow = 0x80;
        Native.SetStyle(hwnd, exStyle, (nint)(Native.GetStyle(hwnd, exStyle).ToInt64() | noActivate | toolWindow));
        window.Loaded += (_, _) =>
        {
            const uint noActivateOrReorder = 0x0010 | 0x0004;
            if (!Native.SetWindowPos(hwnd, 0, 0, 0, PixelWidth, PixelHeight, noActivateOrReorder))
                throw new InvalidOperationException("Cannot size the synthetic window.");
            CompositionTarget.Rendering += scene.RenderTick;
        };
        bool ready = false;
        window.ContentRendered += (_, _) =>
        {
            if (ready) return;
            ready = true;
            var dpi = VisualTreeHelper.GetDpi(scene);
            Send(new Ready(hwnd.ToInt64(), (int)Math.Round(scene.ActualWidth * dpi.DpiScaleX),
                (int)Math.Round(scene.ActualHeight * dpi.DpiScaleY), RenderCapability.Tier >> 16));
            _ = Task.Run(async () =>
            {
                try
                {
                    while (Console.ReadLine() is { } command)
                    {
                        if (command is not ("baseline" or "capture" or "hidden" or "load" or "finish")) break;
                        await window.Dispatcher.InvokeAsync(() => scene.Begin(command));
                    }
                }
                finally { await window.Dispatcher.InvokeAsync(window.Close); }
            });
        };
        window.Closed += (_, _) => CompositionTarget.Rendering -= scene.RenderTick;
        return app.Run(window);
    }

    private static void Send<T>(T record)
    {
        Console.WriteLine(JsonSerializer.Serialize(record));
        Console.Out.Flush();
    }

    private void Begin(string command)
    {
        if (command == "finish")
        {
            if (_stage == "load") _stage = "finishing";
            return;
        }
        _stage = command;
        _warm = Stopwatch.GetTimestamp();
        _start = 0;
        _progress = 0;
        _intervals.Clear();
    }

    private void RenderTick(object? sender, EventArgs args)
    {
        var render = ((RenderingEventArgs)args).RenderingTime;
        if (render == _lastRendering) return;
        _lastRendering = render;
        _stripe = (int)(_motion.Elapsed.TotalSeconds * 200) % 1760;
        InvalidateVisual();
        if (_stage is "idle" or "done") return;
        bool hidden = _stage == "hidden";
        long now = Stopwatch.GetTimestamp();
        if (_start == 0)
        {
            if (!hidden && Stopwatch.GetElapsedTime(_warm, now).TotalSeconds < WarmupSeconds) return;
            _start = _previous = now;
            if (_stage == "load") Send(new LoadStarted(now));
            return;
        }
        _intervals.Add(Stopwatch.GetElapsedTime(_previous, now).TotalMilliseconds);
        _previous = now;
        double elapsed = Stopwatch.GetElapsedTime(_start, now).TotalSeconds;
        // Continue the same periodic path until the final answer has returned.
        bool load = _stage is "load" or "finishing";
        _progress = load ? elapsed / seconds : Math.Min(1, elapsed / seconds);
        if (_stage == "load" || !load && elapsed < (hidden ? 1.5 : seconds)) return;
        Send(new Stage(load ? "load" : _stage, _start, now, _intervals.Count, Program.P95(_intervals)));
        _stage = hidden ? "done" : "idle";
    }

    protected override void OnRender(DrawingContext d)
    {
        d.PushTransform(new ScaleTransform(ActualWidth / PixelWidth, ActualHeight / PixelHeight));
        d.DrawRectangle(Ocean, null, new Rect(0, 0, PixelWidth, PixelHeight));
        for (int x = 60; x < PixelWidth; x += 120)
            d.DrawLine(GridLines, new Point(x, 0), new Point(x, PixelHeight));
        for (int y = 60; y < PixelHeight; y += 120)
            d.DrawLine(GridLines, new Point(0, y), new Point(PixelWidth, y));
        // Always animate something so WGC still receives fresh frames after target removal.
        d.DrawRoundedRectangle(Sky, null, new Rect(40 + _stripe, 970, 80, 16), 8, 8);
        if (_stage is not ("hidden" or "done"))
        {
            double phase = _progress * Math.Tau * Math.Max(1, Math.Round(seconds / 8d));
            int x = 880 + 2 * (int)Math.Round(158 * Math.Sin(phase));
            int y = 460 + 2 * (int)Math.Round(58 * Math.Sin(2 * phase));
            d.DrawRectangle(Orange, null, new Rect(x, y, 160, 160));
            for (int row = 0; row < 6; row++)
                for (int col = 0; col < 6; col++)
                {
                    var fill = (Pattern[row] & (1 << col)) != 0 ? Ocean : Brushes.White;
                    d.DrawRectangle(fill, null, new Rect(x + 22 + col * 20, y + 22 + row * 20, 16, 16));
                }
        }
        d.Pop();
    }
}
