using GameAgent.Guides;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Diagnostics;
using GameAgent.Session;
using GameAgent.Inference;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private sealed record LibraryItem(string Label, GuidePack? Pack);
    private GuidePack? active;
    private GuideRepository? repository;
    private IReadOnlySet<string>? facts;
    private IReadOnlyList<string>? recent;
    private string LibraryFolder => Path.Combine(dataRoot, "packs");

    private void InitLibrary()
    {
        PackPicker.Items.Add(new LibraryItem("通用模式  /  不使用攻略", null));
        int skipped = 0;
        var included = Path.Combine(AppContext.BaseDirectory, "packs", "outer-wilds.zh-CN.json");
        try { AddGuide(GuideFiles.LoadJson(included), "内置"); }
        catch (Exception) { skipped++; }
        if (!testing && Directory.Exists(LibraryFolder))
        {
            foreach (string path in Directory.EnumerateFiles(LibraryFolder, "*.gamepack").Take(100))
                try { AddGuide(GuideFiles.Read(path), "我的"); } catch (Exception) { skipped++; }
        }
        PackPicker.SelectedIndex = 0;
        Note.Text = skipped > 0 ? $"有 {skipped} 个攻略包未能载入，请检查文件。" : "";
    }
    private void AddGuide(GuidePack pack, string origin)
    {
        PackPicker.Items.Add(new LibraryItem($"{origin}    {pack.Name}    /    {pack.Version}", pack));
    }
    private void GuideChanged(object s, SelectionChangedEventArgs e)
    {
        if (PackPicker.SelectedItem is not LibraryItem item) return;
        RevokeExtras();
        AbortQuestion(); tracking.Clear(); hud.Clear(); caption = "";
        active = item.Pack;
        if (active != null) looseGame = null;
        if (boardId != null && boardId != CurrentGameId) BindBoard();
        facts = null; recent = null;
        repository?.Dispose(); repository = null;
        if (active != null)
        {
            repository = new();
            repository.Load(active);
        }
        SaveButton.IsEnabled = active?.Game.Equals("Outer Wilds", StringComparison.OrdinalIgnoreCase) == true;
        SaveCard.Visibility = SaveButton.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        EditButton.IsEnabled = active != null;
        CardBrowser.Visibility = active == null ? Visibility.Collapsed : Visibility.Visible;
        CardPicker.Items.Clear();
        if (active != null)
        {
            CardPicker.Items.Add("选择一个卡点");
            foreach (var entry in active.Entries)
                CardPicker.Items.Add(string.IsNullOrWhiteSpace(entry.Chapter) ? entry.Title : $"{entry.Chapter}    /    {entry.Title}");
            CardPicker.SelectedIndex = 0;
        }
        GuideDetails.Text = active == null ? "未加载攻略。选择游戏后可查看作者和条目数量。" : $"{active.Game}    ·    {active.Entries.Length} 张卡片    ·    {active.Author}";
        RefreshRoute(); Instructions();
        Note.Text = remote != null ? "已选择攻略，切回本机后可用。" : "已切换到" + ActiveGuide.Text + "。";
    }
    private void RefreshGuide()
    {
        GuideBar.Visibility = active == null ? Visibility.Collapsed : Visibility.Visible;
        UpdateScopeName();
        ActiveGuide.Text = remote != null ? "本地攻略已暂停" : active?.Name ?? "通用模式";
        GuideCaption.Text = remote != null ? "切回本机后，可继续用攻略和存档解答。" :
            active == null ? "只依据画面回答。也可以在工坊中选择或创建攻略。" :
            $"{active.Entries.Length} 张攻略卡片   ·   " + (facts == null ? "未关联存档" : $"已发现 {facts.Count} 条线索");
        SaveSummary.Text = facts == null ? "未读取" : $"{facts.Count} 条线索";
        FillQuestion.IsEnabled = remote == null;
        FillQuestion.Content = remote == null ? "填入问题" : "仅本机问答可用";
    }
    private void UseCard(object sender, RoutedEventArgs e)
    {
        if (remote != null) return;
        if (active == null || CardPicker.SelectedIndex < 1) { CardPicker.IsDropDownOpen = true; return; }
        var card = active.Entries[CardPicker.SelectedIndex - 1];
        ShowHome(sender, e); Query.Text = card.Questions[0]; Query.CaretIndex = Query.Text.Length; Query.Focus();
        Note.Text = "已经填入示例。可以改成自己的问法，或在末尾加上“只给提示”。";
    }
    private void SelectSave(object s, RoutedEventArgs e)
    {
        var pick = new OpenFileDialog { Title = "只读打开星际拓荒存档", Filter = "存档|*.owsave;*.json;*.save|所有文件|*.*" };
        if (pick.ShowDialog(this) != true) return;
        AbortQuestion(); ClearAnswer(s, e);
        var read = SaveReader.ReadProgress(pick.FileName);
        recent = read.Count > 0 ? read : null;
        facts = recent?.ToHashSet(StringComparer.Ordinal);
        Note.Text = facts == null ? "未识别到日志线索。仍可使用普通攻略。" : "已读取本次进度，不会跟踪文件变更。";
        RefreshGuide();
    }
    private void RemoveSave(object s, RoutedEventArgs e)
    {
        facts = null; recent = null; ClearAnswer(s, e); RefreshGuide(); Note.Text = "已清除进度。";
    }
    private void ImportPack(object s, RoutedEventArgs e)
    {
        var pick = new OpenFileDialog { Title = "导入攻略包", Filter = "攻略包|*.gamepack" };
        if (pick.ShowDialog(this) == true) LoadPack(pick.FileName);
    }
    private void LoadPack(string path)
    {
        try
        {
            var pack = GuideFiles.Read(path);
            Directory.CreateDirectory(LibraryFolder);
            GuideFiles.Write(pack, Path.Combine(LibraryFolder, Guid.NewGuid().ToString("N") + ".gamepack"));
            AddGuide(pack, "我的"); PackPicker.SelectedIndex = PackPicker.Items.Count - 1;
            Note.Text = "已校验并启用 " + pack.Name + "。";
        }
        catch (Exception err) { Note.Text = "导入失败。" + err.Message; }
    }
    private void NewPack(object s, RoutedEventArgs e) => Editor(null);
    private void EditPack(object s, RoutedEventArgs e) => Editor(active);
    private void Editor(GuidePack? pack)
    {
        var dialog = new GuideEditor(pack, tracking.Snapshot().Latest) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.ExportedPath != null) LoadPack(dialog.ExportedPath);
    }

    private void Instructions()
    {
        UpdateScopeName();
        QuestionTile.Visibility = Visibility.Collapsed; QuestionDisplay.Text = "";
        Evidence.Text = "可以这样问";
        ReplyText.Text = FullDisplayActive ? "当前预览包含整个屏幕，画面和提问仅在本机处理。停止后可以重新绑定游戏窗口。" :
            IsZero && Policy.Vanilla && !wrongBuild && ZeroLibrary.Value is { } zeroPack &&
            ((Policy.GuideSkill && Policy.Guides && Policy.GuideId.Length==0) ||
                (zeroPack.ItemCount>0 && Policy.Catalog && (Policy.CatalogSkill || Policy.KeepSkill))) ?
            "零希沃特  ·  原版 1.5.2\n" +
            (Policy.GuideSkill && Policy.Guides && Policy.GuideId.Length==0 ? "试问「新手怎么撤离？」。新手攻略可直接在本机使用。" : "") +
            (zeroPack.ItemCount==0 ? "\n详细物品与库存需要本机索引。见解压目录下的「使用说明.txt」。" :
                (Policy.Catalog && Policy.CatalogSkill ? "\n物品查询示例「绷带一格能放几个？」" : "") +
                (Policy.Catalog && Policy.KeepSkill ? "\n去留建议示例「绷带能卖吗？」" : "")) +
            (Policy.External && remote!=null ? "\n其他问题按当前模型配置处理。" : "") :
            remote != null && Policy.External ?
            (game != null ? KeySummary + "\n\n" : "") +
            (HasRoutedModels ? $"默认来源为 {remote.Label}，单独指定的通道或游戏模型优先。更换外部模型需确认。" : $"问题将发给 {remote.Label}。") +
            (!AIImageEnabled ? "已关闭模型看图。" : ShareFrame ? sharedGame != null ? "提问时附上游戏画面一帧。停止或换窗口后失效。" : "有画面时会附上当前一帧。" :
                remote.CanAttach ? game == null ? "默认只发文字。想问画面内容，选「连接并附图」。" : "只发文字。可勾选本次附图。" : "当前模型仅支持文字。") + "\n\n" +
            "语音在本机转写。攻略和存档不会分享。文字记忆可在「分层记忆」中管理。" :
            active != null ? "直接提问会得到解法。想保留探索空间，可以加一句“只给提示”。" :
            demo != null ? "练习里的起点已预设。橙色箭头会跟随信标移动。安装本地模型后，也可以试着问它在哪里。" :
            !model.IsInstalled ? "选择一个本地攻略包，或到「模型与语音」配置视觉模型。连接外部服务后也可以直接提问。" :
            "「画面里有什么线索？」\n「这个机关怎么打开？」\n\n需要标记位置时，问“在哪里”。也可以直接在预览上框选目标。";
        Sample.Visibility = (remote == null ? active != null || demo != null && model.IsInstalled : demo != null && remote.Image)
            ? Visibility.Visible : Visibility.Collapsed;
        SampleText.Text = (remote == null ? active?.Entries[0].Questions[0] : null) ?? "橙色的圆形信标在哪里？";
        if (IsZero && Policy.GuideSkill && Policy.Guides && Policy.GuideId.Length==0 && Policy.Vanilla && !wrongBuild && ZeroLibrary.Value!=null)
        { Sample.Visibility=Visibility.Visible; SampleText.Text="新手怎么撤离？"; }
        if (Companion != null)
        {
            Evidence.Text = "鲸鲸在这里";
            ReplyText.Text = "可以问我玩法、路线，或者让我帮你看画面。\n\n" + ReplyText.Text;
        }
        RefreshCompanion();
        ThreadScroll.ScrollToHome();
    }

    private HudMood captionMood;
    private string? captionDetail;
    private void Say(string msg, int ms = 11000, HudMood mood = HudMood.Answer, string? detail = null)
    {
        captionMood = mood;
        captionDetail = detail;
        caption = msg; captionUntil = Environment.TickCount64 + ms;
        captionGeneration = tracking.Snapshot().Generation;
    }
    private void ClearAnswer(object s, RoutedEventArgs e) { CancelAll(); Query.Clear(); localDraft = ""; Instructions(); }
    private void CancelAll()
    {
        if (game != null) cues.Quiet(Environment.TickCount64, Spacing);
        ForgetOpening();
        AttachOnce.IsChecked = false;
        CancelSpeech(); AbortQuestion(); caption = ""; tracking.Clear();
        dragging = null; DragLayer.ReleaseMouseCapture(); FocusMark.Set(null); hud.Clear(); hidden = false;
        Note.Text = "已取消并清除标记。";
    }
    private void AbortQuestion()
    {
        FreeChatRequest();
        Silence();
        if (asking == null) return;
        asking.Cancel(); asking = null; SendButton.Content = "提问";
        Evidence.Text = "已取消"; ReplyText.Text = "上一次请求已停止。"; caption = "";
    }
    private void SubmitOnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true; Submit(sender, e);
    }
    private async void Submit(object s, RoutedEventArgs e)
    {
        if (asking != null && string.IsNullOrWhiteSpace(Query.Text)) { AbortQuestion(); return; }
        bool once = AttachOnce.IsVisible && AttachOnce.IsChecked == true;
        AttachOnce.IsChecked = false;
        await Ask(Query.Text, once);
    }
    private async void TryExample(object s, RoutedEventArgs e) => await Ask(SampleText.Text);
    private async Task Ask(string question, bool attachOnce = false, GameWindow? fromGame = null, bool voiceInput = false)
    {
        if (string.IsNullOrWhiteSpace(question)) { Note.Text = "请输入一个问题。"; Query.Focus(); return; }
        if (installing != null) { Note.Text = "模型操作尚未结束，请稍候。"; return; }
        if (!routing.Enabled(voiceInput ? ModelChannel.Speech : ModelChannel.Text))
        {
            Note.Text = (voiceInput ? "语音" : "文本") + "输入已关闭。请在「设置 → 输入」重新开启。";
            Say(Note.Text, 3200); return;
        }
        PauseChat();
        cues.Quiet(Environment.TickCount64, Spacing, userSpoke: true);
        string memoryId = CurrentGameId;
        var origin = remote;
        var startedWith = source;
        dismissed = false;
        CancelSpeech(); AbortQuestion();
        if (LocalCommand(question, out var category) is { } local)
        {
            Query.Clear();
            ForgetOpening();
            QuestionTile.Visibility = Visibility.Visible;
            QuestionDisplay.Text = question;
            Sample.Visibility = WhalePreview.Visibility = Visibility.Collapsed;
            Evidence.Text = category == "游戏包" ? "游戏包  ·  本机直答  ·  未发送" : "仅本机 · 未发送";
            ReplyText.Text = local; ThreadScroll.ScrollToHome();
            Note.Text = "已在本机处理。";
            bool command = category == "本机委托";
            Say(local, command ? 3000 : 11000, command && board.Count > 0 && !board.Quiet ? HudMood.Watch : HudMood.Answer,
                command ? "本机委托" : null);
            if (!command || !board.Quiet)
                ReadAnswer(local.Length > 130 ? "内容较长，请在寻迹窗口查看。" : local, acknowledgement: command);
            return;
        }
        bool wantsImage = origin != null && AllowRemoteImage && (ShareFrame || attachOnce && origin.CanAttach);
        bool wasFocused = fromGame?.Focused == true;
        ExternalRoute? route;
        try { route = SelectTurnRoute(question, tracking.Snapshot(), voiceInput, wantsImage); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            Note.Text = e.Message; Say(Note.Text);
            if (fromGame != null) promptDraft = question;
            return;
        }
        await using var alternate = route != origin ? route?.Client : null;
        if (origin != remote || startedWith != source || memoryId != CurrentGameId || closing) return;
        bool share = route != null && wantsImage && route.CanAttach;
        Query.Clear();
        using var request = new CancellationTokenSource();
        asking = request;
        var scene = tracking.Snapshot();
        var context = ScopedContext();
        SendButton.Content = "取消"; QuestionTile.Visibility = Visibility.Visible; QuestionDisplay.Text = question;
        Sample.Visibility = WhalePreview.Visibility = Visibility.Collapsed;
        Evidence.Text = route == null ? "本地处理" : route.Label;
        string localStatus = !model.IsInstalled ? "正在查找攻略…" : AIImageEnabled && scene.Latest != null ?
            "正在分析画面，首次加载模型需要一些时间…" : "正在本机回答…";
        ReplyText.Text = route != null ? "正在等待外部模型回答，按 Esc 取消…" : localStatus;
        Say(route != null ? "正在等待模型回答…" : localStatus, 90000, HudMood.Think); ThreadScroll.ScrollToHome();
        var watch = Stopwatch.StartNew();
        try
        {
            // An alternate model's one-turn confirmation can temporarily take game focus.
            // Restore only the original window, then recheck capture, focus and frame age below.
            if (alternate != null && wasFocused && fromGame is { Focused: false, Alive: true } &&
                ReferenceEquals(game, fromGame) && IsActive)
            {
                RestoreGame(this, new());
                for (int wait = 0; wait < 12 && !fromGame.Focused; wait++) await Task.Delay(30, request.Token);
                if (remote != origin || closing || source != startedWith || memoryId != CurrentGameId) return;
                scene = tracking.Snapshot();
            }
            // Do not buffer a cold engine's multi-second initialization.
            if (route == null && model.IsInstalled && AIImageEnabled && scene.Latest != null)
            {
                await model.StartAsync(request.Token);
                request.Token.ThrowIfCancellationRequested();
                if (scene.Generation != tracking.Snapshot().Generation)
                {
                    caption = ""; Evidence.Text = "画面已变化"; ReplyText.Text = "模型就绪，但画面已切换。请重新提问。"; return;
                }
            }
            if (share && game is { } selected && selected.Available && source != null &&
                (scene.Latest == null || Environment.TickCount64 - scene.Latest.Timestamp > MaxFrameAgeMs))
            {
                // Allow a paused render loop a moment to deliver a fresh frame. Never re-label a stale one.
                for (int attempt = 0; attempt < 12; attempt++)
                {
                    await Task.Delay(50, request.Token);
                    if (closing || selected != game || remote != origin || request.IsCancellationRequested) return;
                    scene = tracking.Snapshot();
                    if (!selected.Available || scene.Latest is { } f && Environment.TickCount64 - f.Timestamp <= MaxFrameAgeMs) break;
                }
            }
            if (fromGame != null && (!ReferenceEquals(fromGame, game) || !fromGame.Focused || source == null || source != startedWith))
            {
                Evidence.Text = "未发送";
                ReplyText.Text = "游戏已切换，问题已保留。按 " + PromptKey + " 可继续。";
                promptDraft = question;
                return;
            }
            if (share && (attachOnce && scene.Latest == null || game != null && (!game.Available ||
                source == null || scene.Latest == null || Environment.TickCount64 - scene.Latest.Timestamp > MaxFrameAgeMs)))
            {
                Evidence.Text = "本地提示 · 未发送";
                ReplyText.Text = $"没有最新窗口画面。请切回游戏，按 {keys[5]} 定格，或点击预览下的「定格」后重新提问。";
                Say(ReplyText.Text); Note.Text = ReplyText.Text; Query.Text = question;
                return;
            }
            bool usesFrame = AIImageEnabled && (route == null || share) && scene.Latest != null;
            if (usesFrame) scene = tracking.BeginQuestion(compactReplay: true);
            var turn = ContextFor(question, scene);
            ForgetOpening();
            var reply = await RouteAnswer(question, scene, context, route, share, request.Token, turn);
            if (request.IsCancellationRequested || closing || origin != remote || memoryId != CurrentGameId) return;
            if (usesFrame && reply.Generation != tracking.Snapshot().Generation)
            {
                caption = ""; Evidence.Text = "画面已变化"; ReplyText.Text = "已忽略上一个画面的回答，请重新提问。"; return;
            }
            bool marked = reply.Box is { } box && tracking.Ground(scene, box);
            if (marked)
            {
                SetNote(MarkNote.Infer(question, reply.Text));
                board.Log("标记", "已核对目标位置并开始跟踪");
            }
            if (!marked && reply.Box != null && scene.Latest != tracking.Snapshot().Latest)
            {
                // A plausible answer about the old pixels must not imply the target is still there.
                tracking.Clear();
                Evidence.Text = route == null ? "已放弃过期位置" : $"{reply.Evidence}  ·  位置已过期";
                ReplyText.Text = route == null ? "无法在最新画面里确认目标。请重新展示物体，或手动框选。" :
                    "以下回答针对提问时的画面，目标位置已变化，未显示标记。\n\n" + reply.Text;
                Say(ReplyText.Text);
                if (route != null) ReadAnswer("这是刚才的位置，画面已经变了。");
                Note.Text = "当前没有可靠标记。";
                return;
            }
            if (reply.Box == null && usesFrame && scene.Target != null && scene.Generation != manualGeneration)
                tracking.Clear();
            Evidence.Text = $"{(usesFrame && stale ? "上次画面  ·  " : "")}{reply.Evidence}  ·  {watch.Elapsed.TotalSeconds:F1} 秒";
            ReplyText.Text = reply.Text; Say(reply.Text);
            Note.Text = marked ? "已标记一个目标。位置不准时可以拖动框选纠正。" : reply.Box != null ? "没有可靠地锁定目标，已放弃标记。可手动框选。" : "仅显示文字。没有可确认的新标记。";
            // Shared text recall must never silently relay visual data, state or a pinned guide.
            if (!usesFrame && turn.State==null && turn.Opening==null && !reply.Evidence.Contains("游戏状态") &&
                (route!=null || context.Facts==null && !context.Find(question).Any(h=>h.Score>=.34)))
                RecordTurn(memoryId, question, reply, route != null);
            ReadAnswer(reply.Text);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception err)
        {
            if (!request.IsCancellationRequested)
            {
                Evidence.Text = "无法完成"; ReplyText.Text = err.Message; Say("无法完成提问，请查看助手窗口。");
            }
        }
        finally
        {
            tracking.EndQuestion(scene);
            if (asking == request) { asking = null; SendButton.Content = "提问"; }
        }
    }
}
