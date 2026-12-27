using System.Text.Json;
using System.Windows;
using GameAgent.Inference;
using GameAgent.Session;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private RoutingPolicy routing = new();
    private readonly HashSet<string> sessionApiModels = new(StringComparer.Ordinal);
    private string RoutingPath => Path.Combine(dataRoot, "channels.json");
    private bool DialogOutput => routing.Enabled(ModelChannel.Dialog);
    private bool SystemVoice => routing.Choice(ModelChannel.Voice) == RoutingPolicy.SystemVoice;
    private bool AIImageEnabled => Policy.UseVision && routing.Enabled(ModelChannel.Image);
    private bool AllowRemoteImage => Policy.External && Policy.ShareImage && !forceOffline && !FullDisplayActive && AIImageEnabled &&
        routing.Choice(ModelChannel.Image) != RoutingPolicy.Local && GameModelOverride != RoutingPolicy.Local;
    private bool HasRoutedModels => routing.Models.Keys.Any(k => k != ModelChannel.Voice) ||
        !string.IsNullOrWhiteSpace(GameModelOverride);

    private void InitRouting()
    {
        if (testing) return;
        try
        {
            if (new FileInfo(RoutingPath) is { Exists: true, Length: < 8192 })
                routing = JsonSerializer.Deserialize<RoutingPolicy>(File.ReadAllText(RoutingPath))?.LocalPreferences() ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Note.Text = "没有读到通道设置，已使用默认值。";
        }
    }

    private void SaveRouting()
    {
        if (testing) return;
        try
        {
            File.WriteAllText(RoutingPath + ".new", JsonSerializer.Serialize(routing.LocalPreferences()));
            File.Move(RoutingPath + ".new", RoutingPath, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Note.Text = "设置仅本次生效。未能写入本机配置。";
        }
    }

    private string[] GameModelChoices()
    {
        var options = new List<string> { "", RoutingPolicy.Local };
        if (remote != null && !forceOffline)
        {
            options.Add(remote.Client.ModelId);
            if (isMagpie) options.AddRange(catalog.Select(x => x.Id));
            else options.AddRange(sessionApiModels);
        }
        return options.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static ModelChannel? MarkIntent(string query)
    {
        if (Callout.RequestsLabel(query) || query.Contains("标注")) return ModelChannel.Label;
        string[] tags = ["圈", "框", "箭头", "标记", "哪里", "哪儿", "在哪", "位置", "定位", "指出", "找出", "circle", "arrow"];
        return tags.Any(tag => query.Contains(tag, StringComparison.OrdinalIgnoreCase)) ? ModelChannel.Box : null;
    }

    // Each turn starts with a snapshot of the active route. No alternate host, fallback
    // request, or duplicate model call. A new service after this point invalidates the turn.
    private ExternalRoute? SelectTurnRoute(string query, Scene scene, bool voiceInput, bool wantsImage)
    {
        if (!Policy.External) return null;
        var origin = remote;
        bool visual = scene.Latest != null && (origin == null || wantsImage || FullDisplayActive ||
            routing.Choice(ModelChannel.Image) == RoutingPolicy.Local);
        bool state = (origin == null || StateAllowed || routing.Choice(ModelChannel.State) == RoutingPolicy.Local) &&
            StateFor(scene) != null;
        string id = routing.Resolve(voiceInput, visual, state, MarkIntent(query), GameModelOverride,
            forceOffline ? null : origin?.Client.ModelId, FullDisplayActive);
        if (id == RoutingPolicy.Local) return null;
        if (origin == null || forceOffline) throw new InvalidOperationException("没有启用外部来源，问题未发送。");
        if (id == origin.Client.ModelId) return origin;
        var entry = isMagpie ? catalog.FirstOrDefault(m => m.Id == id) : null;
        if (isMagpie ? entry == null : !sessionApiModels.Contains(id))
            throw new InvalidOperationException("指定的模型已不可用。请核对游戏配置或「设置 → AI 来源」，问题未发送。");
        if (wantsImage && entry?.Images == false)
            throw new InvalidOperationException("指定的模型不支持附图，请选择视觉模型或改为仅文字。问题未发送。");
        // Destination changes require a per-turn decision before any data is released, even
        // when credentials and the local Magpie listener are shared between providers.
        var scope = "问题文字" + (wantsImage ? "、当前一帧" : "") + (StateAllowed ? "、当前状态" : "") +
            (MemoryAllowed ? "、相关记忆与指令" : "");
        string label = (isMagpie ? "Magpie" : origin.Client.Endpoint.IdnHost) + " · " + id;
        if (MessageBox.Show(this,
            $"本轮指定的模型与默认来源不同。\n\n默认   {origin.Label}\n本轮   {label}\n发送   {scope}\n\n只对这一次提问生效。是否发送？",
            "确认本轮模型", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes ||
            remote != origin || closing || FullDisplayActive ||
            (isMagpie ? entry == null || !catalog.Contains(entry) : !sessionApiModels.Contains(id)))
            throw new InvalidOperationException("未向其他模型发送问题。");
        var client = new ApiModel(ApiUrl.Text.Trim(), id, ApiSecret.Password,
            entry?.PreferResponses ?? WireFormat.SelectedIndex == 1) { Persona = Companion };
        return new(client, label, wantsImage, entry?.Images != false);
    }

    // The guide query, saved question and target verification always see exactly what the
    // player typed. Add preferences at inference time only, after retrieval and consent.
    private sealed class RoutedModel(IVisionModel inner, string prompt) : IVisionModel
    {
        public bool IsInstalled => inner.IsInstalled;
        public Task StartAsync(CancellationToken ct) => inner.StartAsync(ct);
        public Task InstallAsync(IProgress<string> progress, CancellationToken ct) => inner.InstallAsync(progress, ct);
        public Task<ModelAnswer> AskAsync(string question, string context, byte[] jpeg, CancellationToken ct) =>
            inner.AskAsync(prompt, context, jpeg, ct);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private async Task<Reply> RouteAnswer(string question, Scene scene, GameContext context, ExternalRoute? route,
        bool share, CancellationToken ct, TurnContext turn)
    {
        string prompt = WithGameInstructions(question, route != null);
        IVisionModel inner = route == null ? model : route.Client;
        var client = new RoutedModel(inner, prompt);
        var q = new Questions(client, FrameImages.Jpeg);
        Reply answer;
        if (route != null)
        {
            if (FullDisplayActive || share && !AllowRemoteImage)
                throw new InvalidOperationException("画面范围已变化，请核对后重新提问。未发送。");
            answer = await q.AskExternal(question, scene, route.Label, share, ct, turn);
        }
        else
        {
            if (remote != null)
                turn = turn with { State = StateFor(scene), Memory = memories.Recall(CurrentGameId, question) };
            var local = AIImageEnabled ? scene : new Scene(null, null, null, scene.Generation);
            answer = await q.Ask(question, local, context, ct, turn);
            if (local.Latest == null && answer.Evidence is "尚未分析画面" or "本地画面" && model.IsInstalled)
            {
                string detail = turn.Prompt();
                if (!string.IsNullOrWhiteSpace(context.Name) && context.Name != "未识别窗口")
                    detail = $"当前游戏名称（仅供参考） · {context.Name}\n" + detail;
                var text = await client.AskAsync(question, detail, [], ct);
                answer = new(text.Text, "本地文字" + (turn.State == null ? "" : " · 游戏状态") +
                    (string.IsNullOrWhiteSpace(turn.Memory) ? "" : " · 记忆"), null, scene.Generation);
            }
        }
        if (answer.Box != null)
        {
            var target = MarkNote.Infer(question, answer.Text);
            var channel = target.Style == MarkStyle.Button ? ModelChannel.Label : ModelChannel.Box;
            if (!routing.Enabled(channel)) return answer with { Box = null };
        }
        return answer;
    }
}
