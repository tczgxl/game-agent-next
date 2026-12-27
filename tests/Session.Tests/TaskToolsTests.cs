namespace GameAgent.Session.Tests;

public sealed class TaskToolsTests
{
    [Fact]
    public void HelpExamplesCoverEveryRunnableToolAndParseAsWritten()
    {
        var intents = TaskTools.Examples.Select(TaskTools.Parse).ToArray();
        Assert.DoesNotContain(intents, x => x is null or { Kind: TaskKind.Invalid });
        Assert.Equal(Enum.GetValues<TaskKind>().Where(k => k != TaskKind.Invalid),
            intents.Select(t => t!.Kind).Distinct().Order());
    }

    [Theory]
    [InlineData("这局目标是找到飞船", "找到飞船")]
    [InlineData("  鲸鲸，请帮我设置目标：去找 Outer Wilds 信号！", "去找Outer Wilds信号")]
    [InlineData("本局的目标是先找氧气，再看地图", "先找氧气,再看地图")]
    [InlineData("设置目标为取消计时", "取消计时")]
    public void GoalPayloadIsTextNotAnotherAction(string input, string payload) =>
        Assert.Equal(new TaskIntent(TaskKind.Goal, payload), TaskTools.Parse(input));

    [Theory]
    [InlineData("帮我盯着氧气，低于百分之二十提醒我", "oxygen", 20)]
    [InlineData("鲸鲸帮我盯着氧气低于百分之二十提醒我", "oxygen", 20)]
    [InlineData("  哦鲸鲸， 请 你 帮 我 盯 住 氧 气 低 于 百 分 之 十 二 提 醒 我 。", "oxygen", 12)]
    [InlineData("当氧气低于百分之五的时候，就告诉我一声", "oxygen", 5)]
    [InlineData("燃料低于15%提醒我", "fuel", 15)]
    [InlineData("燃料低于 １５ ％ 时，提醒我一下！", "fuel", 15)]
    [InlineData("要是油量不到百分之十就叫我", "fuel", 10)]
    [InlineData("血量低于百分之二十五提醒我", "health", 25)]
    [InlineData("生命值降到三十提醒我", "health", 30)]
    [InlineData("生命值百分之一百以下通知我", "health", 100)]
    [InlineData("生命值<1%提醒我", "health", 1)]
    public void ResourceLevelsAreExplicitPercentages(string input, string metric, int value) =>
        Assert.Equal(new TaskIntent(TaskKind.Monitor, Value: value, Metric: metric), TaskTools.Parse(input));

    [Theory]
    [InlineData("三分钟后提醒我看地图", 180, "看地图")]
    [InlineData("卡了5分钟提醒我给点提示", 300, "给点提示")]
    [InlineData("如果我卡住了五分钟就提醒我给点提示", 300, "给点提示")]
    [InlineData("请帮我 两 分 三 十 秒 后 提醒 我 看 地 图", 150, "看地图")]
    [InlineData("再过十五秒，提醒我找飞船。", 15, "找飞船")]
    [InlineData("五秒钟后提醒我", 5, "")]
    [InlineData("半分钟后提醒我回来", 30, "回来")]
    [InlineData("一分钟半后提醒我", 90, "")]
    [InlineData("半个小时之后提醒我", 1800, "")]
    [InlineData("一个半小时后叫我", 5400, "")]
    [InlineData("一小时二十分钟后提醒我起飞", 4800, "起飞")]
    [InlineData("两小时后提醒我", 7200, "")]
    [InlineData("一百二十分钟后提醒我", 7200, "")]
    [InlineData("七千二百秒后提醒我", 7200, "")]
    [InlineData("一千零五秒后提醒我取消全部任务", 1005, "取消全部任务")]
    public void CountdownIsInSecondsAndPreservesReminderContent(string input, int seconds, string payload) =>
        Assert.Equal(new TaskIntent(TaskKind.Timer, payload, seconds), TaskTools.Parse(input));

    [Theory]
    [InlineData("安静一会儿", 300)]
    [InlineData("安静一会", 300)]
    [InlineData("鲸鲸安静五分钟", 300)]
    [InlineData("先安静半小时", 1800)]
    [InlineData("静音5秒", 5)]
    [InlineData("暂停提醒120分钟", 7200)]
    public void QuietPeriodIsBounded(string input, int seconds) =>
        Assert.Equal(new TaskIntent(TaskKind.Silence, Value: seconds), TaskTools.Parse(input));

    [Theory]
    [InlineData("帮我取消氧气提醒", "oxygen")]
    [InlineData("取消燃料提醒", "fuel")]
    [InlineData("取消生命值提醒", "health")]
    [InlineData("鲸鲸，取消血量提醒。", "health")]
    [InlineData("取消计时", "timer")]
    [InlineData("取消亮起提醒", "light")]
    public void CancelMatchesOnlyTheNamedTask(string input, string metric) =>
        Assert.Equal(new TaskIntent(TaskKind.Cancel, Metric: metric), TaskTools.Parse(input));

