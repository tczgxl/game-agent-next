using System.Runtime.CompilerServices;
using GameAgent.Guides;
using GameAgent.Session;

namespace GameAgent.Session.Tests;

public sealed class ZeroPackTests
{
    // Tests also run with a customized --artifacts-path, so don't count parent directories of bin/.
    private static string PackDirectory([CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "../../packs/game-center/steam-1782120"));
    private static readonly ZeroPack Pack = ZeroPack.Load(PackDirectory()) ?? throw new InvalidDataException("零希沃特游戏包未通过验证。");
    private static string? Ask(string q) => Pack.Answer(q, true, true, true, false);

    [Fact]
    public void LegacyCardsAndAllAuthoredQuestionsRemainUsable()
    {
        var guide = GuideFiles.Read(Path.Combine(PackDirectory(), "ZERO-Sievert-新手攻略.gamepack"));
        Assert.Equal(15, Pack.CardCount);
        Assert.Equal(270, Pack.ItemCount);
        foreach (var card in guide.Entries)
        foreach (var question in card.Questions)
        {
            Assert.StartsWith(card.Answer, Ask(question));
            Assert.StartsWith(card.Hint, Pack.Answer(question, true, false, false, true));
        }
    }

    [Theory]
    [InlineData("刚到地堡，想接任务先找谁？", "酒保")]
    [InlineData("第一次想从地堡出发去森林，要和谁说话？他在哪？", "列车长")]
    [InlineData("我在地堡，自己的仓库和工作台在哪个方向？", "吧台向左")]
    [InlineData("我想一起查任务和地图，用哪个设备？默认按什么键打开这个设备？", "默认键 J")]
    [InlineData("我在森林捡完东西想回地堡，地图上撤离点长什么样，到了要干嘛？", "绿色圆圈")]
    [InlineData("我在森林捡到配件，能在野外直接改装武器吗？回去要用什么？", "野外不能")]
    [InlineData("绷带怎么快速放到指定的数字快捷栏？我用键鼠。", "数字键")]
    [InlineData("游戏里出血一定会自己停吗？哪里决定的？", "15 秒")]
    [InlineData("我阵亡了，已经计入任务的击杀还算不算？", "死亡时保留任务击杀")]
    [InlineData("新版刚建的新档，想睡觉要先造床吗？", "自带床")]
    [InlineData("我附近最近的撤离点在哪边", "不能确定")]
    [InlineData("新手怎么撤离，先给个提示", "别急着走")]
    [InlineData("第一次玩，开局先做啥？", "酒保")]
    [InlineData("军用绷带最多能叠几个？", "2 个")]
    [InlineData("绷带一格能放几个？", "4 个")]
    [InlineData("这绷带能卖吗", "没有本局任务")]
    [InlineData("查一下 EC-74U 的基础参数", "3.1 kg")]
    [InlineData("EC 74 用什么子弹？", "5.45x39mm")]
    [InlineData("EC 74 和 EC 74U 哪把好？", "轻 0.2 kg")]
    [InlineData("EC74 vs EC74U", "轻 0.2 kg")]
    [InlineData("VS-98", "基础弹匣")]
    [InlineData("EC 74 伤害多少", "基础伤害 17")]
    [InlineData("EC 74U 后坐力是多少", "后坐力 120")]
    [InlineData("EC 74 人体工学", "人体工学 35")]
    [InlineData("EC 74 射速", "未核实射速")]
    [InlineData("有哪些枪械", "72 条")]
    [InlineData("crackers", "饼干")]
    [InlineData("crackers_rotten", "饼干")]
    [InlineData("我打完了，请问撤离要怎么操作", "绿色圆圈")]
    [InlineData("我是萌新，应该去哪里拿任务", "酒保")]
    [InlineData("对比军用绷带和普通绷带", "4 个")]
    [InlineData("饼干值多少钱？", "多条")]
    [InlineData("BB 19 MOOSE", "多条")]
    public void LocalQuestions(string query, string expected) => Assert.Contains(expected, Ask(query));

    [Fact]
    public void WeaponTradeoffsMatchBothBaseRecordsInEitherOrder()
    {
        foreach (var q in new[] { "EC 74 和 EC 74U 哪把好", "EC 74U 和 EC 74 哪把好" })
        {
            var text = Ask(q);
            Assert.Contains("基础伤害 17，人体工学 35，后坐力 114", text);
            Assert.Contains("基础伤害 14，人体工学 31，后坐力 120", text);
            Assert.Contains("看重基础伤害选 EC 74。", text);
            Assert.Contains("想多留背包负重选 EC 74U。", text);
            Assert.Contains("EC 74U 轻 0.2 kg", text);
            Assert.Contains("配件可能改变", text);
        }
    }

    [Theory]
    [InlineData("画面中我的枪现在有几发？")]
    [InlineData("刚才我的绷带卖了多少钱")]
    [InlineData("我的背包里有几个绷带？")]
    [InlineData("把茶几挪到哪比较好")]
    [InlineData("我能种地吗？")]
    [InlineData("仓库升级需要什么？")]
    [InlineData("谁在攻击我")]
    [InlineData("我现在离哪个敌人最近")]
    [InlineData("太阳系怎么走")]
    [InlineData("这些任务能一起提交吗")]
    [InlineData("EC 74 还有几发子弹？")]
    public void UnsupportedQueriesFallThrough(string query) => Assert.Null(Ask(query));

    [Fact]
    public void SkillsAndSourcesAreIndependent()
    {
        Assert.Null(Pack.Answer("怎么撤离", false, true, true, false));
        Assert.Null(Pack.Answer("绷带能卖吗", true, true, false, false));
        Assert.Contains("允许出售", Pack.Answer("绷带能卖吗", false, false, true, false));
        Assert.Contains("4 个", Pack.Answer("绷带一格几个", false, true, false, false));
        Assert.Null(Pack.Answer("绷带一格多少个", true, false, true, false));
        Assert.Empty(Pack.Search("绷带", false, false));
        Assert.Empty(Pack.Search("EC74", true, false));
        Assert.Single(Pack.Search("EC74", false, true, 1));
        Assert.Contains("官方 1.5 更新", Ask("新档就有床睡吗"));
        Assert.Contains("游戏内说明", Ask("怎么出地堡"));
        Assert.DoesNotContain("默认键 J", Pack.Answer("如何撤离", true, true, false, true));
    }

    [Fact]
    public void MissingOrModifiedSidecarsFailClosed()
    {
        using var scratch = new Scratch();
        Assert.Null(ZeroPack.Load(scratch.Dir));
        foreach (string f in Directory.EnumerateFiles(PackDirectory()))
            File.Copy(f, Path.Combine(scratch.Dir, Path.GetFileName(f)));
        Assert.NotNull(ZeroPack.Load(scratch.Dir));
        foreach (var file in new[] { "manifest.json", "sources.json", "items.json", "intents.json", "ZERO-Sievert-新手攻略.gamepack" })
        {
            string path = Path.Combine(scratch.Dir, file);
            File.AppendAllText(path, "!");
            Assert.Null(ZeroPack.Load(scratch.Dir));
            File.Copy(Path.Combine(PackDirectory(), file), path, true);
        }
    }

    private sealed class Scratch : IDisposable
    {
        public string Dir { get; } = Directory.CreateTempSubdirectory("zero-pack-").FullName;
        public void Dispose() => Directory.Delete(Dir, recursive: true);
    }
}
