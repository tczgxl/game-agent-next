using OpenCvSharp;
using Xunit;

namespace GameAgent.Vision.Tests;

public sealed class AppearanceVerifierTests
{
    private const int Width = 320, Height = 180;
    private static readonly Region Proposal = new(.25, .25, .5, .5);

    [Theory]
    [InlineData("这个东西在哪")]
    [InlineData("圆形目标在哪")]
    [InlineData("红色和蓝色分别在哪里")]
    [InlineData("不是红色的那个")]
    [InlineData("黑色和绿色的图标")]
    [InlineData("橙黄色的牌子")]
    public void NoUniqueColorLeavesProposalUntouched(string question)
    {
        Assert.Equal(Proposal, AppearanceVerifier.Refine(question, [], Width, Height, Proposal));
    }

    [Theory]
    [InlineData("红色", 0xe72619)]
    [InlineData("红色", 0xe7192a)]
    [InlineData("橙色", 0xff7447)]
    [InlineData("橘色", 0xe4903b)]
    [InlineData("黄色", 0xebd951)]
    [InlineData("绿色", 0x399463)]
    [InlineData("青色", 0x31bcb1)]
    [InlineData("蓝色", 0x257bea)]
    [InlineData("紫色", 0x972bc0)]
    [InlineData("粉色", 0xe667ae)]
    public void RefinesTexturedTargetAcrossColorBands(string color, int rgb)
    {
        var data = new byte[Width * Height * 4];
        using var frame = Mat.FromPixelData(Height, Width, MatType.CV_8UC4, data);
        Cv2.Rectangle(frame, new Rect(113, 74, 60, 48), Bgra(rgb), -1);
        Cv2.Circle(frame, new Point(144, 94), 11, Bgra(0xf8f8f8), -1);
        Cv2.Line(frame, new Point(130, 78), new Point(163, 110), Bgra(0x222222), 2);
        var found = AppearanceVerifier.Refine($"找一下{color}物体", data, Width, Height, Proposal);
        Assert.Equal(new Region(113d / Width, 74d / Height, 60d / Width, 48d / Height), found);
    }

    [Fact]
    public void OffsetProposalFollowsMeasuredOutlineAtDifferentScalesAndLocations()
    {
        var random = new Random(126);
        var pixels = new byte[Width * Height * 4];
        using var frame = Mat.FromPixelData(Height, Width, MatType.CV_8UC4, pixels);
        for (int i = 0; i < 24; i++)
        {
            int radius = random.Next(12, 38);
            int x = random.Next(2 * radius, Width - 2 * radius);
            int y = random.Next(2 * radius, Height - 2 * radius);
            var proposal = new Region((x - radius * 1.3) / Width, (y - radius * .6) / Height,
                2.3 * radius / Width, 1.6 * radius / Height);
            frame.SetTo(Bgra(0x132638));
            Cv2.Circle(frame, new Point(x, y), radius, Bgra(0xee8130), -1);
            Cv2.Circle(frame, new Point(x, y), radius - 4, Bgra(0x18364b), -1);
            var found = AppearanceVerifier.Refine("橙色圆环", pixels, Width, Height, proposal);
            Assert.Equal(new Region((double)(x - radius) / Width, (double)(y - radius) / Height,
                (2d * radius + 1) / Width, (2d * radius + 1) / Height), found);
        }
    }

    [Fact]
    public void SameColorNeedsUniqueShapeAndRejectsTwoMatchingTargets()
    {
        var pixels = new byte[Width * Height * 4];
        using var frame = Mat.FromPixelData(Height, Width, MatType.CV_8UC4, pixels);
        Cv2.Circle(frame, new Point(122, 95), 22, Bgra(0x36b95d), -1);
        Cv2.Rectangle(frame, new Rect(178, 66, 44, 44), Bgra(0x37a56b), -1);
        Region? Find(string question) => AppearanceVerifier.Refine(question, pixels, Width, Height, Proposal);
        Assert.Null(Find("绿色物体在哪"));
        Assert.Null(Find("蓝色物体在哪"));
        Assert.Equal(100d / Width, Find("绿色的圆形物体")!.Value.X);
        Assert.Equal(178d / Width, Find("绿色方块")!.Value.X);
        Cv2.Circle(frame, new Point(198, 140), 18, Bgra(0x48bf4e), -1);
        Assert.Null(Find("绿色圆形在哪"));
    }

