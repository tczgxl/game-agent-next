using System.Windows;
using System.Windows.Controls;
using System.Text.RegularExpressions;
using GameAgent.Session;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private PlayerMemory memories = null!;
    private bool choosingMemory;
    private string? editingGame;
    private GameNotes? editingNotes;
    private string? gameAlias;
    // A still and a display preview belong to their capture scope, even if the guide changes.
    private string? stillOwner;
    private string CurrentGameId
    {
        get
        {
            if (game!=null && GameCenterStore.IsZero(game.AppName)) return GameCenterStore.Zero;
            string raw=displayOwner?.Name ?? stillOwner ?? WindowScope;
            if (game!=null && GameCenterStore.IsZero(raw)) return game.AppName;
            return GameCenterStore.IsZero(raw) ? GameCenterStore.Zero : raw;
        }
    }
    private string WindowScope => game != null && gameAlias != null ? gameAlias : demo != null ? "跟踪练习" :
        game?.IsOuterWilds == true || game == null && active?.Game == "Outer Wilds" ? "星际拓荒" :
        game is { AppName.Length: > 0 } g && g.AppName != "进程" ? g.AppName :
        game == null ? active?.Game ?? looseGame ?? "通用问答" : "未识别窗口";
    private bool MemoryAllowed => Policy.External && Policy.ShareMemory && remote != null && ShareMemory.IsChecked == true &&
        sharedMemoryId != null && sharedMemoryId == CurrentGameId && !forceOffline;
    private string? sharedMemoryId;

    private void ShowMemory(object s, RoutedEventArgs e) => Navigate(MemoryTab, e);

    private void BindGame(object sender, RoutedEventArgs e)
    {
        if (game == null) return;
        if (UnsavedNotes() && !Confirm("还有未保存的更改。要放弃更改并切换游戏吗？")) return;
        string id = GameAlias.Text.Trim();
        if (id.Length > 0 && (!Regex.IsMatch(id, @"\A[\p{L}\p{M}\p{Nd} _.'’·:()（）-]+\z") || id is "通用问答" or "未识别窗口" or "跟踪练习"))
        { Note.Text = "请使用简短的游戏名称。"; return; }
        if (game!=null && GameCenterStore.IsZero(game.AppName)!=GameCenterStore.IsZero(id) && id.Length!=0)
        { Note.Text="零希沃特窗口使用独立的游戏包，不能与其他游戏合并。"; return; }
        RevokeExtras(); CancelAll(); prompt?.Close();
        promptDraft = ""; Query.Clear();
        gameAlias = id.Length == 0 ? null : id;
        BindBoard();
        ShowNotes(); RefreshRoute(); Instructions();
        Note.Text = $"本次记忆归入「{CurrentGameId}」，已重置记忆、主动看图和状态分享。";
    }

    private bool UnsavedNotes() => editingNotes != null &&
        (GameNotesBox.Text != editingNotes.Notes || TurnLimit.SelectedIndex != editingNotes.Limit ||
         PlayerNotes.Text != playerSnapshot);
    private string playerSnapshot = "";

    private void ShowNotes(string? selected = null)
    {
        string id = selected ?? CurrentGameId;
        choosingMemory = true;
        GamePicker.ItemsSource = new[] { id, CurrentGameId, "通用问答" }
            .Concat(LauncherGames()).Concat(memories.Games).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        GamePicker.SelectedIndex = 0;
        choosingMemory = false;
        AliasBar.Visibility = game == null ? Visibility.Collapsed : Visibility.Visible;
        GameAlias.Text = gameAlias ?? "";
        PlayerNotes.Text = playerSnapshot = memories.Player;
        LoadNotes(id);
    }

    private void PickMemory(object sender, SelectionChangedEventArgs e)
    {
        if (choosingMemory || GamePicker.SelectedItem is not string id) return;
        if (editingNotes != null && (GameNotesBox.Text != editingNotes.Notes || TurnLimit.SelectedIndex != editingNotes.Limit)
            && !Confirm("这款游戏还有未保存的更改。要放弃更改并切换吗？"))
        {
            choosingMemory = true;
            GamePicker.SelectedItem = editingGame;
            choosingMemory = false;
            return;
        }
        LoadNotes(id);
    }

    private void LoadNotes(string id)
    {
        var book = memories.For(id);
        editingNotes = book;
        editingGame = id;
        GameNotesBox.Text = book.Notes;
        TurnLimit.SelectedIndex = book.Limit;
        ScopeNote.Text = $"当前问答归入「{CurrentGameId}」。可说「记住这局 已经找到入口」。" +
            (book.Goal.Length > 0 ? "\n跨局目标 · " + book.Goal : "") +
            (book.LastSession.Length > 0 ? "\n上次复盘 · " + book.LastSession : "");
        TurnList.Text = !memories.Readable ? "记忆文件暂时无法读取，为保护原文件已停止写入。" :
            book.Turns.Count == 0 ? "没有保存的对话。" :
            string.Join("\n\n", book.Turns.Reverse().Select(x => (x.At is { } at ? at.ToLocalTime().ToString("yyyy-MM-dd  HH:mm") + "\n" : "") + $"你    {x.Question}\n鲸鲸    {x.Answer}"));
        RefreshTools();
    }

    private bool Confirm(string text) => MessageBox.Show(this, text, "分层记忆",
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private bool WriteNotes(Action write)
    {
        try { write(); return true; }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            Note.Text = e is ArgumentException ? e.Message : "记忆未写入，请检查本机文件权限或稍后重试。";
            return false;
        }
    }

    private void SaveMemory(object s, RoutedEventArgs e)
    {
        if (editingGame is not { } id) return;
        int limit = TurnLimit.SelectedIndex;
        var previous = memories.For(id);
        if (limit == 0 && previous.Limit != 0 && !Confirm("将清除该游戏的对话、复盘和累计时长并停止记录。继续吗？")) return;
        if (limit > 0 && limit < previous.Turns.Count && !Confirm($"将只保留最近 {limit} 轮，更早的对话会删除。继续吗？")) return;
        if (!WriteNotes(() => memories.Save(id, PlayerNotes.Text, GameNotesBox.Text, limit))) return;
        if (id == boardId && (limit == 0 || previous.Limit == 0))
        {
            lastRecap = "";
            countedSession = false;
            lastTimeAttempt = writtenTime = board.Played;
        }
        ShowNotes(id);
        UpdateRecentGames();
        Note.Text = $"已保存玩家偏好和「{id}」的记忆设置。";
    }

    private void ForgetTurns(object s, RoutedEventArgs e) => ForgetNotes(false);
    private void ForgetGame(object s, RoutedEventArgs e) => ForgetNotes(true);
    private void ForgetNotes(bool all)
    {
        if (editingGame is not { } id || !Confirm(all ? $"删除「{id}」的记忆、目标、进度、统计和个性化配置？启动路径和 Skill 入库记录不受影响。玩家偏好会保留。" :
            $"清空「{id}」的近期对话和摘要？笔记和偏好会保留。")) return;
        if (id == CurrentGameId) { AbortQuestion(); ForgetOpening(); Instructions(); }
        if (!WriteNotes(() => { if (all) memories.Forget(id); else memories.ClearTurns(id); })) return;
        if (id == boardId)
        {
            lastRecap = "";
            boardUsed = false;
            if (all) { EndBoard(archive: false); BindBoard(); }
        }
        ShowNotes(id);
        UpdateRecentGames();
        Note.Text = all ? "已忘记所选游戏。" : "已清空近期对话。";
    }

    private TurnContext ContextFor(string query, Scene scene, bool automatic = false)
    {
        var live = StateFor(scene);
        var state = remote == null || StateAllowed ? live : null;
        string? last = null;
        if (!automatic && opening != null && Environment.TickCount64 <= openingUntil &&
            (!openingUsesState || remote == null || StateAllowed) &&
            (!openingUsesMemory || remote == null || MemoryAllowed))
            last = opening;
        string? recall = remote == null || MemoryAllowed ?
            memories.Recall(CurrentGameId, automatic ? state?.Summary() ?? "" : query) : null;
        return new(state, last, recall);
    }

    private void RecordTurn(string id, string question, Reply reply, bool external)
    {
        if (id != CurrentGameId || id == "未识别窗口" ||
            (external ? reply.Evidence.StartsWith("本地提示") || reply.Evidence.Contains("位置未通过") :
                !(reply.Evidence.StartsWith("本地文字") || reply.Evidence.StartsWith("本地视觉") || reply.Evidence.StartsWith("近期画面")) ||
                facts != null || active != null && repository?.Search(question, facts, 1).Any(hit => hit.Score >= .34) == true))
            return;
        WriteNotes(() => memories.Remember(id, question, reply.Text));
    }

    private string? MemoryCommand(string command)
    {
        string id = CurrentGameId;
        if (command is "我的记忆" or "你记得什么" or "查看记忆")
        {
            var page = memories.For(id);
            string player = memories.Player;
            return $"玩家偏好    {(player.Length == 0 ? "暂无" : player)}\n{id}    {(page.Notes.Length == 0 ? "暂无笔记" : page.Notes)}\n已保存 {page.Turns.Count} / {page.Limit} 轮。";
        }
        var match = Regex.Match(command, @"^(记住我的偏好|记住偏好|全局记住|记住这局|记住这个游戏|本局记住|记住)[\s，,:：]*(.*)$",
            RegexOptions.Singleline);
        if (!match.Success) return null;
        string line = match.Groups[2].Value.Trim();
        if (line.Length == 0) return "告诉我想记住的事吧，比如「记住这局 已经找到了入口」。";
        bool global = match.Groups[1].Value is "记住我的偏好" or "记住偏好" or "全局记住";
        string playerNotes = memories.Player;
        var notes = memories.For(id);
        static string AddLine(string current, string value) =>
            string.Join("\n", (current + "\n" + value).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct());
        if (!WriteNotes(() => memories.Save(id, global ? AddLine(playerNotes, line) : playerNotes,
            global ? notes.Notes : AddLine(notes.Notes, line), notes.Limit))) return Note.Text;
        return global ? "记住啦，所有游戏都会参考这条偏好。" : $"记在「{id}」里了。";
    }
}
