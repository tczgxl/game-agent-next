using System.ComponentModel;
using System.Diagnostics;
using System.Windows;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private CancellationTokenSource? launchWait;
    private string pendingTitle = "";
    private LaunchProfile? displayOwner;
    private Process? displayProcess;
    private GameWindow? displayWindow;
    private long displayDeadline;
    private long nextWindowProbe;
    private bool probingDisplay;
    private LaunchProfile? firstFrameWatch;
    private bool FullDisplayActive => displayOwner != null;

    private void StopLauncherCapture()
    {
        launchWait?.Cancel();
        firstFrameWatch = displayOwner = null;
        displayWindow = null;
        displayProcess?.Dispose();
        displayProcess = null;
        StopDisplayButton.Visibility = Visibility.Collapsed;
    }

    private void TickLauncherCapture(long now)
    {
        if (launchWait != null && !LauncherHost.IsVisible) launchWait.Cancel();
        if (firstFrameWatch is { } initial && game is { } target)
        {
            if (tracking.Snapshot().Latest != null || newest != null) firstFrameWatch = null;
            else if (target.Focused && target.Available && source != null && now - connectedAt > 7000)
            {
                firstFrameWatch = null;
                StartDisplayFallback(initial, target, null);
                return;
            }
        }
        if (displayOwner is not { } profile || source == null) return;
        if (displayWindow?.Alive == false || LauncherExited(displayProcess) || now >= displayDeadline)
        {
            bool expired = now >= displayDeadline;
            Stop();
            Note.Text = expired ? "未确认游戏进程，已结束临时全屏预览。可重新绑定窗口。" : "游戏已关闭，已停止全屏预览。";
            return;
        }

        // Never feed a recursion of the assistant's own preview back into the tracker.
        // Keep the last non-self frame on screen while the player types a question.
        var packet = Interlocked.Exchange(ref newest, null);
        if (!IsActive && packet != null && packet.Source == source && now - packet.Image.Timestamp < 250)
            tracking.Push(packet.Image);

        if (displayWindow == null && !probingDisplay && now >= nextWindowProbe)
        {
            nextWindowProbe = now + 2400;
            RebindDisplay(profile, source);
        }
    }

    private static bool LauncherExited(Process? process)
    {
        if (process == null) return false;
        try { return process.HasExited; }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { return true; }
    }

    private async void RebindDisplay(LaunchProfile profile, WindowCapture expected)
    {
        probingDisplay = true;
        try
        {
            int? pid = displayProcess?.Id;
            var target = await Task.Run(() => profile.FindWindow(pid));
            if (closing || source != expected || displayOwner != profile || target?.Available != true) return;
            // Narrow the capture to the delayed game window. Do not take focus during background rebinding.
            if (LauncherBind(profile, target, false)) return;
            StartDisplayFallback(profile, target, null);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or ArgumentException)
        {
            if (!closing && source == expected) Note.Text = "全屏预览中，可点「切换窗口」重新绑定。";
        }
        finally { probingDisplay = false; }
    }

    private bool LauncherBind(LaunchProfile profile, GameWindow target, bool restore)
    {
        if (!target.Alive) return false;
        if (restore) Navigate(HomeTab, new());
        Connect(target, returnToGame: restore, profileName: profile.Name);
        if (!ReferenceEquals(game, target)) return false;
        ActivateGame(profile.Name);
        firstFrameWatch = profile.FullScreen ? profile : null;
        return true;
    }

    private void StartDisplayFallback(LaunchProfile profile, GameWindow? window, int? livePid)
    {
        if (!profile.FullScreen || closing || testing) return;
        if (!Home.IsVisible) Navigate(HomeTab, new());
        if (!Home.IsVisible) return;
        Stop();
        try
        {
            var foreground = window?.Handle ?? Native.GetForegroundWindow();
            var monitor = Native.MonitorFromWindow(foreground, 1 /* MONITOR_DEFAULTTOPRIMARY */);
            var session = WindowCapture.ForDisplay(monitor);
            displayOwner = profile;
            displayWindow = window;
            if (livePid.HasValue)
            {
                try { displayProcess = Process.GetProcessById(livePid.Value); }
                catch (ArgumentException) { } // A bootstrap process may exit before the game appears.
            }
            displayDeadline = displayWindow == null && displayProcess == null ? Environment.TickCount64 + 60000 : long.MaxValue;
            nextWindowProbe = Environment.TickCount64 + 1000;
            StopDisplayButton.Visibility = Visibility.Visible;
            source = session;
            session.Captured += frame =>
            {
                if (ReferenceEquals(Volatile.Read(ref source), session))
                    Interlocked.Exchange(ref newest, new Delivery(session, frame));
            };
            session.Lost += reason => Dispatcher.InvokeAsync(() =>
            {
                if (source != session) return;
                Stop();
                Note.Text = reason;
            });
            session.Start();
            if (active != null) PackPicker.SelectedIndex = 0;
            ActivateGame(profile.Name);
            Connected("全屏预览  ·  " + profile.Name, "全屏 · 仅本机");
            RefreshRoute();
            Note.Text = (displayDeadline == long.MaxValue ? "正在本机查看整块显示器。" : "暂未确认游戏进程，全屏预览最多 60 秒。") +
                "切回游戏更新画面。可点「切换窗口」重新绑定，或点「停止查看」清除。";
        }
        catch (Exception err)
        {
            Stop();
            Note.Text = $"无法启用全屏预览，可重新选择游戏窗口。({err.HResult:X8})";
        }
    }

    private async void LaunchConfigured(string gameName)
    {
        if (closing || testing || launchWait != null) return;
        if (!LauncherHost.IsVisible) Navigate(LauncherTab, new());
        if (!LauncherHost.IsVisible) return;
        var profile = LauncherEntry(gameName);
        if (profile == null || !CanLaunchFile(profile.ExePath))
        {
            ConfigureLauncherPath(gameName);
            return;
        }
        Stop();
        using var watch = new CancellationTokenSource();
        launchWait = watch;
        pendingTitle = profile.Name;
        RefreshLauncher();
        bool Cancelled() => watch.IsCancellationRequested || closing || !LauncherHost.IsVisible;
        Process? started = null;
        try
        {
            GameWindow? target = await Task.Run(() => profile.FindWindow());
            if (Cancelled()) return;
            if (target == null)
            {
                started = profile.Start();
                var deadline = Environment.TickCount64 + 15000;
                while (Environment.TickCount64 < deadline)
                {
                    await Task.Delay(500, watch.Token);
                    if (Cancelled()) return;
                    GameWindow? found = await Task.Run(() => profile.FindWindow(started.Id));
                    if (Cancelled()) return;
                    if (found != null && found.Handle == target?.Handle && found.Pid == target.Pid && found.Available)
                    {
                        target = found;
                        break;
                    }
                    target = found;
                }
            }

            if (Cancelled()) return;
            launchWait = null;
            if (target?.Alive == true && LauncherBind(profile, target, true)) return;
            if (LauncherExited(started) && started!.ExitCode != 0 && target == null)
            {
                Note.Text = "启动程序已退出，未开始采集。请检查本地路径或先从游戏平台启动。";
                return;
            }
            if (profile.FullScreen)
                StartDisplayFallback(profile, target?.Alive == true ? target : null, LauncherExited(started) ? null : started?.Id);
            else
                Note.Text = "未绑定游戏窗口。已按设置保持停止，可手动选择窗口。";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            if (!closing) Note.Text = $"无法启动或连接游戏，请检查路径、窗口权限和启动平台。({ex.HResult:X8})";
        }
        finally
        {
            started?.Dispose();
            if (launchWait == watch) launchWait = null;
            if (!closing && LauncherHost.IsVisible) RefreshLauncher();
        }
    }
}
