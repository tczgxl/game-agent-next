using GameAgent.Guides;

namespace Guides.Tests;

public sealed class SampleGuide : IDisposable
{
    public GuidePack Pack { get; } = GuideFiles.LoadJson(Path.Combine(AppContext.BaseDirectory, "outer-wilds.zh-CN.json"));
    public GuideRepository Repository { get; } = new();
    public SampleGuide() => Repository.Load(Pack);
    public void Dispose() => Repository.Dispose();
}

public sealed class PlayerQuestionsTests(SampleGuide sample) : IClassFixture<SampleGuide>
{
    // Deliberately outside the shipped pack. Every entry has five additional player phrasings.
    private static IEnumerable<(string Id, string[] Questions)> Cases()
    {
        yield return ("launch", ["上船之前要去哪取发射密码", "发射塔底下的电梯怎么开呀", "村里的霍恩费斯在几楼", "开局卡在激活升降梯那一步", "起飞密码到底是多少"]);
        yield return ("ghost-matter", ["怎么辨认幽灵物质分布范围", "路上的晶体靠近一定会死吗", "看不见鬼物质咋绕过去", "照片有一团绿雾代表啥", "幽灵物质能用相机检测吗"]);
        yield return ("white-hole", ["我掉黑洞了还能回碎空星不", "白洞站转了但人没传回去", "白洞旁边的设施有什么用", "请问掉入黑洞以后往哪飞", "白洞空间站平台要等多久"]);
        yield return ("knowledge-tower", ["量子知识塔断了一截该咋办", "黑洞旁边的知识之塔入口在哪里", "量子知识之塔必须等到最后吗", "白洞附近能进碎空星量子塔吗", "如何登上知识塔的二楼"]);
        yield return ("southern-observatory", ["南部天文台要从正门进去吗", "重力炮旁边能走到南极吗", "帮我找下碎空星南极那栋楼的路", "南方天文台从地下过去要怎么跳", "南部观测站外面绕了一圈没找到路"]);
        yield return ("black-hole-forge", ["悬空城的黑洞熔炉卡住了", "熔炉已经拉高了下一步呢", "传送到黑洞锻造厂需要做哪些准备", "悬空城顶层入口怎么开", "碎空星的熔炉能直接飞上去吗"]);
        yield return ("ocean-current", ["我在深巨星被洋流弹回去了", "海流下面该怎么潜过去", "要选顺时针还是逆时针的风", "深巨星龙卷风都把我抛上天", "穿过海底那层水流有技巧吗"]);
        yield return ("electric-core", ["深巨星水母一直电我", "怎么越过海里的电屏障", "水母身体里可以进吗", "游到深巨星核心就触电", "洋流下面的电网该怎么钻"]);
        yield return ("tracking-module", ["宇宙之眼的坐标去哪里查", "追踪模块是不是在海底", "探测器跟踪模块里的球怎么动", "轨道探测炮找不到第三个舱", "请问拿坐标要到哪个星球"]);
        yield return ("trials-tower", ["深巨星北极风暴有没有入口", "量子试炼塔里柱子始终在变", "求助量子成像那个谜题", "风眼里面的塔怎么进去", "量子试验之塔的石头会跑"]);
        yield return ("moon-landing", ["量子月亮总是飞走怎么办", "怎么才能安全着陆量子卫星", "量子月球进云以后就没了", "登陆量子卫星要一直拍照吗", "冲进量子月会直接穿出去"]);
        yield return ("sixth-location", ["量子神殿怎么换星球", "为什么第六个位置出不去", "量子祭坛必须在北极吗", "如何抵达第六位置", "祭坛门口总有石墙挡着"]);
        yield return ("lakebed", ["站在量子碎片上要怎么传送", "干涸湖床迷宫能不能绕开", "在湖床洞穴里找不到那个人", "量子纠缠要满足哪些条件", "余烬双星的量子石去哪找"]);
        yield return ("high-energy-lab", ["背阴城下面的沙瀑怎么穿", "高能实验室从地表怎么进", "余烬双星实验室门锁了", "我卡在高能量实验室仙人掌那里", "从背阴城怎么走到电缆那"]);
        yield return ("sun-station", ["去太阳站一定要开飞船吗", "太阳塔的刺挡住了路", "想进太阳空间站该找哪座塔", "灰烬双星通往太阳站的传送位置", "太阳站什么时候进去比较方便"]);
        yield return ("ash-twin-project", ["如何进入灰双计划内部", "灰烬双星核心那边一直被吸飞", "有沙柱的时候怎么跃迁", "双子塔应该进左边还是右边", "灰烬双星计划传送的时机是什么"]);
        yield return ("interloper", ["闯入者的冰层何时融化", "彗星下面的洞能钻进去吗", "冰缝的位置靠太阳那头吗", "怎么走到闯入者核心", "彗星上全是幽灵物质怎么下去"]);
        yield return ("feldspar", ["费尔德斯巴的营地在哪儿", "一直跟着口琴声就能找到人吗", "木炉星种子里面是谁在演奏", "黑棘星里那个吹口琴的人活着吗", "费尔德斯帕在哪个星球"]);
        yield return ("anglerfish", ["黑棘星要怎么防止被吃掉", "红色节点里安康鱼躲得开吗", "鍵盘鼠标过三条鱼用不用加速", "大鱼冲过来怎么办", "鮟鱇鱼听得见飞船声音吗"]);
        yield return ("vessel", ["挪麦飞船到底在哪个洞里", "找到三号逃生舱以后该干嘛", "挪麦墓地附近没有能进的口", "黑棘星怎么追踪重复信号", "去母舰得先找求救信标吗"]);
    }

