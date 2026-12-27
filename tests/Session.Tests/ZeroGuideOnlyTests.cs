using System.Runtime.CompilerServices;
using GameAgent.Guides;
using GameAgent.Session;

namespace GameAgent.Session.Tests;

// Use only the public files, even on a developer's machine with local indexes.
public sealed class ZeroGuideOnlyTests : IDisposable
{
    private const string Guide = "ZERO-Sievert-新手攻略.gamepack";
    private readonly string directory = Directory.CreateTempSubdirectory("zero-guides-").FullName;
    private static string Source([CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "../../packs/game-center/steam-1782120"));

    public ZeroGuideOnlyTests()
    {
        foreach (var name in new[] { "manifest.json", "intents.json", "sources.json", Guide })
            File.Copy(Path.Combine(Source(), name), Path.Combine(directory, name));
    }

    public void Dispose() => Directory.Delete(directory, true);

    [Fact]
    public void AllBeginnerCardsWorkOfflineWithoutTheGame()
    {
        var pack = Assert.IsType<ZeroPack>(ZeroPack.Load(directory));
        Assert.Equal(15, pack.CardCount);
        Assert.Equal(0, pack.ItemCount);
        Assert.Contains("绿色圆圈", pack.Answer("新手怎么撤离？", true, true, true, false));
        Assert.Contains("酒保", pack.Answer("第一次玩，开局先做啥？", true, true, true, false));
        Assert.NotEmpty(pack.Search("撤离"));
        foreach (var card in GuideFiles.Read(Path.Combine(directory, Guide)).Entries)
        foreach (var query in card.Questions)
        {
            Assert.StartsWith(card.Answer, pack.Answer(query, true, true, true, false));
            Assert.StartsWith(card.Hint, pack.Answer(query, true, false, false, true));
        }
    }

    [Fact]
    public void GuideOnlyModeHonorsPermissionsAndNeverInventsItemData()
    {
        var pack = Assert.IsType<ZeroPack>(ZeroPack.Load(directory));
        Assert.Null(pack.Answer("新手怎么撤离？", false, true, true, false));
        Assert.Empty(pack.Search("", guides: false, catalog: true));
        foreach (var q in new[] { "有哪些枪械", "绷带能卖吗？", "EC 74 和 EC 74U 哪把好？", "绷带一格能放几个？" })
            Assert.Null(pack.Answer(q, true, true, true, false));
    }

    [Theory]
    [InlineData("manifest.json")]
    [InlineData("intents.json")]
    [InlineData("sources.json")]
    [InlineData(Guide)]
    [InlineData("items.json")]
    public void InvalidFilesCannotBeTreatedAsMissing(string name)
    {
        File.AppendAllText(Path.Combine(directory, name), "!");
        Assert.Null(ZeroPack.Load(directory));
    }

    [Fact]
    public void AnExistingDirectoryDoesNotCountAsAnAbsentCatalogue()
    {
        Directory.CreateDirectory(Path.Combine(directory, "items.json"));
        Assert.Null(ZeroPack.Load(directory));
    }
}
