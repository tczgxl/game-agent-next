using GameAgent.Vision;

namespace GameAgent.Session.Tests;

public class CalloutTests
{
    [Theory]
    [InlineData("在「继续」按钮上留言『先存档』", "继续按钮在右下方。", "先存档")]
    [InlineData("给按钮留言 是这里吗", "", "是这里吗")]
    [InlineData("给按钮留言「箭头指向留言板」", "", "箭头指向留言板")]
    [InlineData("给启动键写上：再出发", "这是一段很长很长的解释，别遮住按钮。", "再出发")]
    [InlineData("在选项上留言“别忘了\n护盾”", "", "别忘了护盾")]
    [InlineData("哪个按钮？", "从这里开始。然后看左边。", "从这里开始")]
    [InlineData("点哪里", "按钮在屏幕最下方偏右的第三个位置。", "看这里")]
    [InlineData("哪里？", "是右上角的按钮。", "是右上角的按钮")]
    [InlineData("标出飞船", "在右上角。", null)]
    public void PicksOnlyTheBriefLabel(string query, string answer, string? expected) =>
        Assert.Equal(expected, Callout.Message(query, answer));

    [Fact]
    public void KeepsEmojiAndCombiningSequencesIntact()
    {
        Assert.Equal("去🐳…", Callout.Shorten("去🐳水里", 3));
        Assert.Equal("复e\u0301…", Callout.Shorten("复e\u0301水里", 3));
        Assert.Equal("小心", Callout.Compact("小\u202e心"));
    }

    private static Frame Scene(byte left, byte right, long time)
    {
        byte[] pixels = new byte[32 * 18 * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = pixels[i + 1] = pixels[i + 2] = i / 4 % 32 < 16 ? left : right;
            pixels[i + 3] = 255;
        }
        return new Frame(pixels, 32, 18, time);
    }

    [Fact]
    public void RespondsToLocalBackdropAndAvoidsChatter()
    {
        var contrast = new MarkContrast();
        Region left = new(.15, .3, .1, .2), right = new(.75, .3, .1, .2);
        contrast.Sample(Scene(0, 254, 100));
        Assert.False(contrast.Bright(left, true));
        Assert.True(contrast.Bright(right, false));
        contrast.Sample(Scene(255, 0, 101));
        Assert.False(contrast.Bright(left, true));
        contrast.Sample(Scene(135, 135, 400));
        Assert.False(contrast.Bright(left, false));
        Assert.True(contrast.Bright(right, true));
        contrast.Sample(null);
        Assert.False(contrast.Bright(right, true));
    }

    [Fact]
    public void HandlesVerySmallFramesAndClearing()
    {
        var contrast = new MarkContrast();
        var edge = new Region(.98, .98, .02, .02);
        contrast.Sample(new Frame(Enumerable.Repeat((byte)255, 16).ToArray(), 2, 2, 0));
        Assert.True(contrast.Bright(edge, false));
        contrast.Sample(new Frame([], 2, 2, 0));
        Assert.False(contrast.Bright(edge, true));
    }
}
