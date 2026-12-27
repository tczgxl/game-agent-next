using System.Windows;
using System.Windows.Controls;
using GameAgent.Session;
using GameAgent.Inference;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private ConversationCues cues = new();
    private readonly SceneCues detector = new();
    private long nextSample, openingUntil;
    private string? opening;
    private bool openingUsesState, openingUsesMemory, activeChat;
    private int variety;
    private long? priorStateAt;
    private GameState? priorChatState;
    private CancellationTokenSource? chatting;
    private int Spacing => preferences.Pace switch { 0 => 45, 2 => 300, _ => 120 };

    private void ToggleChat(object s, RoutedEventArgs e)
    {
        AutoChat.IsChecked = !preferences.Proactive;
        ChangeChat(s, e);
    }

    private void ChangeChat(object s, RoutedEventArgs e)
    {
        preferences = preferences with { Proactive = AutoChat.IsChecked == true };
        if (!preferences.Proactive) { ForgetOpening(); AutoImage.IsChecked = false; }
        else cues = new();
        Store(); RefreshTools(); RefreshRoute();
        Note.Text = preferences.Proactive ? "鲸鲸会在游戏中主动搭话。" : "主动聊天已关闭。仍可用快捷键提问。";
    }

    private void PaceChanged(object s, SelectionChangedEventArgs e)
    {
        if (!toolsReady) return;
        preferences = preferences with { Pace = ChatPace.SelectedIndex };
        cues.Quiet(Environment.TickCount64, Spacing);
        Store();
    }

    private void FreeChatRequest()
    {
        var old = chatting;
        chatting = null;
        old?.Cancel();
    }

    private void PauseChat()
    {
        cues.Suspend();
        detector.Reset();
        FreeChatRequest();
        if (activeChat)
        {
            activeChat = false;
            caption = "";
            Silence();
        }
    }

    private void ForgetOpening()
    {
        PauseChat();
        opening = null;
        openingUntil = 0;
        openingUsesMemory = openingUsesState = false;
    }

    private bool CanChat(long now) =>
        (DialogOutput || routing.Enabled(ModelChannel.Voice) && WhaleRead.IsChecked == true) &&
        !closing && !board.Quiet && preferences.Proactive && Companion != null && !hidden && prompt == null &&
        dragging == null && !hud.Selecting && !recording && !recognizing && !escapeDown &&
        asking == null && installing == null && reading == null && connecting == null &&
        string.IsNullOrWhiteSpace(Query.Text) && string.IsNullOrWhiteSpace(promptDraft) &&
        (caption.Length == 0 || now >= captionUntil) && !Down(TildeKey);

    private void ObserveGame(long now, Scene current, bool focused, bool fresh)
    {
        if (game == null || source == null || closing || testing) return;
        if (now >= statusAfter) { statusAfter = now + 850; UpdateStateBadge(current); }
        if (stale || !fresh || current.Latest == null)
        {
            cues.Suspend(); detector.Reset(); FreeChatRequest();
            return;
        }
        if (CanReadFeed && stateApi != null && polling == null && now >= pollAfter && (focused || IsActive || prompt?.IsActive == true))
        {
            pollAfter = now + 650;
            PollState(game, stateApi);
        }
        if (!focused || now < nextSample) return;
        nextSample = now + 330;
        var state = StateFor(current);
        if (state?.Mode == "menu" || state?.Paused == true) { PauseChat(); return; }
        if (chatting != null) return;
        if (!CanChat(now)) { cues.Suspend(); return; }
        if (opening != null && now > openingUntil) ForgetOpening();
        var changed = AIImageEnabled && detector.Observe(current.Latest);
        var when = sample?.TimeMs;
        var prior = priorChatState;
        bool comparable = state != null && prior != null && state.Mode == prior.Mode && state.Scene == prior.Scene &&
            when - priorStateAt is >= 300 and <= 1800;
        var forChat = !comparable ? null : state! with
        {
            Oxygen = ChatMetric("oxygen", prior!.Oxygen, state!.Oxygen),
            Fuel = ChatMetric("fuel", prior.Fuel, state.Fuel),
            Health = ChatMetric("health", prior.Health, state.Health)
        };
        if (when != priorStateAt || state == null) { priorStateAt = when; priorChatState = state; }
        int? ChatMetric(string key, int? before, int? value) => delegatedResources.Contains(key) ||
            value is <= 15 && before is not (>= 0 and <= 15) ? null : value;
        if (cues.Observe(now, changed, forChat, Spacing) is not { } cue) return;
        StartChat(cue, current, state);
    }

    private async void StartChat(ConversationCue cue, Scene scene, GameState? state)
    {
        string line = ConversationCues.Line(cue, state, variety++);
        bool usesState = cue is ConversationCue.Oxygen or ConversationCue.Fuel or ConversationCue.Health;
        bool usesMemory = false;
        string evidence = usesState ? "本机 · 游戏状态" : "本机 · 主动搭话";
        if (!usesState && AutoAllowed && remote is { } route && game is { Focused: true } chosen &&
            source is { } capture && scene.Latest is { } frame && Environment.TickCount64 - frame.Timestamp <= MaxFrameAgeMs)
        {
            const string promptText = "主动跟玩家搭话。根据此刻画面，用一句短问句聊一个看得见的细节，最多三十字。不剧透，不要坐标。没有清晰线索就只回复【安静】。";
            var turn = ContextFor(promptText, scene, automatic: true);
            using var request = new CancellationTokenSource(TimeSpan.FromSeconds(16));
            chatting = request;
            try
            {
                var client = new RoutedModel(route.Client, WithGameInstructions(promptText, true));
                var response = await new Questions(client, FrameImages.Jpeg)
                    .AskExternal(promptText, scene, route.Label, true, request.Token, turn);
                var latest = tracking.Snapshot();
                if (chatting != request || request.IsCancellationRequested || !AutoAllowed ||
                    !ReferenceEquals(chosen, game) || capture != source || !chosen.Focused ||
                    remote != route || !CanChat(Environment.TickCount64) || stale ||
                    latest.Latest == null || Environment.TickCount64 - latest.Latest.Timestamp > MaxFrameAgeMs ||
                    StateFor(latest) is { Paused: true } or { Mode: "menu" } ||
                    scene.Generation != latest.Generation || response.Evidence.StartsWith("本地提示") ||
                    response.Evidence.Contains("位置未通过") || response.Text.Contains("【安静】") ||
                    response.Text.Trim().Length is 0 or > 80) return;
                line = response.Text.Trim();
                evidence = response.Evidence + " · 主动搭话";
                usesState = turn.State != null;
                usesMemory = !string.IsNullOrEmpty(turn.Memory);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception)
            {
                if (chatting == request && !closing) Note.Text = "主动看图暂时不可用，手动提问不受影响。";
                return;
            }
            finally { if (chatting == request) chatting = null; }
        }
        if (game?.Focused != true || !CanChat(Environment.TickCount64)) return;
        PublishOpening(line, evidence, usesState, usesMemory);
    }

    private void PublishOpening(string line, string evidence, bool usesState, bool usesMemory)
    {
        opening = line; openingUntil = Environment.TickCount64 + 90000;
        openingUsesState = usesState; openingUsesMemory = usesMemory;
        dismissed = false;
        activeChat = true;
        QuestionTile.Visibility = Visibility.Visible;
        QuestionDisplay.Text = "鲸鲸想和你聊聊";
        ReplyText.Text = line;
        Evidence.Text = evidence;
        Sample.Visibility = WhalePreview.Visibility = Visibility.Collapsed;
        ThreadScroll.ScrollToHome();
        Say(line, 12500, HudMood.Answer, PromptKey + " 接话");
        ReadAnswer(line);
    }
}
