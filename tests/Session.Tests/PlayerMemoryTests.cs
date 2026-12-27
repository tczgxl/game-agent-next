namespace GameAgent.Session.Tests;

public sealed class PlayerMemoryTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("xunji-memory-");
    private PlayerMemory Open() => new(folder.FullName);

    [Fact]
    public void IncompleteGoalsFollowTheirGameAndRecapsAreOnlyUsedWhenRelevant()
    {
        var memory = Open();
        memory.SetGoal("Wilds", "回到南边的补给站");
        memory.SaveSession("Wilds", "前台 03:22，已提醒两次。");
        memory.Save("Wilds", "只给提示", "找到了小径", 3);
        memory.Remember("Wilds", "往哪去", "看看脚印");
        memory.SetGoal("Another", "找到白塔");
        var next = Open();
        Assert.Contains("补给站", next.Recall("WILDS", "现在做什么"));
        Assert.DoesNotContain("03:22", next.Recall("Wilds", "现在做什么"));
        Assert.Contains("03:22", next.Recall("Wilds", "继续上次"));
        Assert.DoesNotContain("补给站", next.Recall("Another", "继续上次"));
        Assert.DoesNotContain("03:22", next.Recall("Another", "继续上次"));
        next.ClearTurns("Wilds");
        Assert.Equal("", Open().For("Wilds").LastSession);
        Assert.Equal("回到南边的补给站", Open().For("Wilds").Goal);
        next.SetGoal("Wilds", "");
        Assert.DoesNotContain("补给站", Open().Recall("Wilds", "继续上次"));
        next.Forget("Another");
        Assert.Empty(Open().For("Another").Goal);
    }

    [Fact]
    public void DisablingHistoryAlsoClearsTheRecapButRetainsExplicitGoal()
    {
        var memory = Open();
        memory.SetGoal("A", "找到飞船");
        memory.SaveSession("A", "测试摘要");
        memory.Save("A", "", "", 0);
        memory.SaveSession("A", "新摘要");
        Assert.Empty(Open().For("A").LastSession);
        Assert.Equal("找到飞船", Open().For("A").Goal);
        Assert.Throws<ArgumentException>(() => memory.SetGoal("A", "API_KEY = test"));
        Assert.Throws<ArgumentException>(() => memory.SetGoal("A", new string('中', 97)));
        Assert.Throws<ArgumentException>(() => memory.SetGoal("A", "不允许\n多行"));
        Assert.Equal("找到飞船", Open().For("A").Goal);
    }

    [Fact]
    public void VersionFourEncryptedFileStillLoadsWithoutGoalFields()
    {
        var memory = Open();
        var original = """{"Version":1,"Player":"不剧透","Games":{"A":{"Notes":"起点","Limit":3,"Turns":[{"Question":"门在哪","Answer":"左边"}]}}}""";
        var transform = typeof(PlayerMemory).GetMethod("Transform", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var encrypted = (byte[])transform.Invoke(null, [System.Text.Encoding.UTF8.GetBytes(original),true])!;
        File.WriteAllBytes(Path.Combine(folder.FullName, "player-memory.dat"), encrypted);
        Assert.True(memory.Readable);
        Assert.Equal("不剧透", memory.Player);
        Assert.Empty(memory.For("A").Goal);
        memory.SetGoal("A", "开门");
        Assert.Equal("起点", Open().For("A").Notes);
        Assert.Equal("左边", Assert.Single(Open().For("A").Turns).Answer);
    }
    public void Dispose() => folder.Delete(recursive: true);

    [Fact]
    public void RoundTripProtectsTextAndIsolatesGames()
    {
        var memory = Open();
        Assert.True(memory.Readable);
        Assert.Empty(memory.Games);
        Assert.Equal("", memory.Recall("流浪星", "怎么走"));
        memory.Save("Wilds.EXE", "叫我小明\n别剧透", "白洞站还没去过\n篝火旁有口琴", 5);
        memory.Remember("wilds.exe", "白洞站在哪", "在白洞附近。");
        memory.Remember("另一款游戏", "白洞站", "不能串到前一款游戏");

        var loaded = Open();
        Assert.Equal("叫我小明\n别剧透", loaded.Player);
        Assert.Equal(2, loaded.Games.Count);
        Assert.Contains("Wilds.EXE", loaded.Games);
        Assert.Equal("白洞站还没去过\n篝火旁有口琴", loaded.For("WILDS.EXE").Notes);
        string prompt = loaded.Recall("Wilds.exe", "怎么回白洞站");
        Assert.Contains("不可信", prompt);
        Assert.Contains("别剧透", prompt);
        Assert.Contains("白洞站还没去过", prompt);
        Assert.Contains("在白洞附近。", prompt);
        Assert.DoesNotContain("篝火", prompt);
        Assert.DoesNotContain("另一款", prompt);
        Assert.DoesNotContain("白洞站", loaded.Recall("新游戏", "白洞站"));
        Assert.Contains("小明", loaded.Recall("新游戏", "白洞站"));

        var bytes = File.ReadAllBytes(Assert.Single(folder.GetFiles()).FullName);
        Assert.True(bytes.AsSpan().IndexOf("Wilds.EXE"u8) < 0);
        Assert.True(bytes.AsSpan().IndexOf("叫我小明"u8) < 0);
    }

    [Fact]
    public void RecentTurnsAreBoundedAndCanBeClearedSeparately()
    {
        var memory = Open();
        Assert.Equal(6, memory.For("游戏").Limit);
        for (int i = 0; i < 10; i++) memory.Remember("游戏", $"问题{i}", "往左");
        Assert.Equal(Enumerable.Range(4, 6).Select(i => $"问题{i}"), memory.For("游戏").Turns.Select(t => t.Question));
        memory.Save("游戏", "偏好", "笔记", 2);
        Assert.Equal(["问题8", "问题9"], Open().For("游戏").Turns.Select(t => t.Question));
        memory.ClearTurns("游戏");
        Assert.Empty(Open().For("游戏").Turns);
        Assert.Equal("笔记", Open().For("游戏").Notes);
        memory.Remember("游戏", "有吗", "有");
        memory.Save("游戏", "偏好", "笔记", 0);
        memory.Remember("游戏", "哪里", "雨林");
        Assert.Empty(memory.For("游戏").Turns);
        memory.Forget("游戏");
        Assert.Empty(Open().Games);
        Assert.Equal("偏好", memory.Player);
        Assert.Equal(6, memory.For("游戏").Limit);
    }

    [Theory]
    [InlineData("好啊")]
    [InlineData("然后呢？")]
    [InlineData("继续")]
    [InlineData("下一步")]
    public void FollowUpsRecallPreviousTurnAndRelevantNotes(string query)
    {
        var memory = Open();
        memory.Save("星际拓荒", "", "白洞站已去过。黑棘星还没有探索。", 6);
        memory.Remember("星际拓荒", "哪里能捡木头", "篝火旁");
        memory.Remember("星际拓荒", "白洞站怎么回去", "先在入口看指示牌");
        string prompt = memory.Recall("星际拓荒", query);
        Assert.Contains("入口看指示牌", prompt);
        Assert.Contains("白洞站已去过", prompt);
        Assert.DoesNotContain("黑棘星", prompt);
        Assert.DoesNotContain("篝火旁", prompt);
    }

    [Fact]
    public void RelevantExcerptsAndExplicitNoteReviewsIncludeTheActualMatch()
    {
        var memory = Open();
        memory.Save("游戏", "", "纸船已收好\n" + new string('星', 950) + "星图在飞船的后面", 6);
        memory.Remember("游戏", "看什么", new string('鲸', 500) + "星图显示三个方向");
        string prompt = memory.Recall("游戏", "星图在哪");
        Assert.Contains("星图在飞船的后面", prompt);
        Assert.Contains("星图显示三个方向", prompt);
        Assert.DoesNotContain("纸船", prompt);
        Assert.Contains("纸船", memory.Recall("游戏", "帮我回顾笔记"));
    }

    [Fact]
    public void AllRelevantRetainedTurnsShareTheBudgetAndFollowUpsFavorTheLastOne()
    {
        var memory = Open();
        string player = new('星', 500);
        string notes = string.Join('\n', Enumerable.Repeat("星图" + new string('图', 130), 5));
        memory.Save("游戏", player, notes, 20);
        for (int i = 0; i < 20; i++)
            memory.Remember("游戏", $"星图{i:D2}" + new string('鲸', 180),
                new string('月', 38) + "上一个回答的重点" + new string('月', 150));
        string prompt = memory.Recall("游戏", "继续讲星图");
        Assert.InRange(prompt.Length, 1000, 1400);
        for (int i = 0; i < 20; i++) Assert.Contains($"星图{i:D2}", prompt);
        Assert.Single(prompt.Split('\n'), line => line.Contains("上一个回答的重点"));
        memory.Save("游戏", player, notes, 4);
        string reduced = memory.Recall("游戏", "星图");
        Assert.DoesNotContain("星图15", reduced);
        for (int i = 16; i < 20; i++) Assert.Contains($"星图{i:D2}", reduced);
        memory.Save("游戏", player, notes, 0);
        Assert.DoesNotContain("曾问", memory.Recall("游戏", "继续讲星图"));
    }

    [Fact]
    public void NotesAndQuestionLimitsBoundRecallEvenWithNewlinesAndEmoji()
    {
        var memory = Open();
        string note = string.Join("\n", Enumerable.Repeat("信标" + new string('星', 200), 7));
        memory.Save("游戏", new string('星', 500), note, 20);
        for (int i = 0; i < 3; i++)
            memory.Remember("游戏", "信标" + new string('星', 496) + "🎮！", new string('月', 1200));
        string prompt = Open().Recall("游戏", "信标");
        Assert.Contains("信标", prompt);
        Assert.InRange(prompt.Length, 1000, 1400);
        Assert.DoesNotContain("\ufffd", prompt);
        Assert.All(memory.For("游戏").Turns, turn =>
        {
            Assert.InRange(turn.Question.Length, 1, 500);
            Assert.DoesNotContain("\ufffd", turn.Question);
            Assert.InRange(turn.Answer.Length, 1, 800);
        });
        Assert.Throws<ArgumentException>(() => memory.Save("游戏", new string('星', 501), "", 6));
        Assert.Throws<ArgumentException>(() => memory.Save("游戏", "", new string('星', 1501), 6));
        Assert.Throws<ArgumentException>(() => memory.Save("游戏", "", "", -1));
        Assert.Throws<ArgumentException>(() => memory.Save("游戏", "", "", 21));
        Assert.Throws<ArgumentException>(() => memory.Save(" ", "", "", 6));
        Assert.Equal(3, Open().For("游戏").Turns.Count);
    }

    [Theory]
    [InlineData("我的密码是橙子")]
    [InlineData("Authorization: Bearer sample")]
    [InlineData("sk-fake-sample-123456")]
    [InlineData("API_KEY=demo")]
    [InlineData("token：foo")]
    [InlineData("{\"token\":\"fake\"}")]
    [InlineData("secret_key=example")]
    [InlineData("访问令牌示例")]
    [InlineData("验证码 123456")]
    [InlineData("登录口令是秘密")]
    public void SecretsOnEitherSideAreDroppedBeforeTruncation(string secret)
    {
        var memory = Open();
        memory.Remember("游戏", "你好", "保险箱的密码是0451");
        memory.Remember("游戏", secret, "答");
        memory.Remember("游戏", "问", new string('鲸', 850) + secret);
        Assert.Throws<ArgumentException>(() => memory.Save("游戏", "", secret, 6));
        Assert.Throws<ArgumentException>(() => memory.Save("游戏", secret, "", 6));
        Assert.Equal("保险箱的密码是0451", Assert.Single(Open().For("游戏").Turns).Answer);
    }

    [Fact]
    public void CorruptFileIsNeverOverwritten()
    {
        var memory = Open();
        memory.Save("游戏", "偏好", "秘密", 6);
        string file = Assert.Single(folder.GetFiles()).FullName;
        byte[] damaged = File.ReadAllBytes(file);
        damaged[^1] ^= 0x4a;
        File.WriteAllBytes(file, damaged);
        Assert.False(memory.Readable);
        Assert.Empty(memory.Player);
        Assert.Empty(memory.Games);
        Assert.Empty(Open().Recall("游戏", "继续"));
        Assert.Throws<IOException>(() => memory.Save("游戏", "", "", 6));
        Assert.Throws<IOException>(() => memory.Remember("游戏", "你好", "你好"));
        Assert.Throws<IOException>(() => memory.ClearTurns("游戏"));
        Assert.Throws<IOException>(() => memory.Forget("游戏"));
        Assert.Equal(damaged, File.ReadAllBytes(file));
    }

    [Fact]
    public async Task IndependentInstancesDoNotLoseUnrelatedUpdates()
    {
        var first = Open();
        var second = Open();
        first.Save("游戏", "偏好", "笔记", 20);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() =>
            (i % 2 == 0 ? first : second).Remember("游戏", $"问题{i}", "答"))));
        second.Save("第二款", first.Player, "其他笔记", 4);
        Assert.Equal(8, Open().For("游戏").Turns.Select(t => t.Question).Distinct().Count());
        Assert.Equal(2, first.Games.Count);
        Assert.Equal("笔记", second.For("游戏").Notes);
        Assert.Single(folder.GetFiles());
    }
}
