using GameAgent.Vision;

namespace GameAgent.Session.Tests;

public sealed class LightWatchTests
{
    private static readonly Region Button = new(.25, .4, .5, .2);
    private readonly LightWatch watch = new();

    private static Frame Picture(long at, int light = 0, int flash = 0, int noise = 0,
        double coverage = 1, int width = 240, int height = 140, Region? button = null, bool stripes = false,
        int background = 34)
    {
        Region area = button ?? Button;
        var pixels = new byte[width * height * 4];
        var random = new Random((int)at);
        for (int y = 0, i = 0; y < height; y++)
            for (int x = 0; x < width; x++, i += 4)
            {
                double u = (x + .5) / width, v = (y + .5) / height;
                bool control = u >= area.X && u < area.X + area.Width && v >= area.Y && v < area.Y + area.Height;
                int value = control ? 56 + (u < area.X + area.Width * coverage ? light : 0) : background;
                value += flash + random.Next(-noise, noise + 1);
                if (stripes && !control && (x / 24) % 2 == 0) value += 130;
                pixels[i] = pixels[i + 1] = pixels[i + 2] = (byte)Math.Clamp(value, 0, 255);
                pixels[i + 3] = 255;
            }
        return new(pixels, width, height, at);
    }

    [Fact]
    public void RequiresDistinctFramesAndElapsedTimeThenVerifiesReversion()
    {
        Assert.True(watch.Arm(Picture(0), Button));
        Assert.Equal(LightReading.Waiting, watch.Observe(Picture(50), Button));
        var first = Picture(100, 100);
        for (int i = 0; i < 8; i++) Assert.Equal(LightReading.Candidate, watch.Observe(first, Button));
        Assert.Equal(LightReading.Candidate, watch.Observe(Picture(410, 100), Button));
        Assert.Equal(LightReading.Confirmed, watch.Observe(Picture(510, 100), Button));
        Assert.Equal(LightReading.Waiting, watch.Observe(Picture(700), Button));
        Assert.Equal(LightReading.Waiting, watch.Observe(Picture(710), Button));
        Assert.Equal(LightReading.Confirmed, watch.Observe(Picture(920, 90), Button));
        Assert.Equal(LightReading.Waiting, watch.Observe(Picture(1000), Button));
        Assert.Equal(LightReading.Reverted, watch.Observe(Picture(1200), Button));
        Assert.Equal(LightReading.Waiting, watch.Observe(Picture(1200), Button));
        Assert.Equal(LightReading.Waiting, watch.Observe(Picture(1600), Button));
    }

    [Fact]
    public void RejectsShortFlashesPartialHighlightsAndNoise()
    {
        Assert.True(watch.Arm(Picture(100), Button));
        foreach (var time in new[] { 200, 250, 300, 350 })
            Assert.Equal(LightReading.Candidate, watch.Observe(Picture(time, 130), Button));
        for (int i = 400; i < 2400; i += 100)
            Assert.Equal(LightReading.Waiting, watch.Observe(Picture(i, 160, coverage: .25, noise: 18), Button));
        Assert.Equal(LightReading.Candidate, watch.Observe(Picture(2400, 70), Button));
    }

    [Fact]
    public void GlobalFlashAndFadeDoNotTriggerOrPreventLaterDetection()
    {
        int tick = 0;
        Assert.True(watch.Arm(Picture(0), Button));
        foreach (int change in new[] { 30, 70, 110, 140, 140, 100, 0, -24 })
            Assert.Equal(LightReading.Waiting, watch.Observe(Picture(tick += 200, flash: change), Button));
        for (int i = 0; i < 3; i++)
            Assert.Equal(i < 2 ? LightReading.Candidate : LightReading.Confirmed,
                watch.Observe(Picture(tick += 200, 52, flash: 8, noise: 10), Button));
    }

    [Fact]
    public void LostWhenControlDisappearsIntoLightBackdrop()
    {
        Assert.True(watch.Arm(Picture(0, background: 212), Button));
        Assert.Equal(LightReading.Lost, watch.Observe(Picture(200, 156, background: 212), Button));
    }

    [Fact]
    public void RequiresSameLockedPositionAndContiguousStream()
    {
        foreach (var (bad, box) in new (Frame, Region?)[]
        {
            (Picture(200), null), (Picture(200), Button with { Y = .6 }),
            (Picture(200), Button with { Width = .75 }), (Picture(200), Button with { X = double.NaN }),
            (Picture(200, width: 180), Button), (Picture(1500), Button), (Picture(40), Button),
            (Picture(200, 140, stripes: true), Button), (new Frame([], 240, 140, 200), Button)
        })
        {
            Assert.True(watch.Arm(Picture(100), Button));
            Assert.Equal(LightReading.Lost, watch.Observe(bad, box));
            Assert.Equal(LightReading.Lost, watch.Observe(Picture(250, 130), Button));
        }
    }

    [Fact]
    public void RejectedArmAndResetClearPreviousBaseline()
    {
        Assert.False(watch.Arm(Picture(0), new(0, 0, .015, .015)));
        Assert.False(watch.Arm(new Frame([], 1, 1, 0), Button));
        Assert.True(watch.Arm(Picture(0), Button));
        Assert.False(watch.Arm(Picture(0), Button with { X = -1 }));
        Assert.Equal(LightReading.Lost, watch.Observe(Picture(200, 80), Button));
        Assert.True(watch.Arm(Picture(0), Button));
        watch.Reset();
        Assert.Equal(LightReading.Lost, watch.Observe(Picture(200, 80), Button));
    }

    [Theory]
    [InlineData(0, 0, .2, .2)]
    [InlineData(.8, .8, .2, .2)]
    [InlineData(.1, .15, .8, .7)]
    [InlineData(0, .25, 1, .2)]
    [InlineData(.25, 0, .2, 1)]
    public void CanUseFixedSelectionAtEdgesAndWithSlightTrackerJitter(double x, double y, double w, double h)
    {
        Region target = new(x, y, w, h);
        Assert.True(watch.Arm(Picture(0, button: target), target));
        Assert.Equal(LightReading.Candidate, watch.Observe(Picture(200, 100, button: target), target));
        Assert.Equal(LightReading.Candidate, watch.Observe(Picture(400, 100, button: target), target with { Width = w * .95 }));
        Assert.Equal(LightReading.Confirmed, watch.Observe(Picture(600, 100, button: target), target));
    }
}
