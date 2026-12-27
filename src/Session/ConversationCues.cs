namespace GameAgent.Session;

public enum ConversationCue { Arrival, NewView, Pause, Oxygen, Fuel, Health }

// Time is monotonic and supplied by the foreground capture loop, not by a background timer.
public sealed class ConversationCues
{
    private long? attentiveSince;
    private long nextAllowed;
    private bool greeted, checkedIn;
    private readonly HashSet<ConversationCue> warned = [];

    public void Suspend() => attentiveSince = null;
    public void Quiet(long now, int seconds, bool userSpoke = false)
    {
        Suspend();
        nextAllowed = Math.Max(nextAllowed, now + seconds * 1000L);
        greeted = true;
        if (userSpoke) checkedIn = false;
    }

    public ConversationCue? Observe(long now, bool changed, GameState? state, int spacing)
    {
        if (state?.Paused == true) { Suspend(); return null; }
        attentiveSince ??= now;
        long engaged = now - attentiveSince.Value;
        foreach (var (kind, value) in new[] { (ConversationCue.Oxygen, state?.Oxygen),
            (ConversationCue.Health, state?.Health), (ConversationCue.Fuel, state?.Fuel) })
        {
            if (value > 32) warned.Remove(kind);
            if (now >= nextAllowed && engaged >= 3000 && value is > 0 and <= 15 && warned.Add(kind))
                return Fire(kind);
        }
        if (now < nextAllowed) return null;
        if (!greeted && engaged >= 12000) return Fire(ConversationCue.Arrival);
        if (changed && engaged >= 3500) return Fire(ConversationCue.NewView);
        if (!checkedIn && engaged >= Math.Max(spacing, 120) * 1000L) return Fire(ConversationCue.Pause);
        return null;

        ConversationCue Fire(ConversationCue cue)
        {
            Quiet(now, spacing);
            checkedIn = cue == ConversationCue.Pause;
            return cue;
        }
    }

    public static string Line(ConversationCue cue, GameState? state, int variety = 0) => cue switch
    {
        ConversationCue.Arrival => "今天想自己探路，还是要我帮你找线索呀？",
        ConversationCue.NewView when variety % 2 == 0 => "换了个地方呀，要不要一起找找能互动的东西？",
        ConversationCue.NewView => "刚才画面变了，你想先看哪儿？",
        ConversationCue.Oxygen => $"氧气只剩百分之{state?.Oxygen}了，要先找补给吗？",
        ConversationCue.Health => $"生命值只剩百分之{state?.Health}了，要找个地方恢复吗？",
        ConversationCue.Fuel => $"燃料只剩百分之{state?.Fuel}了，要看看附近的补给吗？",
        _ => "需要我给一点提示吗？我会避开剧透的。"
    };
}
