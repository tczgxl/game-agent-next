namespace GameAgent.Inference;

public enum ModelChannel { Image, Text, State, Speech, Voice, Dialog, Box, Label }

/// <summary>Only the currently activated service can supply an external model. A pinned route
/// that no longer exists is an error, never a reason to send the turn somewhere else.</summary>
public sealed record RoutingPolicy
{
    public const string Local = "local";
    public const string SystemVoice = "windows";
    public HashSet<ModelChannel> Disabled { get; init; } = [];
    public Dictionary<ModelChannel, string> Models { get; init; } = [];

    public bool Enabled(ModelChannel channel) => !Disabled.Contains(channel);
    public string Choice(ModelChannel channel) => Models.GetValueOrDefault(channel, "");

    public static bool ValidSessionModel(string id, string secret) =>
        id.Length is > 0 and <= 180 && id is not (Local or SystemVoice) &&
        char.IsAsciiLetterOrDigit(id[0]) && id.All(c => char.IsAsciiLetterOrDigit(c) || "._:+/@-".Contains(c)) &&
        !id.StartsWith("sk-", StringComparison.OrdinalIgnoreCase) &&
        (secret.Length == 0 || !id.Contains(secret, StringComparison.Ordinal));

    // Only local engine preferences may survive a restart. Never deserialize a route to a service.
    public RoutingPolicy LocalPreferences() => new()
    {
        Disabled = Disabled?.Where(c => Enum.IsDefined(c)).ToHashSet() ?? [],
        Models = Models?.Where(x => Enum.IsDefined(x.Key) &&
            (x.Key == ModelChannel.Voice ? x.Value == SystemVoice : x.Value == Local))
            .ToDictionary(x => x.Key, x => x.Value) ?? []
    };

    public string Resolve(bool voice, bool frame, bool state, ModelChannel? mark, string? game,
        string? activeModel, bool fullDisplay)
    {
        var input = voice ? ModelChannel.Speech : ModelChannel.Text;
        if (!Enabled(input)) throw new InvalidOperationException(voice
            ? "语音输入已关闭。可在「设置 → 输入」重新启用。"
            : "文本输入已关闭。可在「设置 → 输入」重新启用。");
        if (fullDisplay || game == Local) return Local;
        List<ModelChannel> fields = [];
        if (frame && Enabled(ModelChannel.Image))
        {
            if (mark is ModelChannel.Box or ModelChannel.Label && Enabled(mark.Value)) fields.Add(mark.Value);
            fields.Add(ModelChannel.Image);
        }
        if (state && Enabled(ModelChannel.State)) fields.Add(ModelChannel.State);
        fields.Add(input);
        if (Enabled(ModelChannel.Dialog)) fields.Add(ModelChannel.Dialog);
        // A local-only preference on any included source wins over the other scopes.
        if (fields.Any(c => Choice(c) == Local)) return Local;
        string? selected = string.IsNullOrWhiteSpace(game)
            ? fields.Select(Choice).FirstOrDefault(m => m.Length > 0) : game;
        if (string.IsNullOrWhiteSpace(activeModel))
        {
            if (selected != null) throw new InvalidOperationException(
                "这次提问指定了外部模型，但当前没有启用对应服务。请在「设置 → AI 来源」核对，或改为继承。未发送。");
            return Local;
        }
        return selected ?? activeModel;
    }
}