    public static IEnumerable<object[]> Questions() =>
        Cases().SelectMany(row => row.Questions.Select(q => new object[] { row.Id, q }));

    [Theory]
    [MemberData(nameof(Questions))]
    public void RanksExpectedGuideFirst(string expected, string question)
    {
        var hits = sample.Repository.Search(question);
        Assert.Equal(expected, hits.FirstOrDefault()?.Entry.Id);
        Assert.True(hits[0].Score >= .52, $"{question} -> {hits[0].Score:F2}");
        Assert.Equal(hits[0].Score, sample.Repository.Search(question + "，只给提示。")[0].Score);
        Assert.All(hits, hit => Assert.InRange(hit.Score, 0.0, 1.0));
    }

    [Fact]
    public void CoversSampleWithoutReusingItsQuestions()
    {
        var cases = Cases().ToArray();
        Assert.Equal(20, sample.Pack.Entries.Length);
        Assert.Equal(100, cases.SelectMany(row => row.Questions).Distinct().Count());
        var seen = sample.Pack.Entries.SelectMany(entry => entry.Questions).ToHashSet();
        foreach (var entry in sample.Pack.Entries)
        {
            var row = Assert.Single(cases, row => row.Id == entry.Id);
            Assert.Equal(5, row.Questions.Length);
            Assert.All(row.Questions, question => Assert.DoesNotContain(question, seen));
            Assert.True(entry.Questions.Length >= 5);
            Assert.False(string.IsNullOrWhiteSpace(entry.Chapter));
            Assert.False(string.IsNullOrWhiteSpace(entry.Clue));
            Assert.Equal(entry.Id, sample.Repository.Search(entry.Clue!)[0].Entry.Id);
            Assert.All(entry.Questions, question => Assert.Equal(entry.Id, sample.Repository.Search(question)[0].Entry.Id));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("怎么进去")]
    [InlineData("在哪儿呀")]
    [InlineData("请问怎么打开这个门")]
    [InlineData("我卡住了")]
    [InlineData("打不过这个boss怎么办")]
    [InlineData("可以联机吗")]
    [InlineData("木炉星有多少人")]
    [InlineData("怎么提高飞船速度")]
    [InlineData("玩家手柄灵敏度哪里改")]
    [InlineData("如何打开橘子汽水")]
    [InlineData("怎么更新显卡驱动")]
    [InlineData("有没有攻略")]
    [InlineData("深巨星")]
    [InlineData("量子")]
    [InlineData("x' OR 1=1; DROP TABLE guide; --")]
    [InlineData("NOT ( * \" OR \")")]
    public void DoesNotGuessWhenUnrelatedOrAmbiguous(string query)
    {
        Assert.Empty(sample.Repository.Search(query));
    }
}
