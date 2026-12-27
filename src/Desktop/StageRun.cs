using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameAgent.Session;

namespace GameAgent.Desktop;

// Local rehearsal. Run the production light detector against a raster of the scene
// before adding any HUD. Neither the game window nor the player's book is consulted.
internal sealed class StageRun : IDisposable
{
    internal const int Duration = 20000;
    internal readonly Grid View = new() { Width = 1280, Height = 720, ClipToBounds = true };
    private readonly StationScene scene = new() { Width = 1280, Height = 720 };
    private readonly Overlay hud = new();
    private readonly RenderTargetBitmap feed = new(640, 360, 48, 48, PixelFormats.Pbgra32);
    private readonly byte[] pixels = new byte[640 * 360 * 4];
    private readonly TextBlock clock = new() { FontSize=16, Foreground=Brushes.White, FontWeight=FontWeights.SemiBold };
    private readonly Border progress = new() { HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Bottom, Height=4, Background=Brushes.White };
    private readonly TaskBoard tasks = new();
    internal TaskBoard Tasks => tasks;
    private int sampled = -200;
    private int expires;
    private string text = "", detail = "";
    private HudMood mood;
    internal int Time { get; private set; }

    internal StageRun()
    {
        hud.Content = null;
        View.Children.Add(scene);
        View.Children.Add(hud.View);
        View.Children.Add(new Border {
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Background = new SolidColorBrush(Color.FromArgb(224, 9, 22, 38)), CornerRadius = new(20),
            Margin = new(28,28,0,0), Padding = new(18,9,18,10), Child = clock
        });
        View.Children.Add(progress);
        View.Measure(new(1280,720)); View.Arrange(new(0,0,1280,720)); View.UpdateLayout();
        tasks.SetGoal("等补给就绪，及时补充氧气");
        var request = TaskTools.Parse("氧气低于百分之二十提醒我")!;
        tasks.Monitor(request.Metric, request.Value);
        Show(HudMood.Watch, "已接下委托", "我来盯补给按钮，氧气低于 20% 也会提醒你。", 4200);
        Advance(0);
    }

    private void Show(HudMood state, string context, string message, int ms)
    {
        mood = state; detail = context; text = message; expires = sampled + ms;
    }

    internal void Intervene(bool correct)
    {
        if (Time >= Duration || (correct && !tasks.CanCorrect)) return;
        if (correct) Show(HudMood.Answer, "玩家纠正", tasks.Correct(), 3100);
        else
        {
            bool resume = tasks.Quiet;
            tasks.Mute(resume ? 0 : 5);
            Show(HudMood.Answer, "本次预演", resume ? "已恢复提醒。" : "好，安静五秒。计时继续。", 1800);
        }
        Draw();
    }

    private static int Oxygen(int t) => t switch {
        < 2600 => 40, < 3000 => 15, < 4400 => 32, < 5400 => 22, < 13400 => 16, _ => 92
    };
    private static bool Lamp(int t) => t is >= 9600 and < 15400;

    private void Observe()
    {
        int t = sampled;
        scene.Pose(t, Oxygen(t), Lamp(t));
        scene.UpdateLayout();
        feed.Clear(); feed.Render(scene); feed.CopyPixels(pixels, 640 * 4, 0);
        var frame = new Frame(pixels, 640, 360, t);
        tasks.Advance(t, true);
        if (t == 0 && !tasks.Watch(frame, StationScene.Button))
            throw new InvalidOperationException("无法锁定预演补给按钮。");
        var previous = tasks.LatestRecovery;
        if (t % 600 == 200)
            tasks.ObserveState(new("Training", "月面补给站", "foot", Oxygen:Oxygen(t)), t);
        tasks.ObserveLight(frame);
        if (tasks.Take(true) is { } notice) Show(HudMood.Alert, notice.Proof, notice.Text, 3300);
        else if (tasks.LatestRecovery is { } recovery && !ReferenceEquals(previous, recovery))
            Show(HudMood.Verify, "两次状态采样", recovery.Message, 2900);
        else if (t == 17800 && !tasks.Quiet && expires <= t)
        {
            var alerts = tasks.Events.Count(e => e.Origin == "提醒");
            int corrected = tasks.Events.Count(e => e.Origin == "玩家纠正");
            var result = corrected == 0 ? $"确认恢复 {tasks.Events.Count(e => e.Origin.EndsWith("复核"))} 次。" : $"你纠正了 {corrected} 次。";
            Show(HudMood.Answer, "本轮复盘", $"共提醒 {alerts} 次。{result}", 5000);
        }
        hud.Decorate(tasks.WatchAnchor == null ? null : MainWindow.WatchMark(tasks.ButtonConfirmed), frame);
    }

    private void Draw()
    {
        clock.Text = "寻迹   /   离线模拟     " + TaskBoard.Clock(Time) +
            (tasks.Quiet ? "     已静音" : "");
        progress.Width = View.Width * Time / Duration;
        hud.SetMood(mood, detail);
        hud.Render(tasks.WatchAnchor, Time < expires ? text : "");
        View.UpdateLayout();
    }

    internal void Advance(int milliseconds)
    {
        Time = Math.Clamp(milliseconds, Time, Duration);
        while (sampled + 200 <= Time) { sampled += 200; Observe(); }
        scene.Pose(Time, Oxygen(Time), Lamp(Time));
        Draw();
    }

    public void Dispose() => hud.Close();
}