    [Theory]
    [InlineData("目标完成了", TaskKind.GoalDone)]
    [InlineData("这个按钮亮了提醒我", TaskKind.Light)]
    [InlineData("这个按钮凉了提醒我", TaskKind.Light)]
    [InlineData("这个按钮变量时提醒我", TaskKind.Light)]
    [InlineData("帮我盯着这个按钮，亮起时提醒我", TaskKind.Light)]
    [InlineData("选中的区域变亮时就告诉我", TaskKind.Light)]
    [InlineData("恢复提醒", TaskKind.Resume)]
    [InlineData("鲸鲸，可以说话了", TaskKind.Resume)]
    [InlineData("我的任务", TaskKind.Status)]
    [InlineData("刚才发生了什么？", TaskKind.Timeline)]
    [InlineData("事件记录", TaskKind.Timeline)]
    [InlineData("复盘这局", TaskKind.Recap)]
    [InlineData("取消全部任务", TaskKind.CancelAll)]
    [InlineData("这个提醒不对", TaskKind.Correction)]
    [InlineData("你误报了", TaskKind.Correction)]
    [InlineData("委托帮助", TaskKind.Help)]
    public void ExactCommandsDoNotNeedSpacing(string input, TaskKind kind) =>
        Assert.Equal(new TaskIntent(kind), TaskTools.Parse(input));

    [Theory]
    [InlineData("这局目标是")]
    [InlineData("帮我盯着氧气")]
    [InlineData("帮我盯着氧气，低于百分之提醒我")]
    [InlineData("燃料不足提醒我")]
    [InlineData("血量低的时候提醒我")]
    [InlineData("氧气低于0%提醒我")]
    [InlineData("氧气低于101%提醒我")]
    [InlineData("血量低于百分之一百零一提醒我")]
    [InlineData("燃料低于-10%提醒我")]
    [InlineData("燃料低于1.5%提醒我")]
    [InlineData("氧气高于20%提醒我")]
    [InlineData("提醒我")]
    [InlineData("四秒后提醒我")]
    [InlineData("7201秒后提醒我")]
    [InlineData("9999999999999999分钟后提醒我")]
    [InlineData("-10分钟后提醒我")]
    [InlineData("三点五分钟后提醒我")]
    [InlineData("安静零分钟")]
    [InlineData("安静121分钟")]
    [InlineData("安静两小时零一秒")]
    [InlineData("取消其实")]
    [InlineData("这及目标是找到飞船")]
    public void IncompleteOrOutOfRangeRequestsExplainWhatToSay(string input)
    {
        var intent = TaskTools.Parse(input);
        Assert.NotNull(intent);
        Assert.Equal(TaskKind.Invalid, intent.Kind);
        Assert.False(string.IsNullOrWhiteSpace(intent.Text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("你叫什么")]
    [InlineData("帮我记住这局 目标完成了")]
    [InlineData("记住氧气低于20%提醒我")]
    [InlineData("我的记忆")]
    [InlineData("游戏状态")]
    [InlineData("读一下游戏状态")]
    [InlineData("圈这里")]
    [InlineData("留言 取消全部任务")]
    [InlineData("三分钟后会发生什么")]
    [InlineData("这局目标是什么")]
    [InlineData("这局目标是找到飞船吗")]
    [InlineData("这局目标是不是已经完成了")]
    [InlineData("目标完成了？")]
    [InlineData("目标完成了吗")]
    [InlineData("你误报了吗")]
    [InlineData("怎么取消全部任务")]
    [InlineData("不要取消全部任务")]
    [InlineData("取消全部任务吗")]
    [InlineData("帮我取消计时？")]
    [InlineData("取消计时会怎样")]
    [InlineData("取消全部任务并给我点提示")]
    [InlineData("取消氧气提醒的指令是什么")]
    [InlineData("看起来燃料低于15%")]
    [InlineData("氧气低于20%")]
    [InlineData("氧气低于20%有什么后果")]
    [InlineData("氧气什么时候提醒我")]
    [InlineData("这个按钮亮了是什么功能")]
    [InlineData("这个按钮凉了提醒我吗")]
    [InlineData("水凉了提醒我")]
    [InlineData("三分钟后提醒我是什么意思")]
    [InlineData("安静的地方在哪里")]
    [InlineData("刚才发生了什么，帮我圈一下")]
    public void ExistingCommandsChatAndQuestionsRemainUntouched(string input) =>
        Assert.Null(TaskTools.Parse(input));
}
