using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    internal void OpenStage(object sender, RoutedEventArgs e)
    {
        if (closing || game != null || recording || recognizing || installing != null || asking != null)
        {
            BoardMessage("请先结束当前的游戏连接或问答，再启动独立预演。");
            return;
        }
        if (rehearsal != null) StopDemo();
        var stage = new StageWindow { Owner = this };
        stage.ShowDialog();
    }
}

internal sealed class StageWindow : Window
{
    private readonly Stopwatch time = new();
    private readonly DispatcherTimer pulse = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
    private StageRun run = new();
    private readonly Viewbox stage = new();
    private readonly Button pause = new(), correct = new() { Content="刚才提醒错了" }, quiet = new();
    private readonly TextBlock note = new() { TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment=VerticalAlignment.Center, Foreground=(Brush)Application.Current.FindResource("Subtle") };
    private bool playing = true;
    private bool done => run.Time >= StageRun.Duration;

    internal StageWindow()
    {
        Title = "寻迹  ·  浮层预演  /  月面补给站";
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = Math.Min(1296, SystemParameters.WorkArea.Width * .92);
        Height = Math.Min(832, SystemParameters.WorkArea.Height * .94);
        MinWidth = 700; MinHeight = 450;
        var panel = new DockPanel();
        var controls = new DockPanel { Margin = new(18,12,18,12) };
        var end = new Button { Content = "返回", IsCancel = true };
        var replay = new Button { Content = "重播" };
        foreach (var control in new[] { end, replay, pause, correct, quiet })
        {
            DockPanel.SetDock(control, Dock.Right);
            control.Margin = new(8,0,0,0);
            controls.Children.Add(control);
        }
        controls.Children.Add(note);
        DockPanel.SetDock(controls, Dock.Bottom);
        panel.Children.Add(controls);
        panel.Children.Add(stage);
        Content = panel;
        stage.Child = run.View;
        pulse.Tick += (_,_) => Step();
        pause.Click += (_,_) => TogglePause();
        quiet.Click += (_,_) => { run.Intervene(false); Refresh(); };
        correct.Click += (_,_) => { run.Intervene(true); Refresh(); };
        replay.Click += (_,_) => Restart();
        PreviewKeyDown += (_,e) =>
        {
            if (e.Key != Key.Space || e.OriginalSource is Button) return;
            e.Handled = true;
            if (!e.IsRepeat) TogglePause();
        };
        Loaded += (_,_) => { time.Start(); pulse.Start(); Refresh(); };
        Deactivated += (_,_) => { if (playing && !done) TogglePause(); };
        Closed += (_,_) => { pulse.Stop(); time.Stop(); stage.Child = null; run.Dispose(); };
    }

    private void Step()
    {
        run.Advance((int)Math.Min(time.ElapsedMilliseconds, StageRun.Duration));
        if (done) { pulse.Stop(); time.Stop(); playing = false; }
        Refresh();
    }

    private void Refresh()
    {
        pause.Content = playing ? "暂停" : "继续";
        pause.IsEnabled = !done;
        quiet.IsEnabled = !done;
        quiet.Content = run.Tasks.Quiet ? "恢复提醒" : "安静 5 秒";
        correct.IsEnabled = run.Tasks.CanCorrect && !done;
        note.Text = done ? "预演结束  ·  悬停查看事件记录" : playing ? "20 秒模拟  ·  画面检测与氧气提醒  ·  不录音" : "已暂停  ·  点继续恢复预演";
        if (done) note.ToolTip = string.Join("\n", run.Tasks.Events);
        else if (note.ToolTip != null) note.ToolTip = null;
    }

    private void Restart()
    {
        stage.Child = null;
        run.Dispose();
        run = new(); stage.Child = run.View;
        playing = true; time.Restart(); pulse.Start(); Refresh();
    }

    private void TogglePause()
    {
        if (done) return;
        playing = !playing;
        if (playing) { time.Start(); pulse.Start(); }
        else { time.Stop(); pulse.Stop(); }
        Refresh();
    }
}
