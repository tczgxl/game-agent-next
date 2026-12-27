using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using GameAgent.Session;
using GameAgent.Guides;
using GameAgent.Vision;
using GameAgent.Inference;

namespace GameAgent.Desktop;

public partial class MainWindow : Window
{
    private readonly TrackingSession tracking = new(new TargetTracker());
    private readonly Overlay hud = new();
    private readonly DispatcherTimer tick = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
    private readonly string settingsPath, dataRoot;
    private readonly bool testing;
    private readonly bool forceOffline;
    private string modelRoot;
    private GameWindow? game;
    private WindowCapture? source;
    private Practice? demo;
    private Scene? dragging, hudDrag;
    private Point anchor;
    private Frame? displayed;
    private bool hidden, closing, hadTarget;
    private long captionUntil, connectedAt;
    private double nextDemo;
    private sealed record Delivery(WindowCapture Source, Frame Image);
    private Delivery? newest;
    private bool stale, wasFocused;
    private long foregroundSince, captionGeneration;
    private const int MaxFrameAgeMs = 235;
    private long restoreAt;
    private long manualGeneration = -1;
    private string caption = "";
    private CancellationTokenSource? asking, installing;
    private LocalEngine model;
    private LocalSpeech speech;
    private Button[] tabs;
    private FrameworkElement[] sections;
    private Preferences preferences;
    private readonly string[] headings = ["聊天", "攻略  /  攻略工坊", "设置  /  模型与语音", "设置  /  快捷键", "设置  /  云端与桥接", "设置  /  陪玩与标注", "记忆", "聊天  /  委托与复盘", "开始游戏", "攻略", "设置", "详情"];

