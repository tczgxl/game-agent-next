using System.Windows;
using System.Windows.Controls;
using System.Text.RegularExpressions;
using GameAgent.Session;
using GameAgent.Inference;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private MarkNote? markNote;
    private long noteGeneration = -1;
    private GameStateApi? stateApi;
    private StateSample? sample;
    private CancellationTokenSource? polling;
    private long pollAfter, statusAfter;
    private bool toolsReady;
    private bool StateAllowed => CanReadFeed && Policy.External && Policy.ShareState && !forceOffline && !FullDisplayActive && remote != null && game != null && stateApi != null &&
        routing.Enabled(ModelChannel.State) && routing.Choice(ModelChannel.State) != RoutingPolicy.Local && ShareState.IsChecked == true;
    private bool AutoAllowed => AllowRemoteImage && !HasRoutedModels && remote != null && game != null && Companion != null &&
        preferences.Proactive && ShareFrame && AutoImage.IsChecked == true;

    private void InitCompanionTools()
    {
        memories = new(dataRoot);
        TurnLimit.ItemsSource = Enumerable.Range(0, 21).ToArray();
        ChatPace.SelectedIndex = Math.Clamp(preferences.Pace, 0, 2);
        AutoChat.IsChecked = preferences.Proactive;
        int port = preferences.StatePort is >= 1024 and <= 65535 ? preferences.StatePort : GameStateApi.DefaultPort;
        StatePort.Text = port.ToString();
        StateEnabled.IsEnabled = StatePort.IsEnabled = !forceOffline;
        StateEnabled.IsChecked = preferences.StateOn && !forceOffline;
        if (StateEnabled.IsChecked == true) stateApi = new(port);
        toolsReady = true;
    }

    private void ShowPlay(object s, RoutedEventArgs e) => Navigate(PlayTab, e);
    private void PracticeMarks(object s, RoutedEventArgs e) { ShowHome(s, e); StartDemo(s, e); CircleTarget(s, e); }
    private void SetNote(MarkNote? style)
    {
        noteGeneration = tracking.Snapshot().Generation;
        markNote = style;
    }

    private MarkNote? CurrentNote(Scene view) =>
        noteGeneration == view.Generation && view.Target != null ? markNote : null;

    private void CircleTarget(object s, RoutedEventArgs e) => ApplyStyle(new(MarkStyle.Circle, ""));
    private void ArrowTarget(object s, RoutedEventArgs e) => ApplyStyle(new(MarkStyle.Arrow, ""));
    private void LabelTarget(object s, RoutedEventArgs e) => ApplyStyle(new(MarkStyle.Button, PinText.Text.Trim()));

    private void ApplyStyle(MarkNote style)
    {
        string? error = ChangeMark(style);
        if (error != null) { Note.Text = error; return; }
        ShowHome(this, new());
        UpdateView();
        Note.Text = "已更新当前标记。按 Esc 清除。";
    }

    private string? ChangeMark(MarkNote style)
    {
        if (!routing.Enabled(style.Style == MarkStyle.Button ? ModelChannel.Label : ModelChannel.Box))
            return "该标记类型已关闭，可在「设置 → 输出」重新开启。";
        if (style.Style == MarkStyle.Button && string.IsNullOrWhiteSpace(style.Text))
            return "请输入要显示的留言。";
        if (tracking.Snapshot().Target == null || stale)
            return "请先在预览中拖框选中目标，或在游戏中按 " + keys[2] + " 框选。";
        AbortQuestion();
        SetNote(style);
        hidden = false;
        return null;
    }

    private string? LocalCommand(string question, out string category)
    {
        category = "本机委托";
        if (GameInfoCommand(question) is { } gameReply) { category = "游戏助手"; return gameReply; }
        if (TaskTools.Parse(question) is { } intent) return RunTask(intent);
        string q = question.Trim().TrimEnd('。','！','!','？','?');
        q = Regex.Replace(q, @"^(?:哦?鲸鲸|请你|帮我)[\s，,]*", "");
        if (q is "上次玩到哪了" or "上次玩到哪里了" or "上次玩到哪" or "我的目标" or "上次目标")
        {
            BindBoard();
            return (board.Goal.Length == 0 ? "暂无未完成目标。" : "当前目标是" + board.Goal + "。") +
                (lastRecap.Length == 0 ? "" : "\n上次记录 · " + lastRecap);
        }
        category = "分层记忆";
        string? saved = MemoryCommand(q);
        if (saved != null) return saved;
        category = "游戏状态";
        if (q is "游戏状态" or "查看游戏状态" or "当前状态" or "读一下游戏状态")
            return StateFor(tracking.Snapshot())?.Summary() ?? "当前没有匹配的游戏状态。请连接游戏并检查状态插件。";
        category = "画面标注";
        if (q is "圈这里" or "圈住这里" or "圈起来" or "圈住这个目标")
            return ChangeMark(new(MarkStyle.Circle, "")) ?? "圈好啦。";
        if (q.StartsWith("留言"))
        {
            string pin = q[2..].Trim(' ', '：', ':', '，', ',', '「', '『', '“', '」', '』', '”');
            if (pin.Length is < 1 or > 14) return "请输入一到十四个字的留言。";
            return ChangeMark(new(MarkStyle.Button, pin)) ?? "留言放在目标旁边了。";
        }
        category = "游戏包";
        return CenterAnswer(question);
    }

    private void ChangeState(object sender, RoutedEventArgs e)
    {
        if (forceOffline) { Note.Text = "离线启动已锁定外部接口。"; return; }
        if (!int.TryParse(StatePort.Text, out int port) || port is < 1024 or > 65535)
        {
            StatePort.Text = preferences.StatePort.ToString();
            StateEnabled.IsChecked = stateApi != null;
            Note.Text = "端口需要在 1024 至 65535 之间。"; return;
        }
        ForgetOpening(); AbortQuestion(); CancelPoll();
        ShareState.IsChecked = false;
        stateApi?.Dispose();
        stateApi = StateEnabled.IsChecked == true ? new(port) : null;
        preferences = preferences with { StateOn = stateApi != null, StatePort = port };
        Store(); RefreshTools(); RefreshRoute();
    }

    private void GrantChanged(object s, RoutedEventArgs e)
    {
        AbortQuestion();
        ForgetOpening();
        sharedMemoryId = ShareMemory.IsChecked == true ? CurrentGameId : null;
        RefreshTools();
        RefreshRoute();
        Note.Text = $"本次外部问答    {ActiveScope}。未勾选的资料不会随问题发送。";
    }

    private void RevokeExtras()
    {
        FreeChatRequest();
        ForgetOpening();
        AutoImage.IsChecked = ShareMemory.IsChecked = ShareState.IsChecked = false;
        sharedMemoryId = null;
    }

    private void ResetSessionTools()
    {
        RevokeExtras();
        CancelPoll();
        gameAlias = null;
        detector.Reset();
        nextSample = 0;
        priorStateAt = null; priorChatState = null;
        cues = new();
        SetNote(null);
    }

    private void RefreshTools()
    {
        if (!toolsReady) return;
        ChatToggle.Visibility = Companion != null ? Visibility.Visible : Visibility.Collapsed;
        ChatToggle.Content = preferences.Proactive ? "主动聊天开" : "主动聊天关";
        ChatToggle.ToolTip = "切换鲸鲸主动搭话。可在「陪玩与标注」调整频率。";
        bool externalAvailable = remote != null && !forceOffline && !FullDisplayActive && GameModelOverride != RoutingPolicy.Local;
        bool live = externalAvailable && game != null;
        AutoImage.IsEnabled = live && !HasRoutedModels && ShareFrame && preferences.Proactive && Companion != null;
        if (!AutoImage.IsEnabled) AutoImage.IsChecked = false;
        ShareState.IsEnabled = live && CanReadFeed && Policy.ShareState && stateApi != null && routing.Enabled(ModelChannel.State) && routing.Choice(ModelChannel.State) != RoutingPolicy.Local;
        ShareMemory.IsEnabled = externalAvailable && Policy.ShareMemory && (editingGame == null || editingGame == CurrentGameId);
        string service = remote == null ? "本机" : ShortName(remote.Label);
        ChatInfo.Text = HasRoutedModels ? "单独指定了通道或游戏模型，主动搭话只使用本机事件。手动问答可选择附图。" :
            AutoImage.IsEnabled ?
            $"勾选后，搭话时会自动把当前一帧发给 {service}，可能消耗额度。未勾选时只使用本地事件。" :
            "默认在本机搭话，不主动外发画面。启用鲸鲸和外部视觉模型，再「连接并附图」即可单独授权主动看图。";
        MemoryScope.Text = !externalAvailable ? "本机问答会参考玩家偏好和当前游戏的相关记忆。" :
            $"当前问答为「{CurrentGameId}」。勾选后，{service} 可收到相关记忆、进度、游戏指令与技能。改用其他模型需再次确认。停止或换窗口后重置。";
        MemoryBadge.Content = MemoryAllowed ? "记忆已分享" : "分层记忆";
        MemoryBadge.ToolTip = $"当前游戏    {CurrentGameId}。点击管理玩家偏好、游戏笔记和保留轮数。";
        UpdateStateBadge(tracking.Snapshot());
    }

    private GameState? StateFor(Scene scene)
    {
        if (!CanReadFeed || game is not { Available:true } g || sample == null || source == null || stale ||
            scene.Latest is not { } f || sample.Pid != g.Pid) return null;
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long frameMs = now - (Environment.TickCount64 - f.Timestamp);
        return sample.Matches(g.Pid, g.AppName, frameMs, now) ? sample.Data : null;
    }

    private void UpdateStateBadge(Scene scene)
    {
        var data = StateFor(scene);
        StateBadge.Content = StateLink.Text = !CanReadFeed ? "状态已关" : game == null ? "状态 API" :
            data == null ? "状态未连接" : StateAllowed ? "状态已分享" : "状态在线";
        StateDetail.Text = data?.Summary() ?? (!routing.Enabled(ModelChannel.State) ? "设置中的 API 输入已关闭。" : forceOffline ? "本次为离线模式。" :
            stateApi == null ? "本地接口已关闭。" : !CanReadFeed ? "请在游戏管理中心启用本游戏的读取权限与状态接口。" : game == null ? "选中游戏窗口后，自动匹配场景、位置和资源。" :
            "尚未收到与所选窗口匹配的新数据。请确认游戏插件已运行。");
        StateBadge.ToolTip = StateDetail.Text;
    }

    private void CancelPoll()
    {
        polling?.Cancel();
        polling = null; sample = null;
        pollAfter = statusAfter = 0;
    }

    private async void PollState(GameWindow target, GameStateApi client)
    {
        using var request = new CancellationTokenSource();
        polling = request;
        try
        {
            if (!CanReadFeed) return;
            var settings = Policy;
            string scope = CurrentGameId;
            StateSample? result;
            if (settings.Feed==GameFeed.ZeroLog)
            {
                var data=await ZeroBridge.ReadAsync(target.Pid,target.AppName,request.Token);
                result=data==null?null:new(data,target.Pid,target.AppName,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            }
            else if (settings.Feed==GameFeed.Loopback && settings.Port!=preferences.StatePort)
            {
                using var custom = new GameStateApi(settings.Port);
                result=await custom.ReadAsync(request.Token);
            }
            else result=await client.ReadAsync(request.Token);
            if (polling != request || closing || !ReferenceEquals(game, target) || scope!=CurrentGameId ||
                settings!=Policy || !CanReadFeed) return;
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            sample = result != null && result.Matches(target.Pid, target.AppName, now, now) ? result : null;
            if (sample == null) pollAfter = Environment.TickCount64 + 3500;
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        finally { if (polling == request) polling = null; }
    }
}