    [Fact]
    public void RejectsUnsupportedLocationPartialObjectsAndInvalidFrames()
    {
        var data = new byte[Width * Height * 4];
        using var frame = Mat.FromPixelData(Height, Width, MatType.CV_8UC4, data);
        Cv2.Circle(frame, new Point(30, 90), 22, Bgra(0xffdd22), -1);
        Assert.Null(AppearanceVerifier.Refine("黄色圆形", data, Width, Height, Proposal));
        Cv2.Circle(frame, new Point(160, 8), 22, Bgra(0xffdd22), -1);
        Assert.Null(AppearanceVerifier.Refine("黄色圆形", data, Width, Height, new Region(.4, 0, .2, .25)));
        Assert.Null(AppearanceVerifier.Refine("黄色", [], Width, Height, Proposal));
        Assert.Null(AppearanceVerifier.Refine("黄色", data, Width, Height, Proposal with { X = double.NaN }));
    }

    // Regression inputs from a model run. The tests redraw only the relevant geometry, without the desktop app.
    [Theory]
    [InlineData(.615, .492, .085, .108, 593, 245)]
    [InlineData(.720, .480, .100, .080, 701, 230)]
    [InlineData(.700, .120, .130, .310, 709, 157)]
    [InlineData(.630, .220, .100, .150, 614, 121)]
    [InlineData(.468, .298, .094, .170, 452, 170)]
    [InlineData(.295, .445, .090, .150, 283, 239)]
    public void RoundTargetWithBorderCanOverlapCrescent(double x, double y, double w, double h, int left, int top)
    {
        var pixels = DrawScene(left, top);
        var found = Assert.IsType<Region>(AppearanceVerifier.Refine("橙色圆形信标在哪里？请标记它。",
            pixels, 960, 540, new Region(x, y, w, h)));
        double dw = Math.Max(0, Math.Min(left + 86, (found.X + found.Width) * 960) - Math.Max(left, found.X * 960));
        double dh = Math.Max(0, Math.Min(top + 86, (found.Y + found.Height) * 540) - Math.Max(top, found.Y * 540));
        double iou = dw * dh / (86 * 86 + found.Width * 960 * found.Height * 540 - dw * dh);
        Assert.True(iou >= .5, $"IoU = {iou:F3}, box = {found}");
    }

    [Fact]
    public void CrescentAloneCannotStandInForOrangeCircle()
    {
        var pixels = DrawScene(null, null);
        var proposal = new Region(.70, .12, .13, .21);
        Assert.Null(AppearanceVerifier.Refine("橙色的圆形信标在哪里", pixels, 960, 540, proposal));
    }

    private static Scalar Bgra(int rgb) => new(rgb & 255, (rgb >> 8) & 255, rgb >> 16, 255);

    private static byte[] DrawScene(int? left, int? top)
    {
        var pixels = new byte[960 * 540 * 4];
        using var frame = Mat.FromPixelData(540, 960, MatType.CV_8UC4, pixels);
        frame.SetTo(Bgra(0x214361));
        Cv2.Circle(frame, new Point(742, 129), 54, Bgra(0xffcc99), -1);
        Cv2.Circle(frame, new Point(728, 115), 49, Bgra(0x214361), -1);
        if (left is { } x && top is { } y)
        {
            var center = new Point(x + 43, y + 43);
            Cv2.Circle(frame, center, 40, Bgra(0xffc67c), -1);
            Cv2.Circle(frame, center, 37, Bgra(0x121c2a), -1);
            Cv2.Circle(frame, center, 32, Bgra(0xff7447), -1);
            Point[] icon = [new(x + 43, y + 13), new(x + 66, y + 60), new(x + 43, y + 49), new(x + 20, y + 60)];
            Cv2.FillPoly(frame, new[] { icon }, Bgra(0x391f37));
        }
        return pixels;
    }
}
