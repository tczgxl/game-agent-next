using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace GameAgent.Session;

public enum TaskKind
{
    Goal, GoalDone, Monitor, Light, Timer, Silence, Resume, Status, Timeline,
    Cancel, CancelAll, Recap, Correction, Help, Invalid
}

public sealed record TaskIntent(TaskKind Kind, string Text = "", int Value = 0, string Metric = "");

/// <summary>Local, single-utterance commands. Free text in a goal or reminder is never executed.</summary>
public static class TaskTools
{
    public static IReadOnlyList<string> Examples { get; } =
    [
        "设置目标为完成支线任务", "目标完成了", "这个按钮亮起时提醒我",
        "三分钟后提醒我看地图", "卡了5分钟提醒我给点提示", "安静五分钟", "可以说话了",
        "我的任务", "刚才发生了什么", "复盘这局", "这个提醒不对",
        "取消计时器", "取消亮起提醒", "取消全部任务", "委托帮助",
        "生命值低于30%提醒我", "取消生命值提醒"
    ];

    private const string Resources = "氧气量?|燃料量?|油量|血量|生命值?|血条";
    private const string Number = "[0-9零〇一二两三四五六七八九十百千]+";
    private const string TimeText = @"[0-9零〇一二两三四五六七八九十百千半个小时钟头分秒刻点.+-]+";
    private const string TimeHelp = "时间请设在 5 秒到 2 小时之间，比如「三分钟后提醒我看地图」。";
    private const string LimitHelp = "请说出低于百分之多少时提醒你，范围是 1 到 100。比如「生命值低于20%提醒我」。";

