namespace GameAgent.Session;

public enum TalkAction { None, Text, Begin, Send }

public sealed class HoldToTalk
{
    private enum State { Idle, Holding, Recording }
    private const long HoldMilliseconds = 250;
    private State state;
    private long pressedAt;
    public bool Holding => state == State.Holding;

    public void Reset() => state = State.Idle;

    public void Press(long now)
    {
        if (state != State.Idle) return;
        pressedAt = now;
        state = State.Holding;
    }

    public TalkAction Step(long now, bool down)
    {
        if (state == State.Idle) return TalkAction.None;
        if (!down)
        {
            bool recording = state == State.Recording;
            Reset();
            if (recording) return TalkAction.Send;
            // A delayed release sample cannot prove the key was held through the threshold.
            return now - pressedAt < HoldMilliseconds ? TalkAction.Text : TalkAction.None;
        }
        if (state == State.Holding && now - pressedAt >= HoldMilliseconds)
        {
            state = State.Recording;
            return TalkAction.Begin;
        }
        return TalkAction.None;
    }
}
