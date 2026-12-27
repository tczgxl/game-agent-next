namespace GameAgent.Session.Tests;

public sealed class HoldToTalkTests
{
    private readonly HoldToTalk key = new();

    private void Expect(long now, bool down, TalkAction action = TalkAction.None) =>
        Assert.Equal(action, key.Step(now, down));

    [Fact]
    public void PollingWithoutPressNeverStartsAnAction()
    {
        Expect(0, false);
        Expect(30, true);
        Expect(900, true);
        Expect(930, false);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(249)]
    public void ShortPressOpensTextOnceEvenWithoutADownSample(int elapsed)
    {
        key.Press(100);
        Expect(100 + elapsed, false, TalkAction.Text);
        Expect(400, false);
        key.Press(500);
        Expect(530, true);
        Expect(560, false, TalkAction.Text);
    }

    [Fact]
    public void HoldingThroughThresholdStartsOnceAndReleaseSendsOnce()
    {
        key.Press(0);
        Expect(249, true);
        Expect(250, true, TalkAction.Begin);
        Expect(280, true);
        Expect(7000, true);
        Expect(7030, false, TalkAction.Send);
        Expect(7060, false);
        key.Press(7090);
        Expect(7360, true, TalkAction.Begin);
        Expect(7390, false, TalkAction.Send);
    }

    [Theory]
    [InlineData(250)]
    [InlineData(251)]
    [InlineData(600)]
    public void LateReleaseWithoutBeginDoesNotOpenTextOrSend(int elapsed)
    {
        key.Press(30);
        Expect(279, true);
        Expect(30 + elapsed, false);
        Expect(900, false);
        key.Press(930);
        Expect(970, false, TalkAction.Text);
    }

    [Fact]
    public void DuplicatePressDoesNotRestartTimerOrRecording()
    {
        key.Press(30);
        key.Press(270);
        Expect(280, true, TalkAction.Begin);
        key.Press(290);
        Expect(600, true);
        Expect(630, false, TalkAction.Send);
        Expect(660, false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResetDiscardsPendingOrActiveHoldUntilNewPress(bool began)
    {
        key.Press(30);
        if (began) Expect(300, true, TalkAction.Begin);
        key.Reset();
        Expect(began ? 330 : 60, false);
        Expect(360, true);
        Expect(900, true);
        Expect(930, false);
        key.Press(960);
        Expect(1210, true, TalkAction.Begin);
        Expect(1240, false, TalkAction.Send);
    }
}