    public static TaskIntent? Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 256 || text.AsSpan().IndexOfAny('\r', '\n') >= 0)
            return null;
        string q;
        try { q = text.Normalize(NormalizationForm.FormKC).Trim(); }
        catch (ArgumentException) { return null; }
        // Speech recognizers may insert spaces between Han characters and numbers. Keep Latin word breaks.
        q = Regex.Replace(q, @"(?<=[\u3400-\u9fff0-9,:])\s+|\s+(?=[\u3400-\u9fff0-9,%:])", "");
        q = Regex.Replace(q, @"^(?:哦?鲸鲸|大肥鱼)?[,、: ]*(?:(?:请|麻烦)你?[,、: ]*)?(?:帮我|替我)?[,、: ]*", "");
        q = q.TrimEnd('。', '!', '.', ' ');
        string read = q.TrimEnd('?', '。', '!', ' ');
        TaskIntent? view = read switch
        {
            "我的任务" or "我的委托" or "查看任务" or "查看委托" or "任务列表" or "委托列表" => new(TaskKind.Status),
            "刚才发生了什么" or "刚才发生了什么事" or "事件记录" or "查看事件记录" => new(TaskKind.Timeline),
            "复盘这局" or "复盘本局" or "这局复盘" or "本局复盘" => new(TaskKind.Recap),
            "委托帮助" or "任务帮助" or "怎么委托" => new(TaskKind.Help),
            _ => null
        };
        if (view != null) return view;
        if (q.Contains('?') || Regex.IsMatch(q, @"(?:吗|么|呢|嘛|是不是|对不对|好不好|行不行|可不可以)$"))
            return null;

        // Destructive operations must match a whole command, never a substring of chat or a question.
        switch (q)
        {
            case "取消其实":
                return Invalid("没有取消任何委托。要取消计时，请说「取消倒计时」。");
            case "这个按钮凉了提醒我" or "按钮凉了提醒我" or "这个按钮变量时提醒我":
                return new(TaskKind.Light);
            case "目标完成了" or "本局目标完成了" or "这局目标完成了" or "目标已完成" or "完成了目标":
                return new(TaskKind.GoalDone);
            case "取消全部任务" or "取消所有任务" or "取消全部委托" or "取消所有委托":
                return new(TaskKind.CancelAll);
            case "取消计时" or "取消计时器" or "取消计时提醒" or "取消倒计时":
                return new(TaskKind.Cancel, Metric: "timer");
            case "取消亮起提醒" or "取消按钮提醒" or "取消按钮亮起提醒":
                return new(TaskKind.Cancel, Metric: "light");
            case "这个提醒不对" or "刚才的提醒不对" or "上个提醒不对" or "你误报了" or "误报了":
                return new(TaskKind.Correction);
            case "恢复提醒" or "可以说话了" or "恢复说话" or "结束静音":
                return new(TaskKind.Resume);
            case "安静一会" or "安静一会儿" or "安静一下" or "先安静一会" or "先安静一会儿":
                return new(TaskKind.Silence, Value: 300);
            case "提醒我" or "设置计时器" or "设置计时":
                return Invalid(TimeHelp);
        }
        var cancel = Regex.Match(q, $@"^取消({Resources})提醒$");
        if (cancel.Success) return new(TaskKind.Cancel, Metric: Metric(cancel.Groups[1].Value));

        if (q.StartsWith("这及目标是")) return Invalid("没有改动目标。请说「设置目标为完成支线任务」这样的句子。");
        var goal = Regex.Match(q, @"^(?:(?:这局|本局)的?目标(?:是|为|设为|定为|:)|(?:设置|设定)(?:这局|本局)?目标(?:为|是)?|把(?:这局|本局)?目标设为)(.*)$");
        if (goal.Success)
        {
            string body = Payload(goal.Groups[1].Value);
            if (Regex.IsMatch(body, @"^(?:什么|啥|哪个|哪里|怎么|如何|否|不是|不是说|为什么|几时|几点)")) return null;
            return body.Length == 0 ? Invalid("告诉我这局的目标，比如「这局目标是完成支线任务」。") : new(TaskKind.Goal, body);
        }

        if (Regex.IsMatch(q, @"^(?:盯着|盯住|看着)?(?:这个|那个|当前|选中的|框选的)?(?:按钮|按键|目标|区域|这里|它),?(?:变亮|亮起|亮起来|亮)了?(?:时|的时候)?,?就?(?:提醒我|告诉我|通知我)(?:一下|一声)?$"))
            return new(TaskKind.Light);

        var monitor = ParseMonitor(q);
        if (monitor != null) return monitor;
        var silence = Regex.Match(q, $@"^(?:先)?(?:安静|静音|暂停提醒)({TimeText})$");
        if (silence.Success) return Timed(TaskKind.Silence, silence.Groups[1].Value);

        var timer = Regex.Match(q, $@"^(?:(?:如果|要是)?我?卡(?:住)?了?|再过|过|等)?({TimeText})(?:以后|之后|后|时)?[,]?(?:就|记得|请)?(?:提醒我|叫我|通知我|喊我)(.*)$");
        if (timer.Success)
        {
            string body = Payload(timer.Groups[2].Value);
            if (Regex.IsMatch(body, @"^(?:是指|是什么|是什么意思|什么意思|会不会|会怎样|会怎么样|怎么设置)")) return null;
            return Timed(TaskKind.Timer, timer.Groups[1].Value, body);
        }
        return null;
    }

    private static string Payload(string text) => text.TrimStart(' ', ',', ':', '、').Trim();
    private static TaskIntent Invalid(string message) => new(TaskKind.Invalid, message);

    private static string Metric(string resource) => resource switch
    {
        "氧气" or "氧气量" => "oxygen",
        "燃料" or "燃料量" or "油量" => "fuel",
        _ => "health"
    };

    private static TaskIntent? ParseMonitor(string q)
    {
        var match = Regex.Match(q,
            $@"^(?:当|如果|要是)?(?<watch>盯着|盯住|留意|监控|监测|看着|看住)?(?:我的)?(?<resource>{Resources}),?" +
            @"(?<op>低于|不到|不足|少于|降到|跌到|掉到|只剩|太低|过低|低|不够|高于|超过|<|>)?" +
            @"(?<prefix>百分之)?(?<amount>[0-9零〇一二两三四五六七八九十百千点.+-]*)%?(?<below>以下)?" +
            @"(?:时|的时候|了)?,?(?:就|请)?(?<notify>提醒我|告诉我|通知我|叫我)?(?:一下|一声)?$");
        if (!match.Success || !match.Groups["watch"].Success && !match.Groups["notify"].Success) return null;
        var op = match.Groups["op"].Value;
        if (op is "高于" or "超过" or ">" || op == "" && !match.Groups["below"].Success)
            return Invalid(LimitHelp);
        int percent = Count(match.Groups["amount"].Value);
        return percent is >= 1 and <= 100
            ? new(TaskKind.Monitor, Value: percent, Metric: Metric(match.Groups["resource"].Value))
            : Invalid(LimitHelp);
    }

    private static TaskIntent Timed(TaskKind kind, string duration, string body = "")
    {
        int seconds = Seconds(duration);
        return seconds is >= 5 and <= 7200 ? new(kind, body, seconds) : Invalid(TimeHelp);
    }

    private static int Seconds(string duration)
    {
        if (duration is "半小时" or "半个小时" or "半钟头") return 1800;
        if (duration is "半分钟" or "半分") return 30;
        if (duration == "一刻钟") return 900;
        var m = Regex.Match(duration,
            $@"^(?:({Number})(?:个)?(半)?(?:小时|钟头))?(?:({Number})分(?:钟)?)?(?:({Number})秒(?:钟)?)?(半)?$");
        if (!m.Success) return -1;
        int Unit(int i) => m.Groups[i].Success ? Count(m.Groups[i].Value) : 0;
        int h = Unit(1), min = Unit(3), s = Unit(4);
        if (h < 0 || min < 0 || s < 0 || h > 0 && min >= 60 || (min > 0 || h > 0) && s >= 60) return -1;
        if (m.Groups[2].Success && (min > 0 || s > 0 || m.Groups[5].Success)) return -1;
        if (m.Groups[5].Success && (s > 0 || h + min == 0)) return -1;
        int extra = m.Groups[2].Success ? 1800 : m.Groups[5].Success ? min > 0 ? 30 : 1800 : 0;
        return h * 3600 + min * 60 + s + extra;
    }

    private static int Count(string text)
    {
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return n <= 7200 ? n : -1;
        if (text.Length == 0) return -1;
        text = text.Replace('两', '二').Replace('〇', '零');
        const string digits = "零一二三四五六七八九";
        int total = 0, pending = -1, lastUnit = 10000;
        for (int i = 0; i < text.Length; i++)
        {
            int digit = digits.IndexOf(text[i]);
            if (digit >= 0)
            {
                if (pending > 0 || pending == 0 && digit == 0) return -1;
                pending = digit;
                continue;
            }
            int unit = text[i] switch { '千' => 1000, '百' => 100, '十' => 10, _ => 0 };
            if (unit == 10 && i == 0) pending = 1;
            if (unit == 0 || unit >= lastUnit || pending < 1) return -1;
            total += pending * unit;
            lastUnit = unit;
            pending = -1;
        }
        return total + Math.Max(pending, 0);
    }
}
