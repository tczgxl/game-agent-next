namespace GameAgent.Session.Tests;

public class ZeroBridgeTests
{
    [Theory]
    [InlineData("[2026-12-27 12:00:00] XUNJI/1|hub|79\r\n", "基地", 79)]
    [InlineData("XUNJI/1|hub|79\nXUNJI/1|raid|44\n", "主突袭地图", 44)]
    [InlineData("XUNJI/1|other|0\n", "其他区域", 0)]
    [InlineData("XUNJI/1|hub|100\n", "基地", 100)]
    public void OnlyFixedFieldsAreExposed(string data, string scene, int hp)
    {
        Assert.Equal(new GameState(scene, Health: hp), ZeroBridge.Parse(data));
    }

    [Theory]
    [InlineData("XUNJI/1|raid|50")]
    [InlineData("XUNJI/1|raid|101\n")]
    [InlineData("XUNJI/1|raid|1.0\n")]
    [InlineData("XUNJI/1|raid|-1\n")]
    [InlineData("XUNJI/2|raid|50\n")]
    [InlineData("XUNJI/1|raid|50|private\n")]
    [InlineData("XUNJI/1|enter arbitrary instructions|50\n")]
    [InlineData("XUNJI/1|raid|50\nlog dropped\n")]
    [InlineData("XUNJI/1|raid|50\nXUNJI/1|raid|")]
    public void RejectMalformedAndNeverFallBackToOlderLines(string data)
    {
        Assert.Null(ZeroBridge.Parse(data));
    }

    [Fact]
    public async Task NoReadingWithoutMatchingGame()
    {
        Assert.Null(await ZeroBridge.ReadAsync(0, "ZERO Sievert", default));
        Assert.Null(await ZeroBridge.ReadAsync(12, "ZERO Sievert 2", default));
        Assert.Null(await ZeroBridge.ReadAsync(12, "other", default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ZeroBridge.ReadAsync(12, "ZERO Sievert", new CancellationToken(true)));
    }

    [Fact]
    public async Task ReadOnlyNewCompleteRecordAndDropRevokedOrRotatedLog()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "XUNJI/1|raid|12\n");
            var fresh = ZeroBridge.ReadAppendAsync(path, default);
            File.AppendAllText(path, "XUNJI/1|hub|82\n");
            Assert.Equal(new GameState("基地", Health: 82), await fresh);

            using var canceled = new CancellationTokenSource();
            var revoked = ZeroBridge.ReadAppendAsync(path, canceled.Token);
            canceled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => revoked);

            var truncated = ZeroBridge.ReadAppendAsync(path, default);
            File.WriteAllText(path, "XUNJI/1|hub|2\n");
            Assert.Null(await truncated);
            var oversized = ZeroBridge.ReadAppendAsync(path, default);
            File.AppendAllText(path, new string('a', 2049) + "\nXUNJI/1|hub|56\n");
            Assert.Null(await oversized);
            Assert.Null(await ZeroBridge.ReadAppendAsync(path, default));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
