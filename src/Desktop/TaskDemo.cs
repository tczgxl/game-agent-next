using System.Windows;
using GameAgent.Session;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    // Isolated fixture. Never attaches to a capture, reads a user's book or calls an inference service.
    private TaskBoard? rehearsal;
    private WatchPractice? drill;
    private long rehearsalStart;
    private int demoMs;
    private const int DemoEnd = 15000;

    internal void OpenBoard(bool demo)
    {
        if (closing || !Home.IsVisible || game != null) return;
        OpenTasks(this, new());
        if (demo && TaskPanel.IsVisible && rehearsal == null) ToggleDemo(this, new());
    }

    private void EscapeTasks()
    {
        board.DropLight("已清除按钮观察");
        if (rehearsal != null) StopDemo();
        RefreshBoard();
    }

    private void LeaveTasks()
    {
        if (rehearsal != null) BoardMessage("");
        rehearsal = null;
        drill = null;
        WatchImage.Source = null;
        watchedPreview = null;
        TaskShortcut.Visibility = Visibility.Visible;
        if (toolsReady) RefreshBoard();
    }

    private void StopDemo()
    {
        rehearsal = null; drill = null;
        WatchImage.Source = null;
        watchedPreview = null;
        BoardMessage("");
        RefreshBoard();
    }

    private void ToggleDemo(object s, RoutedEventArgs e)
    {
        if (rehearsal != null) { StopDemo(); return; }
        rehearsal = new();
        drill = new();
        rehearsalStart = Environment.TickCount64;
        demoMs = -200;
        rehearsal.SetGoal("等补给就绪，及时补充氧气");
        rehearsal.Monitor("oxygen", 20);
        rehearsal.SetTimer(12, "核对补给结果");
        rehearsal.Watch(drill.At(0, false, 40), WatchPractice.Button);
        BoardMessage("先让氧气短暂跌到 15%，看看鲸鲸会不会误报。");
        AdvanceDemo(rehearsalStart);
        RefreshBoard();
        TaskPanel.ScrollToHome();
    }

    private void AdvanceDemo(long now)
    {
        if (drill == null || rehearsal == null || demoMs >= DemoEnd) return;
        int end = (int)Math.Min(now - rehearsalStart, DemoEnd);
        if (end < demoMs + 200) return;
        while (demoMs + 200 <= end)
        {
            demoMs += 200;
            int oxygen = demoMs switch
            {
                < 1000 => 40, < 1600 => 15, < 2800 => 32, < 3400 => 22, < 9000 => 16, _ => 92
            };
            var image = drill.At(demoMs, demoMs is >= 6800 and < 10800, oxygen);
            rehearsal.Advance(demoMs, true);
            if (demoMs % 600 == 400)
                rehearsal.ObserveState(new("Training", "补给站", "foot", Oxygen:oxygen), demoMs);
            rehearsal.ObserveLight(image);
            if (demoMs == 1600) BoardMessage("单次跌落后恢复，继续等待第二份低氧读数。");
            if (demoMs == 9000) BoardMessage("补给中。氧气回升后，鲸鲸会重新核对读数。");
            if (rehearsal.Take(true) is { } update) BoardMessage(update.Text + "    /    " + update.Proof);
            if (demoMs >= DemoEnd)
            {
                BoardMessage("演示结束。向下查看每次提醒和复核的时间。退出后回到自己的委托。");
            }
            if (demoMs + 200 > end)
            {
                BoardEmpty.Visibility = Visibility.Collapsed;
                WatchImage.Source = FrameImages.Image(image);
                WatchDetails.Text = $"模拟氧气 {oxygen}%    /    {(demoMs is >= 6800 and < 10800 ? "按钮已亮" : "按钮暗态")}    /    {demoMs/1000} 秒";
            }
        }
        RefreshBoard();
    }
}
