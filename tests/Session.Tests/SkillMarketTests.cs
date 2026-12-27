namespace GameAgent.Session.Tests;

public sealed class SkillMarketTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("xunji-skills-");
    private SkillMarket Open() => new(folder.FullName);

    [Fact]
    public void BrowsingAndPromptReadDoNotCreateOrInstallAnything()
    {
        var market = Open();
        Assert.Equal("duel", Assert.Single(market.Browse("A", "bOSs 战斗")).Skill.Id);
        Assert.NotEmpty(market.Browse("A"));
        Assert.Empty(market.Browse("A", view: SkillView.Library));
        Assert.Empty(market.Prompt("A", "谜题"));
        Assert.Empty(folder.GetFiles());
        Assert.Throws<ArgumentException>(() => market.Enable("clues", "A", true));
        Assert.Throws<ArgumentException>(() => market.Add("not-a-local-skill"));
    }

    [Fact]
    public void LibraryIsSharedButEachGameControlsItsOwnActivation()
    {
        var market = Open();
        market.Add("clues");
        market.Add("clues");
        market.Add("duel");
        Assert.Equal(2, market.Count);
        Assert.Empty(market.Summary("A"));
        market.Enable("clues", "A", true);
        market.Enable("clues", "a", true);
        market.Enable("clues", "B", true);
        market.Enable("duel", "A", true);
        Assert.Equal(2, market.Games.Length);
        Assert.Contains("无剧透", market.Prompt("a", "怎么开门"));
        Assert.DoesNotContain("首领", market.Prompt("A", "怎么开门"));
        Assert.Contains("首领", market.Prompt("A", "Boss"));
        Assert.DoesNotContain("首领", market.Prompt("B", "Boss"));
        Assert.Empty(market.Prompt("通用问答", "Boss"));
        Assert.Empty(market.Prompt("A", ""));
        var again = Open();
        Assert.Equal(2, again.Browse("A", view: SkillView.Enabled).Count);
        again.Enable("clues", "A", false);
        Assert.Empty(again.Prompt("A", "怎么开门"));
        Assert.Contains("无剧透", again.Summary("B"));
        again.Remove("clues");
        Assert.Empty(Open().Summary("B"));
        Assert.Equal("duel", Assert.Single(Open().Browse("A", view: SkillView.Library)).Skill.Id);
        again.Add("clues");
        Assert.Empty(again.Summary("B"));
    }

    [Fact]
    public void LocalReviewChangesOrderButNeverEntersPrompt()
    {
        var market = Open();
        market.Add("map");
        market.Add("race");
        market.Enable("race", "MyPrivateGame", true);
        market.Review("map", 3, "方向有用");
        market.Review("race", 4, "后半段很好");
        market.Review("race", 5, "本地私有短评");
        var first = Open().Browse("B", order: SkillOrder.Rating).First();
        Assert.Equal("race", first.Skill.Id);
        Assert.Equal("本地私有短评", first.Review);
        Assert.Equal(5, first.Stars);
        var prompt = market.Prompt("MyPrivateGame", "赛道 用户原始输入");
        Assert.Contains("赛道教练", prompt);
        Assert.DoesNotContain("本地私有短评", prompt);
        Assert.DoesNotContain("用户原始输入", prompt);
        Assert.DoesNotContain("MyPrivateGame", prompt);
        market.Review("race", 0, "");
        Assert.Equal("map", Open().Browse("A", order: SkillOrder.Rating).First().Skill.Id);
        Assert.Equal("race", market.Browse("A", order: SkillOrder.Recent).First().Skill.Id);
        Assert.Equal(0, market.Browse("B", "赛道").Single().Stars);
        Assert.Empty(market.Browse("B", "赛道").Single().Review);
    }

    [Fact]
    public void EveryBuiltInSkillRespondsToItsOwnSample()
    {
        var market = new SkillMarket(null);
        foreach (var item in market.Browse("A"))
        {
            market.Add(item.Skill.Id);
            market.Enable(item.Skill.Id, "A", true);
            Assert.Contains(item.Skill.Name, market.Prompt("A", item.Skill.Example));
            market.Remove(item.Skill.Id);
        }
        Assert.Empty(market.Games);
        Assert.Empty(new SkillMarket(null).Summary("A"));
    }

    [Fact]
    public void InvalidOperationsDoNotReplaceTheSavedState()
    {
        var market = Open();
        market.Add("clues");
        Assert.Throws<ArgumentException>(() => market.Enable("clues", "未识别窗口", true));
        Assert.Throws<ArgumentException>(() => market.Enable("clues", "\u0001", true));
        Assert.Throws<ArgumentException>(() => market.Review("clues", 6, "x"));
        Assert.Throws<ArgumentException>(() => market.Review("clues", 0, "x"));
        Assert.Throws<ArgumentException>(() => market.Review("clues", 4, new string('x', 241)));
        Assert.Equal(1, Open().Count);
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("""{"Version":1,"Revision":"2fd54ec7-5248-4857-98b6-b570ea8fdc6d","Library":["clues"],"Reviews":[],"Enabled":[{"Id":"clues","Game":"A","Prompt":"untrusted"}]}""")]
    [InlineData("""{"Version":1,"Revision":"2fd54ec7-5248-4857-98b6-b570ea8fdc6d","Library":[],"Reviews":[],"Enabled":[{"Id":"clues","Game":"A"}]}""")]
    public void InvalidFilesArePreservedAndIgnored(string bad)
    {
        string path = Path.Combine(folder.FullName, "skill-market.json");
        File.WriteAllText(path, bad);
        var market = Open();
        Assert.False(market.Readable);
        Assert.Empty(market.Prompt("A", "怎么开门"));
        Assert.Throws<IOException>(() => market.Add("clues"));
        Assert.Equal(bad, File.ReadAllText(path));
    }

    [Fact]
    public void AStaleWindowCannotUndoAnotherWindowSettings()
    {
        var first = Open();
        var second = Open();
        first.Add("map");
        Assert.Throws<InvalidOperationException>(() => second.Add("race"));
        Assert.Equal(1, second.Count);
        second.Add("race");
        Assert.Equal(2, Open().Count);
    }

    public void Dispose() => folder.Delete(recursive: true);
}
