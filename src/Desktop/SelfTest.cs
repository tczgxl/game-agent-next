using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GameAgent.Guides;
using GameAgent.Session;

namespace GameAgent.Desktop;

// Self-test creates only its own UI, pixels and test window. It never enumerates the desktop or opens an input device.
public partial class MainWindow
{
    internal async Task SelfTest(string folder, bool windowTest, bool vision, bool centerOnly=false, bool zeroWindow=false,string? stockFile=null)
    {
        void Log(string text) => File.AppendAllText(Path.Combine(folder, "checks.log"), text + Environment.NewLine);
        static void Require(bool condition, string error)
        {
            if (!condition) throw new InvalidOperationException(error);
        }
        static void Offscreen(Window w)
        {
            w.ShowInTaskbar = false; w.ShowActivated = false; w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = -18000; w.Top = -18000; w.Show(); w.UpdateLayout();
        }
        void Render(Window w, string name)
        {
            w.UpdateLayout();
            var root = (FrameworkElement)w.Content;
            var area = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            var bitmap = new RenderTargetBitmap((int)area.Width, (int)area.Height, 96, 96, PixelFormats.Pbgra32);
            var layer = new DrawingVisual();
            using (var context = layer.RenderOpen())
            {
                context.DrawRectangle(w.Background, null, area);
                context.DrawRectangle(new VisualBrush(root) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area }, null, area);
            }
            bitmap.Render(layer);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(folder, name + ".png"));
            encoder.Save(file);
        }
        Offscreen(this);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (stockFile!=null)
        {
            await InventoryTest(folder,stockFile,Log,s=>Render(this,s));Log("PASS");return;
        }
        if (centerOnly)
        {
            await CheckGameCenter(Log, s=>Render(this,s),zeroWindow,vision);
            Log("PASS");
            return;
        }
        Require(keys.All(k => ParseKey(k) != null), "Invalid key binding.");
        Require(EnableGameKey.IsChecked == true && SpeakKey == "～" && PromptKey == SpeakKey, "One-key defaults missing.");
        gesture.Press(0);
        CancelAll();
        Require(gesture.Step(100, false) == TalkAction.None && !recording && prompt == null, "Cancelled tap survived.");
        gesture.Press(200);
        Unbind();
        Require(gesture.Step(600, true) == TalkAction.None && !recording, "Gesture survived focus loss.");
        Log("Single key defaults, cancellation and focus reset passed");
        Note.Text = "";
        Log("Ready"); Render(this, "home");
        Require(CurrentGameId == "通用问答" && active == null && !SaveCard.IsVisible && SelectButton.IsVisible &&
            Welcome.IsVisible && Composer.ActualWidth > 500 && !StopButton.IsVisible, "Generic home did not start empty.");
        Query.Text = "保留起始草稿";
        OpenLauncher();
        Require(Home.IsVisible && Query.Text == "保留起始草稿", "Startup interrupted an active draft");
        Query.Clear();
        OpenLauncher();
        Require(LauncherHost.IsVisible && HeadingText.Text == "开始游戏", "Startup did not display the game library");
        Navigate(HomeTab, new());
        Log("Startup opens the library without interrupting a chat draft");
        var windowA = new GameWindow(0, 219, "菱角山谷") { AppName = "valleyQuest" };
        Require(windowA.Matches("valley") && windowA.Matches("山谷") && windowA.Matches("219") &&
            !windowA.Matches("OuterWilds") && !SameTitle("Outer Wilds", windowA), "Game filter mismatch.");
        SwitchTheme(this, new()); Render(this, "home-dark");
        Require(((SolidColorBrush)Background).Color.R < 55 && ((SolidColorBrush)Query.Foreground).Color.R > 210,
            "Dark palette did not propagate.");
        ToggleSidebar(this, new()); Render(this, "focus");
        Require(!SideRail.IsVisible && ExpandRail.IsVisible, "Collapsed sidebar has no restore affordance.");
        ToggleSidebar(this,new());
        UseScope("山谷漫游");
        await Ask("设置目标为找到北门");
        Require(board.Goal == "找到北门" && CurrentGameId == "山谷漫游", "No standalone goal.");
        await Ask("记住这局 先去北门");
        UseScope("城市竞速");
        Require(board.Goal == "" && memories.For(CurrentGameId).Notes == "" && !QuestionTile.IsVisible &&
            !MemoryAllowed && !AttachOnce.IsChecked.GetValueOrDefault(), "Cross-game state leaked.");
        await Ask("设置目标为刷新个人纪录");
        Require(board.Goal == "刷新个人纪录", "Second goal not set.");
        UseScope("山谷漫游");
        Require(board.Goal == "找到北门" && memories.For(CurrentGameId).Notes.Contains("先去北门"), "Goal recall failed.");
        await Ask("我的目标"); Render(this, "goal-dark");
        OpenTasks(this, new()); Render(this, "tasks-dark");
        ShowHome(this,new()); NewChat(this,new());
        Require(!QuestionTile.IsVisible && board.Goal == "找到北门", "New thread removed game goal.");
        UseScope(null); SwitchTheme(this,new());
        Require(CurrentGameId == "通用问答" && board.Goal == "" && !SaveCard.IsVisible, "Cannot reset game filter.");
        OpenTasks(this, new()); Render(this, "tasks-default");
        ShowHome(this, new());
        Log("General home, dark mode, sidebar, title/process/PID search, per-game notes and goals passed.");
        Require(PackPicker.Items.Count == 2, "Built-in pack not found.");
        Navigate(GuidesTab, new()); Render(this, "guides-default");
        Require(!SaveCard.IsVisible, "Specific save controls shown in generic mode.");
        PackPicker.SelectedIndex = 1; Render(this, "library");
        Require(SaveCard.IsVisible, "Compatible save controls missing.");
        var pack = active!;
        Require(pack.Entries.Length == 20, "Expected 20 cards.");
        CardPicker.SelectedIndex = 1; UseCard(this, new());
        Require(Query.Text == pack.Entries[0].Questions[0], "Card browsing failed");
        GuideFiles.Write(pack, Path.Combine(folder, "outer-wilds.zh-CN.gamepack"));
        var template = new GuidePack("sample.orchard", "创作示例 · 果园", "示例果园", "Game Agent Next contributors", "1.0.0",
            [new GuideEntry("treehouse","去树屋的路",["果园的树屋怎么上去","树屋的梯子放在哪"],"沿着围栏看，有一段木头的颜色更新。",
                "绕到树屋后面，顺着新换的浅色围栏走。在转角取下折梯，带回树屋下展开。",["树屋","折梯"],Chapter:"果园",Clue:"树屋前的木梯折断了，围栏旁有一排脚印。")]);
        var samplePath = Path.Combine(folder, "example.gamepack");
        GuideFiles.Write(template, samplePath);
        LoadPack(samplePath);
        Require(active?.Id == template.Id, "Import failed.");
        await Ask(template.Entries[0].Questions[1]);
        Require(ReplyText.Text == template.Entries[0].Answer, "Imported pack search failed.");
        Render(this,"other-guide");
        PackPicker.SelectedIndex = 1;
        string q = pack.Entries[0].Questions[0];
        Navigate(HomeTab, new()); await Ask(q);
        Require(ReplyText.Text == pack.Entries[0].Answer, "Guide did not answer.");
        Render(this, "answer");
        await Ask(q + "，只给提示");
        Require(ReplyText.Text == pack.Entries[0].Hint, "Hint leaked.");
        Log("Pack, direct answer, hint passed");
        PackPicker.SelectedIndex = 0;
        StartDemo(this, new());
        Require(tracking.Snapshot().Target != null, "No demo lock");
        double worst = 1;
        for (int i = 0; i < 100; i++)
        {
            tracking.Push(demo!.Next(out var expected));
            var state = tracking.Snapshot();
            Require(state.Target != null, $"Demo target lost on frame {i}");
            worst = Math.Min(worst, IoU(state.Target!.Value, expected));
        }
        Require(worst > .5, "Practice drifted");
        UpdateView(); Render(this, "tracking");
        await Ask("圈这里");
        Require(CurrentNote(tracking.Snapshot())?.Style == MarkStyle.Circle, "Circle not attached.");
        UpdateView(); Render(this, "circle");
        await Ask("留言先存档");
        Require(CurrentNote(tracking.Snapshot()) is { Style: MarkStyle.Button, Text: "先存档" }, "Compact voice note not attached.");
        UpdateView(); Render(this, "annotation");
        await Ask("记住我的偏好 只给方向，不要剧透");
        await Ask("记住这局 橙色信标在月亮旁边");
        string scope = CurrentGameId;
        Require(memories.Player.Contains("只给方向") && memories.For(scope).Notes.Contains("橙色信标"), "Explicit notes missing.");
        Require(!memories.Recall("another", "橙色信标").Contains("月亮"), "Note crossed games.");
        memories.Remember(scope, "先往哪边走？", "试试朝信标靠近。");
        ShowMemory(this, new());
        Require(TurnList.Text.Contains("朝信标") && !ShareMemory.IsEnabled && !StateEnabled.IsEnabled && !AutoImage.IsEnabled, "Memory scope failed");
        Render(this, "memory");
        ShowPlay(this, new()); Render(this, "play");
        ShowHome(this, new());
        PublishOpening("要我帮忙找线索吗？", "本机 · 主动搭话", false, false);
        var turn = ContextFor("好啊", tracking.Snapshot());
        Require(turn.Opening?.Contains("找线索") == true && turn.Memory?.Contains("只给方向") == true, "Lost conversation turn.");
        ForgetOpening();
        Require(ContextFor("继续", tracking.Snapshot()).Opening == null, "Cancelled chat retained.");
        Log("Circle, button label, scoped memory, proactive follow-up and offline grants passed");
        await Ask("这局目标是找到补给站");
        Require(board.Goal == "找到补给站" && new PlayerMemory(folder).For(scope).Goal == board.Goal, "Goal not saved");
        await Ask("三分钟后提醒我看地图");
        Require(board.Count == 1 && Evidence.Text.Contains("未发送"), "Local timer not armed.");
        await Ask("取消计时");
        Require(board.Count == 0, "Timer cancellation did not reach the board.");
        await Ask("目标完成了");
        Require(board.Goal == "" && new PlayerMemory(folder).For(scope).Goal == "", "Goal not completed.");
        OpenTasks(this, new()); Render(this, "task-home");
        ToggleDemo(this, new());
        AdvanceDemo(rehearsalStart + 2000);
        Require(rehearsal!.Events.All(x => x.Origin != "提醒"), "Single noisy observation triggered an alert.");
        AdvanceDemo(rehearsalStart + 8000);
        Require(rehearsal.Events.Count(x => x.Origin == "提醒") == 2, "Expected status and light alerts.");
        Render(this, "task-live");
        AdvanceDemo(rehearsalStart + 15000);
        Require(rehearsal.Events.Count(x => x.Origin == "提醒") == 3 &&
            rehearsal.Events.Count(x => x.Origin.EndsWith("复核")) == 2 && board.Count == 0, "Demo results or isolation failed.");
        Log("15s drill: " + string.Join(" | ", rehearsal.Events.Where(x => x.Origin == "提醒" || x.Origin.EndsWith("复核"))));
        TaskPanel.ScrollToEnd(); Render(this, "task-recap");
        StopDemo(); ShowHome(this, new());
        Log("Goal, command routing, demo isolation, 3 notices and 2 verifications passed");
        using (var stage = new StageRun())
        {
            foreach (int t in new[] { 3000, 6800, 9400, 11000, 15000, 20000 })
            {
                stage.Advance(t);
                if (t == 3000) Require(!stage.Tasks.CanCorrect, "One noisy sample escaped.");
                if (t == 9400) Require(!stage.Tasks.ButtonConfirmed, "Alerted before lighting.");
                if (t == 11000) Require(stage.Tasks.ButtonConfirmed, "No optical confirmation.");
                var frame = new RenderTargetBitmap(1280, 720, 96, 96, PixelFormats.Pbgra32);
                frame.Render(stage.View);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(frame));
                using var f = File.Create(Path.Combine(folder, $"stage-{t}.png")); png.Save(f);
            }
            Require(stage.Tasks.Events.Count(x => x.Origin == "提醒") == 2 &&
                stage.Tasks.Events.Count(x => x.Origin.EndsWith("复核")) == 2 &&
                stage.Tasks.LatestRecovery?.Message.Contains("92%") == true &&
                !stage.Tasks.ButtonConfirmed && board.Count == 0, "Stage results or isolation failed.");
            Log("Stage: " + string.Join(" | ", stage.Tasks.Events));
        }
        var editor = new GuideEditor(pack, tracking.Snapshot().Latest);
        Offscreen(editor); Render(editor, "editor"); editor.Close();
        tracking.Push(demo!.Next(out _, true));
        Require(tracking.Snapshot().Target == null, "Retained stale marker");
        Require(CurrentNote(tracking.Snapshot()) == null, "Retained stale annotation");
        Log($"Practice IoU minimum {worst:F3}, occlusion passed");
        Stop();
        Navigate(ModelsTab, new()); Render(this, "models");
        Navigate(CloudTab, new());
        Require(forceOffline && !ApplyCloud.IsEnabled && !ProbeButton.IsEnabled && !loadedCatalog &&
            connecting == null && remote == null && ShareImage.IsChecked != true, "Offline lock failed");
        Render(this, "cloud");
        catalog = [new("workbuddy/auto", false), new("codex/example", true)];
        FilterModels(CodexButton, new());
        Require(GatewayModel.Items.Count == 1 && WireFormat.SelectedIndex == 1, "Codex selection failed");
        ShareImage.IsChecked = true;
        FilterModels(WorkBuddyButton, new());
        Require(GatewayModel.Items.Count == 1 && WireFormat.SelectedIndex == 0 && ShareImage.IsChecked != true,
            "WorkBuddy selection failed");
        UseCloud(this, new()); LoadCatalog(this, new()); ProbeConnection(this, new());
        Require(remote == null && connecting == null && !loadedCatalog, "Unexpected external connection");
        ResetConnector(false);
        ApiSecret.Password = "test-only";
        ApiUrl.Text = "https://example.invalid/v1";
        Require(ApiSecret.Password.Length == 0 && !ApplyCloud.IsEnabled, "Secret was retained across endpoints");
        ResetConnector(true);
        Log("Offline lock, Magpie filters, sharing reset and API key clearing passed");
        LauncherChecks();
        Navigate(LauncherTab,new()); Render(this, "launcher");
        Require(LauncherHost.IsVisible && LauncherHost.Content != null && !FullDisplayActive, "No launcher");
        popularGames = true; RefreshLauncher(); Render(this, "popular"); popularGames = false;
        Navigate(RoutingTab,new()); Render(this,"routing-input");
        RefreshRouting("输出"); Render(this,"routing-output");
        RefreshRouting("AI 来源"); Render(this,"routing-sources");
        Require(RoutingHost.IsVisible && RoutingHost.Content != null, "No channel settings");
        ShowOtherSettings(); Render(this,"other-settings");
        NewGameChat("山谷漫游");
        Require(CurrentGameId == "山谷漫游" && !QuestionTile.IsVisible, "Chat lost scope");
        memories.SetProfile(null,new("简短","旅行伙伴","每次只提示一步"));
        memories.SetProfile("山谷漫游",new("温和","向导","留意隐藏小路","local"));
        memories.AddPlayTime("山谷漫游",156000,true);
        await Ask("记录进度 北门外");
        await Ask("游戏统计");
        Require(ReplyText.Text.Contains("北门外") && ReplyText.Text.Contains("2 分") && GameModelOverride=="local","Stats or game override missing");
        MarketData.Add("clues");
        MarketData.Enable("clues","山谷漫游", true);
        MarketData.Review("clues",5,"只给方向，很合适");
        string personalized = WithGameInstructions("这扇门怎么开",false);
        Require(personalized.Contains("隐藏小路") && personalized.Contains("无剧透") && WithGameInstructions("问题",true)=="问题", "Profile/skill permission error");
        UpdateRecentGames(); ShowStats(this,new()); Render(this, "stats");
        ShowRecommendations(this,new()); Render(this, "discover");
        ConfigureGame("山谷漫游"); Render(this,"configuration");
        EditGameProfile(null); Render(this,"personality");
        OpenGameNotes("山谷漫游"); Render(this,"layers");
        OpenSkillsFor("山谷漫游"); Render(this,"market");
        var reviewDialog=SkillReviewWindow(MarketData.Browse("山谷漫游").First(x=>x.Skill.Id=="clues"), _=>{});
        Offscreen(reviewDialog); Render(reviewDialog,"market-review"); reviewDialog.Close();
        NewGameChat("城市竞速");
        string other = WithGameInstructions("这扇门怎么开",false);
        Require(other.Contains("旅行伙伴") && !other.Contains("隐藏小路") && !other.Contains("无剧透") &&
            GameModelOverride=="" && !GameOverview("城市竞速").Contains("北门外"), "Game profile leaked");
        // Simulate scope ownership only. Never start monitor capture for tests.
        displayOwner = new("山谷漫游", @"C:\Fixture\Demo.exe", "");
        if (PackPicker.Items.Count > 1) PackPicker.SelectedIndex = 1;
        Require(CurrentGameId == "山谷漫游" && GameModelOverride == "local" && !AllowRemoteImage,
            "Changing guides reassigned the display preview.");
        PackPicker.SelectedIndex = 0;
        displayOwner = null;
        Log("Simulated display preview stayed local and kept the game scope across guide changes");
        MarketData.Remove("clues"); MarketData.Review("clues",0,"");
        memories.SetProfile(null,new()); memories.SetProfile("山谷漫游",new()); UseScope(null);
        Log("Launcher, channel settings, statistics, progress, profile inheritance, skill isolation and review passed");
        Navigate(KeysTab, new()); Render(this, "keys");
        ShowAbout(this, new()); Render(this, "about");
        Navigate(HomeTab, new()); Width = MinWidth; Height = MinHeight; StartDemo(this, new());
        Render(this, "compact"); Stop();
        if (windowTest) await CaptureCheck(Log);
        if (vision) await ModelCheck(Log);
        Log("PASS");
    }
    private static double IoU(Region box, Region expected)
    {
        static Rect Area(Region r) => new(r.X, r.Y, r.Width, r.Height);
        var intersection = Rect.Intersect(Area(box), Area(expected));
        if (intersection.IsEmpty) return 0;
        double overlap = intersection.Width * intersection.Height;
        return overlap / (box.Width * box.Height + expected.Width * expected.Height - overlap);
    }

    internal async Task Soak(string folder, int seconds)
    {
        string log = Path.Combine(folder, "desktop-soak.jsonl");
        var process = Process.GetCurrentProcess();
        int frames = 0, tracked = 0, cycles = 0;
        long last = 0;
        var clock = Stopwatch.StartNew();
        void Sample(string status)
        {
            process.Refresh();
            var stats = new
            {
                status,
                pid = process.Id,
                utc = DateTimeOffset.UtcNow,
                elapsed = clock.Elapsed.TotalSeconds,
                cycles,
                frames,
                tracked,
                fps = frames / clock.Elapsed.TotalSeconds,
                privateMiB = process.PrivateMemorySize64 / 1048576d,
                managedMiB = GC.GetTotalMemory(false) / 1048576d,
                workingMiB = process.WorkingSet64 / 1048576d,
                process.HandleCount,
                cpu = process.TotalProcessorTime.TotalSeconds
            };
            File.AppendAllText(log, JsonSerializer.Serialize(stats) + Environment.NewLine);
        }
        void Count(object? s, EventArgs e)
        {
            var snap = tracking.Snapshot();
            if (snap.Latest == null || snap.Latest.Timestamp == last) return;
            last = snap.Latest.Timestamp; frames++;
            if (snap.Target != null) tracked++;
        }
        tick.Tick += Count;
        tick.Start();
        try
        {
            int next = 5;
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                PackPicker.SelectedIndex = 1;
                await Ask(active!.Entries[cycles % 20].Questions[0]);
                if (string.IsNullOrWhiteSpace(ReplyText.Text) || !(Evidence.Text.StartsWith("本地攻略") || Evidence.Text.StartsWith("游戏包"))) throw new IOException("Guide check failed");
                PackPicker.SelectedIndex = 0;
                StartDemo(this, new()); cycles++;
                var until = Math.Min(clock.Elapsed.TotalSeconds + 30, seconds);
                while (clock.Elapsed.TotalSeconds < until)
                {
                    await Task.Delay(250);
                    if (clock.Elapsed.TotalSeconds >= next) { Sample("sample"); next = next == 5 ? 60 : next + 60; }
                }
                Stop();
            }
            Sample("done");
        }
        finally { tick.Stop(); tick.Tick -= Count; process.Dispose(); }
    }
    private async Task CaptureCheck(Action<string> log)
    {
        // Use a small dedicated fixture. No activation, no keyboard registration, no user windows.
        var sourceImage = new Image { Stretch = Stretch.Fill };
        var synthetic = new Window
        {
            Title = "Game Agent · 本地测试画面",
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            Width = 480,
            Height = 270,
            Left = 12,
            Top = 12,
            ShowInTaskbar = false,
            ShowActivated = false,
            Content = sourceImage
        };
        var scene = new Practice();
        sourceImage.Source = FrameImages.Image(scene.Next(out var expected));
        synthetic.Show();
        var selected = new GameWindow(new WindowInteropHelper(synthetic).Handle, (uint)Environment.ProcessId, synthetic.Title);
        int frames = 0;
        using var capture = new WindowCapture(selected);
        string? error = null;
        capture.Lost += reason => Volatile.Write(ref error, reason);
        capture.Captured += f => { tracking.Push(f); Interlocked.Increment(ref frames); };
        try
        {
            capture.Start();
            for (int i = 0; i < 100 && Volatile.Read(ref frames) == 0 && Volatile.Read(ref error) == null; i++)
            {
                await Task.Delay(45);
                sourceImage.Source = FrameImages.Image(scene.Next(out expected));
            }
            var state = tracking.Snapshot();
            if (state.Latest == null) throw new IOException("WGC no frames " + error);
            log($"WGC {state.Latest.Width}x{state.Latest.Height}");
            // Stabilize the selected source for an exact start.
            for (int i = 0; i < 5; i++)
            {
                sourceImage.Source = FrameImages.Image(scene.Next(out expected)); await Task.Delay(90);
            }
            if (!tracking.Mark(tracking.Snapshot(), expected)) throw new IOException("Cannot initialize fixture marker.");
            int before = frames, locked = 0;
            var elapsed = Stopwatch.StartNew();
            for (int i = 0; i < 60; i++)
            {
                sourceImage.Source = FrameImages.Image(scene.Next(out expected));
                await Task.Delay(32);
                if (tracking.Snapshot().Target is { } box && IoU(box, expected) > .5) locked++;
            }
            double fps = (frames - before) / elapsed.Elapsed.TotalSeconds;
            var lost = Stopwatch.StartNew();
            for (int i = 0; i < 20 && tracking.Snapshot().Target != null; i++)
            {
                sourceImage.Source = FrameImages.Image(scene.Next(out _, true)); await Task.Delay(16);
            }
            log($"WGC frames {frames}, {fps:F1} fps, {locked}/60 visible samples, retract {lost.Elapsed.TotalMilliseconds:F0} ms, cleared {tracking.Snapshot().Target == null}");
            if (error != null || frames < 10 || locked < 45 || tracking.Snapshot().Target != null)
                throw new IOException("Window fixture failed " + error);
            // Exercise the actual scaled capture path. Vary the meter to generate fresh
            // frames even when the OS suppresses duplicate presents of a static window.
            var fixture = new WatchPractice();
            async Task<Frame> ShowPad(bool bright, int index)
            {
                var input = fixture.At(Environment.TickCount64, bright, 61 + index % 5);
                sourceImage.Source = FrameImages.Image(input);
                await Task.Delay(110);
                return tracking.Snapshot().Latest ?? throw new IOException("No WGC button frame.");
            }
            for (int i = 0; i < 6; i++) await ShowPad(false, i);
            var pad = new TaskBoard();
            var dark = await ShowPad(false, 0);
            if (!pad.Watch(dark, WatchPractice.Button)) throw new IOException("Cannot arm WGC watch.");
            var notices = new List<Notice>();
            for (int i = 0; i < 26; i++)
            {
                var deliveredFrame = await ShowPad(i >= 5 && i < 18, i);
                pad.Advance(Environment.TickCount64, true);
                pad.ObserveLight(deliveredFrame);
                if (pad.Take(true) is { } notification) notices.Add(notification);
                if (i < 5 && notices.Count > 0) throw new IOException("False positive on dark captured button.");
            }
            if (notices.Count != 1 || notices[0].Key != "light" || !pad.Events.Any(x => x.Origin == "画面复核"))
                throw new IOException("WGC alert or recovery failed. " + pad.Timeline());
            log("WGC brightness: 26 updates, no early alert, one notification and one confirmed return to dark.");
            var overlay = new Overlay { WindowStartupLocation = WindowStartupLocation.Manual, Left = -17000, Top = -17000, Width = 480, Height = 270 };
            overlay.Show(); overlay.Render(expected, "浮层自检");
            var handle = new WindowInteropHelper(overlay).Handle;
            if ((Native.GetStyle(handle, -20) & 0x08000020) != 0x08000020) throw new IOException("Overlay styles failed");
            overlay.BeginSelection();
            if ((Native.GetStyle(handle, -20) & 0x20) != 0) throw new IOException("Selection style failed");
            overlay.Clear(); overlay.Close(); log("Overlay noactivate, click through and selection passed");
            capture.Dispose(); tracking.Clear(true);
            LauncherCaptureCheck(selected, log); tick.Start();
            try
            {
                for (int i = 0; i < 40; i++)
                {
                    sourceImage.Source = FrameImages.Image(scene.Next(out expected));
                    await Task.Delay(45);
                }
                await Task.Delay(480);
                if (displayed == null || tracking.Snapshot().Latest == null) throw new IOException("Lost still frame in UI queue.");
                int oldWidth = displayed.Width;
                synthetic.Width = 352;
                synthetic.Height = 198;
                for (int i = 0; i < 50 && displayed?.Width == oldWidth; i++)
                {
                    sourceImage.Source = FrameImages.Image(scene.Next(out expected));
                    await Task.Delay(45);
                }
                if (displayed == null || displayed.Width == oldWidth) throw new IOException("Resized source did not recover.");
                log($"Capture pool resized {oldWidth} -> {displayed.Width}");
                void VerifyWaiting()
                {
                    if (!Native.IsIconic(selected.Handle) || game?.Handle != selected.Handle || game.Pid != selected.Pid ||
                        source != null || displayed != null || Preview.Source != null || tracking.Snapshot().Latest != null)
                        throw new IOException("Minimized window must retain the selection without a capture session or preview.");
                }

                async Task RestoreAndCheck(WindowCapture? previousSource, Frame? previousFrame)
                {
                    long restoredAt = Environment.TickCount64;
                    synthetic.WindowState = WindowState.Normal;
                    for (int i = 0; i < 100 && (displayed == null || Preview.Source == null); i++)
                    {
                        sourceImage.Source = FrameImages.Image(scene.Next(out expected));
                        await Task.Delay(45);
                    }
                    if (game?.Handle != selected.Handle || game.Pid != selected.Pid ||
                        new WindowInteropHelper(synthetic).Handle != selected.Handle ||
                        source == null || ReferenceEquals(source, previousSource) ||
                        displayed == null || ReferenceEquals(displayed, previousFrame) || displayed.Timestamp < restoredAt ||
                        Preview.Source == null || !ReferenceEquals(displayed, tracking.Snapshot().Latest))
                        throw new IOException("Restore did not deliver a fresh frame from a new session on the selected window.");
                }

                var oldSource = source;
                var oldFrame = displayed;
                synthetic.WindowState = WindowState.Minimized;
                await Task.Delay(300);
                if (tracking.Snapshot().Latest != null || Preview.Source != null) throw new IOException("Minimize retained a frame.");
                VerifyWaiting();
                log("Main window delivery, static preview and minimize clearing passed");
                Stop();
                Query.Text = "看看这个按钮";
                Connect(selected);
                await Task.Delay(300);
                if (Query.Text != "看看这个按钮" || SelectButton.Visibility == Visibility.Visible || SourceButton.Visibility != Visibility.Visible)
                    throw new IOException("Draft or window picker state lost when connecting.");
                Query.Clear();
                log("Connecting preserves the unsent draft and leaves one window picker");
                VerifyWaiting();
                await RestoreAndCheck(oldSource, oldFrame);
                log("Selecting a minimized window waits until restore, then delivers a fresh WGC preview");
                oldSource = source;
                oldFrame = displayed;
                synthetic.WindowState = WindowState.Minimized;
                await Task.Delay(300);
                VerifyWaiting();
                await RestoreAndCheck(oldSource, oldFrame);
                log("Second restore reconnected the same window without reusing the previous frame");
                memories.SetProfile("仅本机测试",new("","","","local"));
                ActivateGame("仅本机测试");
                var retained = displayed;
                FreezeFrame(FreezeButton, new());
                if (source != null || game != null || retained == null ||
                    !ReferenceEquals(retained, tracking.Snapshot().Latest) || Preview.Source == null ||
                    asking != null || remote != null)
                    throw new IOException("Freeze failed to detach the game, or changed the selected frame.");
                if (CurrentGameId != "仅本机测试" || GameModelOverride != "local" || AllowRemoteImage)
                    throw new IOException("Freeze lost the game or its local-only policy.");
                NewGameChat("城市竞速");
                if (CurrentGameId != "城市竞速" || tracking.Snapshot().Latest != null || Preview.Source != null ||
                    stillOwner != null) throw new IOException("A previous game's still leaked to the next game.");
                log("Freeze retained the selected still and local-only policy. Changing games cleared the frame and stopped live capture");
            }
            finally { tick.Stop(); Stop(); }
        }
        finally { capture.Dispose(); synthetic.Close(); tracking.Clear(true); }
    }
    private async Task ModelCheck(Action<string> log)
    {
        if (!model.IsInstalled) throw new IOException("Missing local models.");
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var clock = Stopwatch.StartNew();
        await model.StartAsync(stop.Token); log($"Engine loaded {clock.Elapsed.TotalSeconds:F3} s");
        var scene = new Practice();
        var engine = new Questions(model, FrameImages.Jpeg);
        var times = new List<double>();
        for (int i = 0; i < 7; i++)
        {
            for (int k = 0; k < 22; k++) scene.Next(out _);
            tracking.Clear(true);
            var f = scene.Next(out var expected, i == 6); tracking.Push(f);
            var input = tracking.BeginQuestion();
            clock.Restart();
            var reply = await engine.Ask("橙色圆形信标在哪里？请标记它。", input, new GameContext("寻迹练习", null, null), stop.Token);
            var seconds = clock.Elapsed.TotalSeconds;
            double iou = reply.Box == null ? 0 : IoU(reply.Box.Value, expected);
            if (i < 6 && iou >= .5) times.Add(seconds);
            log(JsonSerializer.Serialize(new { index = i, seconds, reply.Text, reply.Box, expected, visible = i < 6, iou }));
            tracking.EndQuestion(input);
            if (i == 6 && reply.Box.HasValue) throw new IOException("False positive on the occluded sample.");
        }
        times.Sort();
        log($"Correct >=0.5 {times.Count}/6, median {(times.Count == 0 ? 0 : (times[(times.Count - 1) / 2] + times[times.Count / 2]) / 2):F3}s");
        if (times.Count < 5) throw new IOException("Fewer than five practice targets localized.");
        // This pass runs the actual UI request while frames continue to arrive.
        Stop();
        var moving = new Practice();
        tracking.Push(moving.Next(out var position));
        var askingNow = Ask("橙色圆形信标在哪里？请标记它。");
        int count = 0;
        clock.Restart();
        while (!askingNow.IsCompleted && clock.Elapsed.TotalSeconds < 40)
        {
            await Task.Delay(66);
            tracking.Push(moving.Next(out position));
            count++;
        }
        await askingNow;
        var actual = tracking.Snapshot().Target;
        var agreement = actual.HasValue ? IoU(actual.Value, position) : 0;
        log($"Live moving question {count} frames, {clock.Elapsed.TotalSeconds:F3}s, final IoU {agreement:F3}");
        if (agreement < .5) throw new IOException("Delayed answer did not lock the moving target.");
        for (int i = 0; i < 30; i++)
        {
            await Task.Delay(66);
            tracking.Push(moving.Next(out position));
            if (tracking.Snapshot().Target is not { } match || IoU(match, position) < .5)
                throw new IOException($"Lost live moving target at {i}.");
            if (i == 29) log("Live moving tracking 30/30");
        }
        tracking.Push(moving.Next(out _, true));
        if (tracking.Snapshot().Target != null) throw new IOException("Live marker stayed after occlusion.");
        Stop();
    }
}
