using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GameAgent.Session;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private TaskBoard board = new();
    private string? boardId;
    private string lastRecap = "";
    private long boardNext, boardRefresh;
    private readonly SceneCues taskScenes = new();
    private readonly HashSet<string> delegatedResources = [];
    private Notice? talkingNotice;
    private bool boardUsed;
    private int renderedRevision = -1;
    private TaskBoard? renderedBoard;
    private Frame? watchedPreview;

    private void BindBoard()
    {
        string id = CurrentGameId;
        if (boardId == id) return;
        EndBoard();
        boardId = id;
        var notes = memories.For(id);
        lastRecap = notes.LastSession;
        board.SetGoal(notes.Goal, true);
        if (game != null) board.Log("连接", "已选择当前游戏窗口");
        RefreshBoard();
    }

    private long writtenTime;
    private long lastTimeAttempt;
    private bool countedSession;
    private void SavePlayTime(bool force)
    {
        if (game == null || boardId is null or "未识别窗口" || board.Played <= writtenTime ||
            !force && board.Played - Math.Max(writtenTime, lastTimeAttempt) < 60000 || NoStatistics) return;
        lastTimeAttempt = board.Played;
        if (memories.For(boardId).Limit == 0) { writtenTime = board.Played; return; }
        if (WriteNotes(() => memories.AddPlayTime(boardId, board.Played - writtenTime, !countedSession)))
        {
            countedSession = true;
            writtenTime = board.Played;
        }
    }
    private void EndBoard(bool archive = true)
    {
        if (archive) SavePlayTime(true);
        lastTimeAttempt = writtenTime = 0;
        countedSession = false;
        if (archive && boardId != null && (boardUsed || game != null && board.Played >= 30000) && boardId != "未识别窗口" && board.Played > 0)
        {
            var note = DateTime.Now.ToString("MM-dd HH:mm") + "  " + board.Summary();
            WriteNotes(() => memories.SaveSession(boardId, note));
        }
        boardId = null;
        board = new();
        lastRecap = "";
        boardUsed = false;
        taskScenes.Reset();
        boardNext = boardRefresh = 0;
        talkingNotice = null;
        delegatedResources.Clear();
        TaskInput.Clear();
        BoardMessage("");
        WatchImage.Source = null;
        watchedPreview = null;
        EventRows.ItemsSource = TaskRows.ItemsSource = null;
        renderedBoard = null;
    }

    private string RunTask(TaskIntent intent)
    {
        if (intent.Kind == TaskKind.Invalid) return intent.Text;
        if (intent.Kind == TaskKind.Help) return string.Join("    /    ", TaskTools.Examples);
        BindBoard();
        bool connected = game != null || demo != null;
        if (!connected && intent.Kind is TaskKind.Monitor or TaskKind.Light or TaskKind.Timer or TaskKind.Silence)
            return "请先连接游戏窗口。只想试试的话，在「委托与复盘」点「体验 15 秒演示」。";
        string answer;
        switch (intent.Kind)
        {
            case TaskKind.Goal:
            case TaskKind.GoalDone:
                string id = CurrentGameId;
                if (id is "通用问答" or "未识别窗口") return "先在「游戏对话」顶部选定游戏名称，或连接游戏窗口。";
                bool done = intent.Kind == TaskKind.GoalDone;
                if (done && board.Goal.Length == 0) return "还没设目标，可以说「这局目标是完成支线任务」。";
                string goal = done ? "" : intent.Text;
                if (!WriteNotes(() => memories.SetGoal(id, goal, done))) return Note.Text;
                board.SetGoal(goal);
                answer = done ? "按你的确认，已完成这项目标。" : $"已记下「{id}」的目标，{goal}。";
                break;
            case TaskKind.Monitor:
                if (game == null || !CanReadFeed)
                    return "这个委托需要游戏窗口和本机状态 API，请到「陪玩与标注」检查连接。";
                delegatedResources.Add(intent.Metric);
                answer = board.Monitor(intent.Metric, intent.Value);
                if (StateFor(tracking.Snapshot()) == null) answer += "正在等游戏插件提供数据。";
                break;
            case TaskKind.Light:
                var current = tracking.Snapshot();
                if (current.Target is not { } box || current.Latest is not { } image || stale ||
                    game != null && (source == null || Environment.TickCount64 - image.Timestamp > MaxFrameAgeMs))
                    return $"请在游戏里按 {keys[2]} 框选一个固定位置的暗按钮，再说「这个按钮亮起时提醒我」。";
                answer = board.Watch(image, box) ? "我会盯住框选位置。按钮持续变亮时提醒你。" : "请重新框选一个稍大的按钮。";
                break;
            case TaskKind.Timer: answer = board.SetTimer(intent.Value, intent.Text); break;
            case TaskKind.Silence: PauseChat(); answer = board.Mute(intent.Value); break;
            case TaskKind.Resume: answer = board.Mute(0); break;
            case TaskKind.Status: return board.Status();
            case TaskKind.Timeline: return board.Timeline();
            case TaskKind.Recap: return board.Recap() + (lastRecap == "" ? "" : "\n上局 · " + lastRecap);
            case TaskKind.Cancel: answer = board.Cancel(intent.Metric); break;
            case TaskKind.CancelAll: answer = board.Cancel("all"); break;
            case TaskKind.Correction: answer = board.Correct(); break;
            default: return "请说「委托帮助」查看示例。";
        }
        boardUsed = true;
        RefreshBoard();
        return answer;
    }

    private void SuspendTasks()
    {
        board.Suspend();
        taskScenes.Reset();
        if (talkingNotice != null) { talkingNotice = null; Silence(); caption = ""; }
    }

    private bool MayInterrupt(long now) =>
        !closing && !hidden && !recording && !recognizing && asking == null && !escapeDown &&
        !hud.Selecting && dragging == null && prompt == null && installing == null &&
        (activeChat || (reading == null || readingAck) && (caption.Length == 0 || captionMood == HudMood.Verify || now >= captionUntil)) &&
        string.IsNullOrWhiteSpace(Query.Text) && string.IsNullOrWhiteSpace(promptDraft) &&
        !Down(TildeKey) && !Down(27);

    private void ObserveBoard(long now, Scene current, bool playing)
    {
        if (closing) return;
        bool practice = demo != null && IsActive && (Home.IsVisible || TaskPanel.IsVisible);
        if ((!playing && !practice) || hidden || stale || current.Latest == null)
            SuspendTasks();
        else if (now >= boardNext)
        {
            boardNext = now + 155;
            var data = StateFor(current);
            if (data is { Paused:true } or { Mode:"menu" }) { SuspendTasks(); return; }
            board.Advance(now, true);
            SavePlayTime(false);
            if (taskScenes.Observe(current.Latest)) board.ViewChanged();
            var previousRecovery = board.LatestRecovery;
            board.ObserveState(data, sample?.TimeMs);
            board.ObserveLight(current.Latest);
            if (talkingNotice != null && !board.Current(talkingNotice))
            {
                talkingNotice = null;
                Silence(); caption = "";
            }
            if (!testing && board.Take(MayInterrupt(now)) is { } notice)
            {
                ForgetOpening();
                cues.Quiet(now, Spacing);
                dismissed = false;
                QuestionTile.Visibility = Visibility.Visible;
                QuestionDisplay.Text = "鲸鲸 · 委托提醒";
                Sample.Visibility = WhalePreview.Visibility = Visibility.Collapsed;
                ReplyText.Text = notice.Text;
                Evidence.Text = notice.Proof + "  ·  " + TaskBoard.Clock(board.Played);
                ThreadScroll.ScrollToHome();
                Say(notice.Text, 5500, HudMood.Alert, notice.Proof);
                var spoken = notice.Key is "oxygen" or "health" or "fuel"
                    ? notice.Text.Split("只剩")[0] + "低于你设的阈值了。" : notice.Text;
                ReadAnswer(spoken, notice: notice);
                talkingNotice = notice;
                BoardMessage(notice.Text + "    /    " + notice.Proof);
                RefreshBoard();
            }
            else if (!testing && board.LatestRecovery is { } recovery && !ReferenceEquals(previousRecovery, recovery) &&
                     !activeChat && !dismissed && reading == null && MayInterrupt(now))
            {
                Say(recovery.Message, 2600, HudMood.Verify, "两次状态采样");
                BoardMessage(recovery.Message);
            }
        }
        if (TaskPanel.IsVisible && rehearsal != null) AdvanceDemo(now);
        if (now >= boardRefresh)
        {
            boardRefresh = now + 350;
            RefreshBoard();
        }
    }

    private void OpenTasks(object sender, RoutedEventArgs e) => Navigate(TaskTab, e);
    private void ShowTasks()
    {
        BindBoard();
        TaskPanel.ScrollToHome();
        RefreshBoard();
    }
    private void BoardMessage(string msg)
    {
        BoardResult.Text = msg;
        BoardCue.Visibility = msg.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ReplayBoard(object sender, RoutedEventArgs e)
    {
        if (rehearsal == null || demoMs < DemoEnd) return;
        StopDemo();
        ToggleDemo(sender, e);
    }
    private void FillTask(object sender, RoutedEventArgs e)
    {
        string text = (string)((Button)sender).Tag;
        if (text == "委托帮助") { BoardMessage(string.Join("    /    ", TaskTools.Examples)); return; }
        TaskInput.Text = text; TaskInput.Focus(); TaskInput.CaretIndex = text.Length;
    }
    private void TaskEnter(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !e.IsRepeat) { e.Handled = true; AssignTask(sender, e); }
    }
    private void AssignTask(object sender, RoutedEventArgs e)
    {
        if (rehearsal != null) return;
        if (TaskTools.Parse(TaskInput.Text) is not { } command)
        {
            BoardMessage("没听懂这条委托。选一个示例改写，或回「游戏助手」直接提问。");
            return;
        }
        DoTask(command);
        if (command.Kind != TaskKind.Invalid) TaskInput.Clear();
    }
    private void CancelRow(object sender, RoutedEventArgs e) =>
        DoTask(new(TaskKind.Cancel, Metric: (string)((Button)sender).Tag));
    private void DoBoardAction(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).Tag is string text && TaskTools.Parse(text) is { } command) DoTask(command);
    }
    private void DoTask(TaskIntent command)
    {
        if (rehearsal is { } practice)
        {
            BoardMessage(command.Kind switch
            {
                TaskKind.Correction => practice.Correct(),
                TaskKind.Silence => practice.Mute(5),
                TaskKind.Resume => practice.Mute(0),
                TaskKind.Cancel => practice.Cancel(command.Metric),
                _ => "演示不会修改你的游戏目标。"
            });
        }
        else
        {
            PauseChat();
            BoardMessage(RunTask(command));
        }
        RefreshBoard();
    }

    private void RefreshBoard()
    {
        if (!toolsReady) return;
        TaskShortcut.Visibility = TaskPanel.IsVisible ? Visibility.Collapsed : Visibility.Visible;
        TaskShortcut.Content = board.Quiet ? "安静中" : board.Count > 0 ? $"委托  ·  {board.Count}" :
            board.Goal.Length > 0 ? "查看目标" : "创建委托";
        if (!TaskPanel.IsVisible) return;
        var shown = rehearsal ?? board;
        bool simulated = rehearsal != null;
        bool live = game != null || demo != null;
        var metrics = !simulated && game != null ? StateFor(tracking.Snapshot()) : null;
        string? resource = metrics?.Health != null ? "生命值" : metrics?.Fuel != null ? "燃料" :
            metrics?.Oxygen != null ? "氧气" : null;
        ResourceQuick.Visibility = resource == null ? Visibility.Collapsed : Visibility.Visible;
        ResourceQuick.Tag = resource == null ? null : resource + "低于20%提醒我";
        ResourceQuick.Content = resource + "提醒";
        bool ended = simulated && demoMs >= DemoEnd;
        StagePreview.Visibility = game == null ? Visibility.Visible : Visibility.Collapsed;
        DemoReplay.Visibility = ended ? Visibility.Visible : Visibility.Collapsed;
        BoardProgress.Visibility = simulated ? Visibility.Visible : Visibility.Collapsed;
        BoardProgress.Maximum = DemoEnd;
        BoardProgress.Value = simulated ? Math.Max(0, demoMs) : 0;
        RunWatchDemo.Content = simulated ? "退出演示" : "体验 15 秒演示";
        TaskComposer.Visibility = TaskExamples.Visibility = simulated ? Visibility.Collapsed : Visibility.Visible;
        BoardMode.Text = simulated ? "补给站  ·  本地演示" : "本局委托  ·  " + CurrentGameId;
        BoardHint.Text = simulated ? "模拟氧气和按钮变化，鲸鲸在本机判断何时提醒。演示不采集游戏画面或声音。" :
            "委托在本机执行，仅按游戏前台时间计时。停止查看后，提醒结束，目标保留。";
        BoardGoal.Text = shown.Goal.Length > 0 ? shown.Goal : "还没有目标。试试「设置目标为完成支线任务」。";
        CompleteGoal.Visibility = !simulated && shown.Goal.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ActiveCount.Text = (ended ? "演示结束时" : "进行中") + $"  ·  {shown.Count}";
        PauseNotices.IsEnabled = !ended && (simulated || live);
        PauseNotices.Content = shown.Quiet ? "恢复提醒" : simulated ? "安静 5 秒" : "安静 5 分钟";
        PauseNotices.Tag = shown.Quiet ? "恢复提醒" : "安静五分钟";
        CorrectNotice.IsEnabled = shown.CanCorrect;
        var rows = shown.Rows().ToArray();
        if (renderedBoard != shown || TaskRows.ItemsSource is not TaskRow[] before || !rows.SequenceEqual(before))
            TaskRows.ItemsSource = rows;
        NoTasks.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        BoardClock.Text = simulated ? TaskBoard.Clock(shown.Played) + " / " + TaskBoard.Clock(DemoEnd) :
            !live ? "未连接" : (shown.Active ? "前台  " : "暂停  ") + TaskBoard.Clock(shown.Played);
        if (shown.Quiet) BoardClock.Text += "  ·  安静 " + TaskBoard.Clock(shown.SilentRemaining + 999);
        BoardRecap.Text = shown.Summary() + (simulated || lastRecap.Length == 0 ? "" : "\n上局 · " + lastRecap);
        if (renderedBoard != shown || renderedRevision != shown.Revision)
        {
            renderedBoard = shown;
            renderedRevision = shown.Revision;
            BoardNoEvents.Visibility = shown.Events.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EventRows.ItemsSource = shown.Events.Reverse().ToArray();
        }
        if (!simulated)
        {
            var scene = tracking.Snapshot();
            var frame = live && !stale ? scene.Latest : null;
            if (frame != watchedPreview)
            {
                WatchImage.Source = frame == null ? null : FrameImages.Image(frame);
                watchedPreview = frame;
            }
            BoardEmpty.Visibility = frame == null ? Visibility.Visible : Visibility.Collapsed;
            WatchDetails.Text = !live ? "选择窗口后可计时、观察按钮和复盘。" :
                StateFor(scene)?.Summary() ?? "状态未连接。计时和固定按钮观察仍可用。";
        }
    }
}