    private static bool LocalDirectory(string? path)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) &&
                Path.GetPathRoot(path) is { Length: 3 } drive &&
                new DriveInfo(drive).DriveType is DriveType.Fixed or DriveType.Removable;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return false; }
    }
    internal MainWindow(string data, string? models, bool test, bool offline = false)
    {
        testing = test; dataRoot = data;
        gameCenter = new(data);
        settingsPath = Path.Combine(data, "preferences.json");
        preferences = test ? new() : Preferences.Read(settingsPath);
        var bundled = Path.Combine(AppContext.BaseDirectory, "models");
        if (models != null && !LocalDirectory(models)) throw new ArgumentException("请选择本地模型目录。");
        modelRoot = models ?? (LocalDirectory(preferences.Models) ? preferences.Models! : LocalDirectory(bundled) && Directory.Exists(bundled) ? bundled : Path.Combine(data, "models"));
        model = new(modelRoot); speech = NewSpeech(modelRoot);
        InitializeComponent();
        ApplyAppearance();
        PreviewKeyDown += ShellKeys;
        forceOffline = offline || testing;
        InitRouting();
        bool deny = forceOffline || (preferences.Offline ?? (model.IsInstalled && speech.IsInstalled));
        OfflineOnly.IsChecked = deny;
        model.AllowDownloads = speech.AllowDownloads = !deny;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        tabs = [HomeTab, GuidesTab, ModelsTab, KeysTab, CloudTab, PlayTab, MemoryTab, TaskTab, LauncherTab, MarketTab, RoutingTab, ExtraTab];
        sections = [Home, Guides, Models, Keys, Cloud, PlayPanel, MemoryPanel, TaskPanel, LauncherHost, MarketHost, RoutingHost, ExtraHost];
        InitCompanionTools();
        InitKeys();
        InitConnections();
        RefreshModels();
        InitLibrary();
        UpdateRecentGames();
        Instructions();
        UpdateGameShortcut();
        hud.SelectionStarted += () => hudDrag = tracking.BeginQuestion();
        hud.Selected += box =>
        {
            if (hudDrag is not { } from) return;
            hudDrag = null;
            if (box.HasValue && game?.Focused == true) ApplyMark(from, box, true);
            else tracking.EndQuestion(from);
        };
        tick.Tick += Tick;
        if (!testing) tick.Start();
        Closed += OnExit;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !testing) { connecting?.Cancel(); EscapeTasks(); CancelAll(); e.Handled = true; } };
    }

    private void Navigate(object sender, RoutedEventArgs e)
    {
        int selected = Array.IndexOf(tabs, sender);
        if (selected < 0 || !MayLeaveProfile()) return;
        if (MemoryPanel.IsVisible && !testing && UnsavedNotes() &&
            !Confirm("有未保存的偏好或笔记。放弃更改并离开吗？")) return;
        CenterTab.Tag=null;
        About.Visibility = Visibility.Collapsed;
        AboutTab.Tag = null;
        for (int i = 0; i < tabs.Length; i++)
        {
            tabs[i].Tag = i == selected ? "active" : null;
            sections[i].Visibility = i == selected ? Visibility.Visible : Visibility.Collapsed;
        }
        HeadingText.Text = headings[selected];
        if (selected is 1) MarketTab.Tag = "active";
        if (selected is 2 or 3 or 4 or 5) RoutingTab.Tag = "active";
        if (selected == 7) HomeTab.Tag = "active";
        if (selected == 11) ExtraHost.Content = null;
        if (selected == 2) RefreshModels();
        if (selected == 5) RefreshTools();
        if (selected == 6) ShowNotes();
        if (selected == 7) ShowTasks();
        else LeaveTasks();
        Note.Text = selected switch
        {
            0 => game != null ? KeySummary : Idle.Visibility == Visibility.Visible ? "" : "拖动框选画面中的目标，按 Esc 清除标记。",
            1 => "攻略包仅在本机导入，编辑副本不会覆盖内置内容。",
            2 => "安装后可以断网使用。模型可能会误判，请结合实际画面核对。",
            4 => forceOffline ? "本次以离线模式运行，外部连接已禁用。" : "密钥仅在本次运行中使用。切回本机或退出后清除。外部服务可能收费或保存请求。",
            5 => "每次分享只对当前窗口和模型有效。切换后，需要重新勾选。",
            6 => "记忆独立于页面对话。可说「记住这局 已经找到入口」或「我的记忆」。",
            7 => "此页仅在本机处理。用 ～ 接着玩，想看进展就说「我的任务」或「复盘这局」。",
            3 => "组合键需要包含 Ctrl 或 Alt。",
            _ => ""
        };
        if (selected == 8) RefreshLauncher();
        if (selected == 9) RefreshMarket();
        if (selected == 10) RefreshRouting();
        if (selected == 4 && !loadedCatalog && !forceOffline && isMagpie)
            LoadCatalog(ReloadCatalog, new());
    }
    private void ShowAbout(object sender, RoutedEventArgs e)
    {
        if (MemoryPanel.IsVisible && !testing && UnsavedNotes() && !Confirm("放弃未保存的记忆更改并离开吗？")) return;
        if (!MayLeaveProfile()) return;
        AboutTab.Tag = "active";
        LeaveTasks();
        foreach (var section in sections) section.Visibility = Visibility.Collapsed;
        foreach (var tab in tabs) tab.Tag = null;
        RoutingTab.Tag = "active";
        About.Visibility = Visibility.Visible; HeadingText.Text = "关于寻迹"; Note.Text = "";
    }
    private void ShowHome(object s, RoutedEventArgs e) => Navigate(HomeTab, e);
    private void ShowGuides(object s, RoutedEventArgs e) => Navigate(GuidesTab, e);
    private void ShowModels(object s, RoutedEventArgs e) => Navigate(remote == null ? ModelsTab : CloudTab, e);
    private void ShowCloud(object s, RoutedEventArgs e) => Navigate(CloudTab, e);
    internal void OpenConnections() => Navigate(CloudTab, new());

    private void SelectWindow(object s, RoutedEventArgs e)
    {
        var list = new ListBox { DisplayMemberPath = "Label", Margin = new(0, 14, 0, 14), FontSize = 15,
            Background = (System.Windows.Media.Brush)FindResource("Bg"), Foreground = (System.Windows.Media.Brush)FindResource("Ink"),
            BorderBrush = (System.Windows.Media.Brush)FindResource("Edge"), Padding = new(4) };
        var search = new TextBox { Margin = new(0,13,0,0), MaxLength = 160 };
        System.Windows.Automation.AutomationProperties.SetName(search, "搜索窗口标题、进程名或进程 ID");
        var field = new Grid();
        field.Children.Add(search);
        var hint = new TextBlock { Text="搜索窗口标题、进程名或进程 ID", Margin=new(12,13,8,0),
            VerticalAlignment=VerticalAlignment.Center, IsHitTestVisible=false, Foreground=(System.Windows.Media.Brush)FindResource("Subtle") };
        field.Children.Add(hint);
        var status = new TextBlock { Style=(Style)FindResource("Sub"), VerticalAlignment=VerticalAlignment.Center };
        List<GameWindow> candidates = [];
        void Filter()
        {
            string term = search.Text.Trim();
            hint.Visibility = term.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var found = candidates.Where(g => g.Matches(term)).ToArray();
            list.SelectedIndex = -1;
            list.ItemsSource = found;
            status.Text = found.Length == 0 ? "没有匹配的窗口" : $"共 {found.Length} 个窗口";
        }
        void Refresh() { candidates = GameWindow.Visible(); Filter(); }
        search.TextChanged += (_, _) => Filter();
        var panel = new DockPanel { Margin = new(22) };
        var dialog = new Window
        {
            Title = "选择要查看的窗口",
            Owner = this,
            Width = 735,
            Height = 510,
            MinWidth = 420,
            MinHeight = 300,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = panel
        };
        var text = new TextBlock { Text = (remote?.Image == true ?
            $"当前允许向 {ShortName(remote.Label)} 分享画面。切换游戏会重置分享。\n" : "") +
            "可以先选已最小化的游戏，切回后会自动连接。只采集所选窗口，最小化时清除预览，点「停止」断开。若全屏游戏黑屏，请切换到窗口化或无边框模式。", TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(text, Dock.Top); panel.Children.Add(text);
        DockPanel.SetDock(field, Dock.Top); panel.Children.Add(field);
        var go = new Button { Content = "开始查看", Style = (Style)FindResource("Primary"), IsDefault = true, IsEnabled = false };
        var withImage = new Button { Content = "连接并附图", Style = (Style)FindResource("Primary"), IsEnabled = false, Margin = new(10,0,0,0) };
        bool grant = false;
        if (OfferGameImage)
        {
            text.Text = $"「连接并附图」只在你提问时发一帧给 {ShortName(remote!.Label)}，切换窗口后失效。\n" + text.Text;
            withImage.Click += (_, _) => { grant = true; dialog.DialogResult = true; };
        }
        var refresh = new Button { Content = "刷新", Margin = new(0, 0, 12, 0) };
        var bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        bottom.Children.Add(refresh); bottom.Children.Add(go); DockPanel.SetDock(bottom, Dock.Bottom);
        if (OfferGameImage) bottom.Children.Add(withImage);
        panel.Children.Add(bottom);
        DockPanel.SetDock(status, Dock.Bottom); panel.Children.Add(status); panel.Children.Add(list);
        list.SelectionChanged += (_, _) =>
        {
            withImage.IsEnabled = go.IsEnabled = list.SelectedItem != null;
            go.Content = OfferGameImage ? "仅文字" : list.SelectedItem is GameWindow { Minimized: true } ? "选中，等待游戏恢复" : "开始查看";
        };
        go.Click += (_, _) => dialog.DialogResult = true;
        refresh.Click += (_, _) => Refresh();
        Refresh();
        if (dialog.ShowDialog() == true && list.SelectedItem is GameWindow chosen)
        {
            var matches = (ReadLauncher() ?? []).Where(p => p.FindWindow([chosen], null) != null).ToList();
            var profile = matches.FirstOrDefault(p => p.Name == CurrentGameId) ??
                (matches.Count == 1 ? matches[0] : null);
            if (profile == null && matches.Count > 1)
            {
                Note.Text = "多个游戏共用此程序。请从「开始游戏」中选择对应游戏，以使用正确的模型与记忆。";
                return;
            }
            Connect(chosen, grant, returnToGame: true, profileName: profile?.Name);
        }
    }

    private void UpdateGameShortcut()
    {
        IdleHint.Text = ShareFrame && remote != null ? $"每次提问发一帧给 {ShortName(remote.Label)}" :
            OfferGameImage ? "可单独选择是否随提问附图" : "只采集选中的游戏窗口，不主动分享画面";
        IdleKeys.Text = UseGameKey ? "连接游戏后，轻按 ～ 打字，按住说话，松开发送" : $"连接游戏后，按 {PromptKey} 打字，按住 {SpeakKey} 说话";
    }

    private void RestoreGame(object s, RoutedEventArgs e)
    {
        if (game is not { Alive: true } selected) return;
        if (selected.Minimized) Native.ShowWindowAsync(selected.Handle, 9);
        Native.SetForegroundWindow(selected.Handle);
    }

    private static bool SameTitle(string gameName, GameWindow chosen) =>
        gameName.Equals(chosen.AppName, StringComparison.OrdinalIgnoreCase) ||
        gameName.Equals(chosen.Title, StringComparison.OrdinalIgnoreCase) ||
        chosen.IsOuterWilds && gameName.Equals("Outer Wilds", StringComparison.OrdinalIgnoreCase);

    private void Connect(GameWindow chosen, bool grant = false, bool returnToGame = false, string? profileName = null)
    {
        if (!chosen.Alive) { Note.Text = "所选窗口已关闭，请刷新后重新选择。"; return; }
        string draft = Idle.Visibility == Visibility.Visible ? Query.Text : "";
        Stop();
        looseGame = null;
        if (active != null && !SameTitle(active.Game, chosen)) PackPicker.SelectedIndex = 0;
        game = chosen;
        gameAlias = profileName;
        SyncGameAccess();
        if (grant && OfferGameImage) sharedGame = chosen;
        showKeyTip = true;
        RefreshRoute();
        Connected(chosen.Name, "连接中");
        Query.Text = draft;
        Query.CaretIndex = draft.Length;
        if (!chosen.Available) WaitForGame(chosen);
        else BeginCapture(chosen);
        cues = new();
        if (returnToGame && ReferenceEquals(chosen, game)) RestoreGame(this, new());
    }

    private void BeginCapture(GameWindow chosen)
    {
        connectedAt = Environment.TickCount64;
        restoreAt = 0;
        Waiting.Visibility = Visibility.Collapsed;
        LiveStatus.Text = "连接中";
        var session = new WindowCapture(chosen);
        source = session;
        session.Captured += frame =>
        {
            if (ReferenceEquals(Volatile.Read(ref source), session))
                Interlocked.Exchange(ref newest, new Delivery(session, frame));
        };
        session.Lost += reason => Dispatcher.InvokeAsync(() =>
        {
            if (source != session) return;
            if (chosen.Alive && !chosen.Available) { WaitForGame(chosen); return; }
            Stop(); Note.Text = reason;
        });
        try
        {
            session.Start();
            RefreshModels();
            Note.Text = KeySummary;
        }
        catch (Exception err)
        {
            if (chosen.Alive && !chosen.Available) { WaitForGame(chosen); return; }
            Stop(); Note.Text = "连接失败，请检查窗口与系统版本。" + err.Message;
        }
    }

    private void DetachCapture()
    {
        var old = Interlocked.Exchange(ref source, null);
        Interlocked.Exchange(ref newest, null);
        try { old?.Dispose(); } catch (System.Runtime.InteropServices.COMException) { }
        stale = wasFocused = false;
        restoreAt = foregroundSince = 0;
        tracking.Clear(true);
        displayed = null;
        Preview.Source = null;
    }

    private void WaitForGame(GameWindow chosen)
    {
        SuspendTasks();
        board.DropLight("窗口暂不可见，请重新框选");
        restoreAt = 0;
        if (source == null && Waiting.Visibility == Visibility.Visible) return;
        Unbind();
        CancelAll();
        CancelPoll();
        DetachCapture();
        Waiting.Visibility = Visibility.Visible;
        VoiceTip.Text = $"游戏中按住 {SpeakKey} 说话";
        FreezeButton.IsEnabled = false;
        AttachOnce.IsChecked = false;
        WaitTitle.Text = chosen.Minimized ? "游戏已最小化" : "游戏窗口暂不可见";
        LiveStatus.Text = "等待恢复";
        Note.Text = $"已选中 {chosen.Name}。{KeySummary}";
    }

    private void FreezeFrame(object sender, RoutedEventArgs e)
    {
        if (game is not { Available: true } selected || tracking.Snapshot().Latest is not { } frame ||
            (sender != FreezeButton && (!selected.Focused || Environment.TickCount64 - frame.Timestamp > MaxFrameAgeMs)))
        {
            Note.Text = "还没有可定格的游戏画面。请切回游戏并等画面出现。";
            Say(Note.Text, 3000);
            return;
        }
        // A click on the preview may explicitly select the last visible still frame.
        if (sender == FreezeButton && displayed != null) frame = displayed;
        string draft = Query.Text;
        string owner = CurrentGameId;
        Stop();
        stillOwner = owner;
        RefreshRoute();
        tracking.Push(frame);
        Connected(selected.Name + "  ·  定格", "静态");
        Navigate(HomeTab, new());
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (!testing) Activate();
        UpdateView();
        Query.Text = draft; Query.Focus();
        Note.Text = "已停止实时采集，仅在内存保留这一帧。画面尚未发送。点「停止查看」清除。";
    }
    private void OpenImage(object s, RoutedEventArgs e)
    {
        var select = new OpenFileDialog { Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp", Title = "选择要分析的截图" };
        if (select.ShowDialog(this) != true) return;
        try
        {
            var frame = FrameImages.Open(select.FileName);
            string owner = CurrentGameId;
            Stop();
            stillOwner = owner;
            RefreshRoute();
            tracking.Push(frame); Connected("本地截图", "静态"); UpdateView();
            Note.Text = "可在预览上拖动框选。停止后清除内存中的截图。";
        }
        catch (Exception err) { Note.Text = "无法读取图片。" + err.Message; }
    }

    private void StartDemo(object s, RoutedEventArgs e)
    {
        Stop(); demo = new();
        var first = demo.Next(out var target); nextDemo = first.Timestamp + 1000d / 15;
        tracking.Push(first); Connected("跟踪练习", "合成画面");
        ApplyMark(tracking.Snapshot(), target); UpdateView();
        Note.Text = "练习已用预设起点锁定橙色信标。按 Esc 取消后，可自己框选移动中的信标。";
    }
    private void Connected(string title, string state)
    {
        BindBoard();
        SourceTitle.Text = title; LiveStatus.Text = state;
        SourceButton.Visibility = StopButton.Visibility = Visibility.Visible;
        FreezeButton.Visibility = game == null ? Visibility.Collapsed : Visibility.Visible;
        Idle.Visibility = Visibility.Collapsed;
        UpdateAttachment();
        Instructions();
    }

    private void Tick(object? sender, EventArgs e)
    {
        long now = Environment.TickCount64;
        TickLauncherCapture(now);
        if (demo != null && now >= nextDemo)
        {
            tracking.Push(demo.Next(out _));
            nextDemo = (now - nextDemo > 100 ? now : nextDemo) + 1000d / 15;
        }
        if (game != null)
        {
            if (!game.Alive) { Stop(); Note.Text = "选中窗口已关闭，已停止查看。"; return; }
            if (prompt is { IsActive: false } && !game.Focused) prompt.Close();
            if (!game.Available) { WaitForGame(game); return; }
            if (source == null)
            {
                // Windows may report a restored HWND before its swap chain has a usable size.
                if (restoreAt == 0) restoreAt = now;
                if (now - restoreAt >= 150) BeginCapture(game);
                return;
            }
            var packet = Interlocked.Exchange(ref newest, null);
            if (packet?.Source == source && packet != null && now - packet.Image.Timestamp < 250) tracking.Push(packet.Image);
            var latest = tracking.Snapshot().Latest;
            stale = now - (latest?.Timestamp ?? connectedAt) > MaxFrameAgeMs;
            if (stale && latest == null) LiveStatus.Text = now - connectedAt > 3000 ? "未收到画面，请试无边框模式" : "等待画面";
            if (!testing) PollKeys(now);
        }
        UpdateView();
        var current = tracking.Snapshot();
        bool focused = game?.Focused == true;
        if (wasFocused && !focused) { Silence(); PauseChat(); }
        if (focused && !wasFocused) foregroundSince = now;
        wasFocused = focused;
        bool fresh = current.Latest?.Timestamp >= foregroundSince;
        ObserveBoard(now, current, focused && fresh && source != null);
        ObserveGame(now, current, focused, fresh);
        var anchor = stale || !fresh || hud.Selecting ? null : board.WatchAnchor;
        var live = stale || !fresh ? null : anchor ?? current.Target;
        bool keyDown = gesture.Holding && prompt == null;
        bool showCaption = (DialogOutput || recording || recognizing) && !dismissed && prompt == null && caption.Length > 0 && (now < captionUntil || reading != null && !listeningToSample) && (recording || recognizing ||
            current.Generation == captionGeneration);
        if (game != null && !hidden && focused && (hud.Selecting || live != null || showCaption || keyDown))
        {
            hud.Follow(game);
            var mood = keyDown ? HudMood.Ready : recording ? HudMood.Listen :
                recognizing || asking != null ? HudMood.Think :
                captionMood == HudMood.Alert ? HudMood.Alert :
                speakingNow && !listeningToSample ? HudMood.Speak : captionMood;
            hud.SetMood(mood, keyDown ? "～" : captionDetail);
            var note = anchor == null ? CurrentNote(current) : WatchMark(board.ButtonConfirmed);
            hud.Decorate(note, fresh && !stale ? current.Latest : null);
            hud.Render(live, keyDown ? "松开打字，按住说话" : showCaption ? caption : "");
        }
        else if (hud.IsVisible || hud.Selecting) hud.Clear();
    }
    internal static MarkNote WatchMark(bool confirmed) => new(MarkStyle.Button, confirmed ? "已亮起" : "观察中");

    private void UpdateView()
    {
        if (dragging != null) return;
        var state = tracking.Snapshot();
        FreezeButton.IsEnabled = game != null && state.Latest != null;
        if (state.Latest is { } f && f != displayed && Home.IsVisible && WindowState != WindowState.Minimized)
        {
            displayed = f;
            FocusMark.Aspect = (double)f.Width / f.Height;
            Preview.Source = FrameImages.Image(f);
        }
        FocusMark.Decorate(CurrentNote(state), stale ? null : state.Latest);
        FocusMark.Set(stale ? null : state.Target);
        if (state.Latest != null)
            LiveStatus.Text = FullDisplayActive ? "● 全屏 · 仅本机" : stale ? "上次画面" : state.Target != null ? "●  正在跟踪" : game != null ? "●  已连接" : demo != null ? "合成画面" : "静态";
        if (hadTarget && state.Target == null && captionGeneration != state.Generation) caption = "";
        hadTarget = state.Target != null;
    }

    private void StartBox(object sender, MouseButtonEventArgs e)
    {
        var scene = tracking.Snapshot();
        if (scene.Latest == null) return;
        anchor = e.GetPosition(FocusMark);
        if (!FocusMark.ImageArea().Contains(anchor)) return;
        AbortQuestion(); dragging = tracking.BeginQuestion(); DragLayer.CaptureMouse(); FocusMark.Set(null);
    }
    private void MoveBox(object sender, MouseEventArgs e)
    {
        if (dragging != null) FocusMark.Set(FocusMark.Box(anchor, e.GetPosition(FocusMark)), true);
    }
    private void FinishBox(object sender, MouseButtonEventArgs e)
    {
        if (dragging == null) return;
        var box = FocusMark.Box(anchor, e.GetPosition(FocusMark)); var scene = dragging;
        dragging = null; DragLayer.ReleaseMouseCapture();
        ApplyMark(scene, box, true);
    }
    private void AbortBox(object sender, MouseEventArgs e)
    {
        if (dragging != null) tracking.EndQuestion(dragging);
        dragging = null;
    }
    private void ApplyMark(Scene scene, Region? box, bool replay = false)
    {
        board.DropLight("已重新框选，请重新委托");
        AbortQuestion(); hidden = false; caption = "";
        bool accepted = box != null && (replay ? tracking.Ground(scene, box.Value) : tracking.Mark(scene, box.Value));
        if (replay) tracking.EndQuestion(scene);
        if (!accepted) tracking.Clear();
        manualGeneration = accepted && replay ? tracking.Snapshot().Generation : -1;
        SetNote(null);
        Note.Text = accepted ? "已锁定目标。拖动可重新框选，Esc 清除。" : "目标过小、移动过快或纹理太少。请框选边缘清晰的目标。";
        if (!accepted) Say("未能锁定，请重新框选。", 2200);
        UpdateView();
    }

    private void StopSource(object sender, RoutedEventArgs e) => Stop();
    private void Stop()
    {
        StopLauncherCapture();
        EndBoard();
        stillOwner = null;
        ResetSessionTools();
        prompt?.Close();
        promptDraft = ""; dismissed = false;
        Unbind();
        game = null; sharedGame = null; demo = null; CancelAll();
        DetachCapture();
        if (!closing) RefreshModels();
        SourceTitle.Text = "游戏画面"; LiveStatus.Text = "未连接";
        Waiting.Visibility = Visibility.Collapsed;
        UpdateGameShortcut();
        SourceButton.Visibility = StopButton.Visibility = FreezeButton.Visibility = Visibility.Collapsed;
        Idle.Visibility = Visibility.Visible; Query.Clear(); localDraft = ""; UpdateAttachment(); Instructions();
        Note.Text = "未连接窗口。仅在选择画面后读取。";
    }
    private async void OnExit(object? sender, EventArgs e)
    {
        closing = true; tick.Stop(); ResetStock();
        int status = 0;
        void ClosePart(Action close) { try { close(); } catch (Exception) { status = 1; } }
        try
        {
            ClosePart(() => installing?.Cancel()); ClosePart(() => connecting?.Cancel());
            ClosePart(Stop); ClosePart(ReleaseWhale); ClosePart(tracking.Dispose); ClosePart(hud.Close);
            ClosePart(() => stateApi?.Dispose());
            if (remote != null) await remote.Client.DisposeAsync();
            ClosePart(() => pinnedRepository?.Dispose()); ClosePart(() => repository?.Dispose()); ClosePart(speech.Dispose);
            await model.DisposeAsync();
        }
        catch (Exception) { status = 1; }
        finally { Application.Current.Shutdown(status); }
    }
}
