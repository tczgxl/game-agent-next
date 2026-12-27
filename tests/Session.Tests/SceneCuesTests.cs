using static GameAgent.Session.Tests.TrackingSessionTests;

namespace GameAgent.Session.Tests;

public sealed class SceneCuesTests
{
    [Theory]
    [InlineData(250)]
    [InlineData(500)]
    public void EachCutMustSettleAndTriggersOnce(int step)
    {
        var cues = new SceneCues();
        var moments = new List<int>();
        for (int t = 0; t < 18000; t += step)
        {
            byte tone = t switch { < 3000 => 60, < 10000 => 190, _ => 70 };
            if (cues.Observe(Solid(t, tone))) moments.Add(t);
        }
        Assert.Equal([5500, 12500], moments);
    }

    [Fact]
    public void MovementRestartsSettlingEvenIfEachStepIsSmall()
    {
        var cues = new SceneCues();
        Assert.False(cues.Observe(Solid(0, 40)));
        for (int i = 0; i <= 8; i++)
            Assert.False(cues.Observe(Solid(500 + i * 500, (byte)(100 + 12 * i))));
        for (int t = 5000; t < 7000; t += 500)
            Assert.False(cues.Observe(Solid(t, 196)));
        Assert.True(cues.Observe(Solid(7000, 196)));
    }

    [Fact]
    public void SmallAnimationsAndGradualLightingDoNotTrigger()
    {
        var cues = new SceneCues();
        for (int t = 0; t < 30000; t += 500)
        {
            var frame = Solid(t, (byte)(45 + t / 250));
            int left = (t / 500 * 3) % 60;
            for (int y = 0; y < 80; y++)
                Array.Fill(frame.Bgra, (byte)255, (y * 80 + left) * 4, 12 * 4);
            Assert.False(cues.Observe(frame));
        }
    }

    [Fact]
    public void FlashAndBlackoutDoNotTriggerButNewSceneAfterLoadingCan()
    {
        var cues = new SceneCues();
        for (int t = 0; t < 15000; t += 500)
        {
            byte tone = t switch
            {
                < 1000 => 0,
                < 2000 => 80,
                < 3500 => 255,
                < 8000 => 5,
                < 12000 => 80,
                _ => 0
            };
            Assert.False(cues.Observe(Solid(t, tone)));
        }
        for (int t = 15000; t < 17500; t += 500)
            Assert.False(cues.Observe(Solid(t, 170)));
        Assert.True(cues.Observe(Solid(17500, 170)));
    }

    [Theory]
    [InlineData("reset")]
    [InlineData("gap")]
    [InlineData("resize")]
    [InlineData("invalid")]
    [InlineData("rewind")]
    public void DiscontinuitiesForgetBothReferenceAndPendingCut(string reason)
    {
        var cues = new SceneCues();
        Assert.False(cues.Observe(Solid(0, 50)));
        for (int t = 500; t <= 2500; t += 500)
            Assert.False(cues.Observe(Solid(t, 150)));
        if (reason == "reset") cues.Reset();
        if (reason == "invalid") Assert.False(cues.Observe(Solid(2600) with { Bgra = [0] }));
        int start = reason switch { "gap" => 4000, "rewind" => 0, _ => 3000 };
        for (int t = start; t < start + 6000; t += 500)
            Assert.False(cues.Observe(Solid(t, 150, width: reason == "resize" ? 96 : 80)));
    }
}
