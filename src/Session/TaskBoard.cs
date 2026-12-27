using GameAgent.Vision;

namespace GameAgent.Session;

public sealed record Activity(long Milliseconds, string Origin, string Message)
{
    public string Stamp => TaskBoard.Clock(Milliseconds);
    public override string ToString() => $"{Stamp}  {Origin}  {Message}";
}
public sealed record TaskRow(string Key, string Title, string Detail);
public sealed record Notice(long Id, string Key, string Text, string Proof);

// One instance per capture, discarded when the player changes games. The only clock is
// accumulated foreground play time. Observe and Take are separate so a delayed notice
// is checked against current evidence before it reaches the player.
public sealed class TaskBoard
{
    private sealed class Gauge(int limit)
    {
        internal readonly int Limit = limit;
        internal long? SampleAt;
        internal int? Value;
        internal int Under, Over;
        internal bool Told, NeedsRecovery;
        public void Interrupt() { Under = Over = 0; Value = null; }
    }

    private readonly Dictionary<string, Gauge> gauges = [];
    private readonly List<Activity> events = [];
    private LightWatch lamp = new();
    private static readonly string[] Priority = ["oxygen", "health", "fuel"];
    private Region? region;
    private bool isLit, litSent;
    private string? timer;
    private long due, quietUntil, mayDeliverAt, sequence;
    private long? lastTick, stateAt;
    private int? loop;
    private string? scene, mode, location, pendingPlace;
    private Notice? last;
    private int delivered, recovered, corrections, changes, finished;
    public long Played { get; private set; }
    public int Revision { get; private set; }
    public bool Quiet => Played < quietUntil;
    public long SilentRemaining => Math.Max(0, quietUntil - Played);
    public bool WatchingLight => region != null;
    public Region? WatchAnchor => Active && !Quiet ? region : null;
    public bool ButtonConfirmed => WatchAnchor != null && isLit && litSent;
    // Compare by reference across one sensor update. A recovery is never queued
    // for a later scene, and a correction does not earn a success message.
    public Activity? LatestRecovery { get; private set; }
    public bool Watching(string key) => gauges.ContainsKey(key);
    public int Count => gauges.Count + (WatchingLight ? 1 : 0) + (timer == null ? 0 : 1);
    public bool CanCorrect => last != null;
    public string Goal { get; private set; } = "";
    public bool Active { get; private set; }
    public IReadOnlyList<Activity> Events => events;
    public static string Clock(long ms) => $"{ms / 60000:00}:{ms / 1000 % 60:00}";
    private static string Remaining(long ms) => Clock(Math.Max(0, ms) + 999);
    private static string Label(string key) => key switch
    {
        "oxygen" => "氧气", "fuel" => "燃料", "health" => "生命值", "light" => "按钮亮起", "timer" => "计时", _ => ""
    };

    public void Log(string origin, string message)
    {
        if (events.Count == 48) events.RemoveAt(0);
        events.Add(new(Played, origin, message));
        Revision++;
    }

    public void SetGoal(string goal, bool restored = false)
    {
        if (!restored && Goal.Length > 0 && goal.Length == 0)
        {
            finished++;
            Log("玩家确认", "已完成 · " + Goal);
        }
        Goal = goal;
        if (goal.Length > 0) Log(restored ? "上次目标" : "目标", goal);
    }

    public string SetTimer(int seconds, string text)
    {
        if (seconds is < 5 or > 7200 || text.Length > 96) return "计时请设在 5 秒到 2 小时之间，留言最多 96 个字。";
        var prefix = timer == null ? "开始计时" : "已替换计时";
        timer = string.IsNullOrWhiteSpace(text) ? "时间到了" : text;
        due = Played + seconds * 1000L;
        Invalidate("timer");
        Log("计时", $"{prefix} · {Clock(seconds * 1000L)} · {timer}");
        return $"{prefix}，游戏中经过 {seconds} 秒提醒你。";
    }

    public string Monitor(string key, int limit)
    {
        if (key is not ("oxygen" or "fuel" or "health") || limit is < 1 or > 100)
            return "请指定氧气、生命值或燃料，以及 1 到 100 的百分比。";
        Invalidate(key);
        gauges[key] = new(limit);
        var text = $"{Label(key)}低于 {limit}% 时提醒";
        Log("委托", text);
        return text + "，需连续两次状态确认。";
    }

    public bool Watch(Frame frame, Region box)
    {
        var check = new LightWatch();
        if (!check.Arm(frame, box)) return false;
        Invalidate("light");
        region = box;
        isLit = litSent = false;
        lamp = check;
        Log("委托", "观察框选位置，等待按钮变亮");
        return true;
    }

    public string Mute(int seconds)
    {
        if (seconds is < 0 or > 7200) return "安静时间最多两小时。";
        quietUntil = Played + seconds * 1000L;
        string result = seconds == 0 ? "已恢复主动提醒。" : $"安静 {seconds} 秒。计时继续，恢复后再核对。";
        Log("干预", result);
        return result;
    }

    private void Invalidate(string key)
    {
        if (last?.Key == key) last = null;
    }

    public void DropLight(string reason)
    {
        if (!WatchingLight) return;
        region = null;
        lamp.Reset();
        isLit = litSent = false;
        Invalidate("light");
        Log("已撤销", reason);
    }

    public string Cancel(string key)
    {
        bool all = key == "all";
        int before = Count;
        if (all || key == "timer") timer = null;
        if (all || key == "light") DropLight("停止观察按钮");
        if (all) { gauges.Clear(); last = null; }
        else { gauges.Remove(key); Invalidate(key); }
        if (before == Count) return "没有对应的进行中委托。";
        string result = all ? "已取消全部提醒，保留游戏目标。" : $"已取消{Label(key)}提醒。";
        Log("取消", result);
        return result;
    }

    public string Correct()
    {
        if (last is not { } item) return "没有可纠正的最近提醒。";
        last = null;
        corrections++;
        string action = "此次提醒不计为有效结果。";
        if (gauges.TryGetValue(item.Key, out var g))
        {
            g.NeedsRecovery = true;
            g.Interrupt();
            action = "已暂停这项提醒，等数值恢复后重新核对。";
        }
        if (item.Key == "light")
        {
            DropLight("上次框选已失效");
            action = "请重新框选要观察的按钮。";
        }
        Log("玩家纠正", Label(item.Key) + "误报。" + action);
        return "记下这次误报了。" + action;
    }

    public void Suspend()
    {
        lastTick = null;
        if (!Active) return;
        Active = false;
        foreach (var g in gauges.Values) g.Interrupt();
        pendingPlace = null;
        isLit = false;
        Revision++;
    }

    public void Advance(long now, bool playing)
    {
        if (!playing) { Suspend(); return; }
        if (lastTick is { } previous)
        {
            long step = now - previous;
            if (step is >= 0 and <= 1200) Played += step;
            else Suspend();
        }
        lastTick = now;
        if (!Active) { Active = true; Revision++; }
    }

    public void ViewChanged()
    {
        changes++;
        Log("画面", "场景明显变化并已稳定");
        DropLight("视角改变，请重新框选按钮");
    }

    public void ObserveLight(Frame frame)
    {
        if (!Active || region == null) return;
        switch (lamp.Observe(frame, region))
        {
            case LightReading.Confirmed:
                if (!isLit) { isLit = true; Revision++; }
                break;
            case LightReading.Reverted:
                if (litSent) { recovered++; Log("画面复核", "按钮已恢复暗态"); }
                isLit = litSent = false;
                break;
            case LightReading.Lost:
                DropLight("按钮位置无法核对，请重新框选");
                break;
            default: isLit = false; break;
        }
    }

    public void ObserveState(GameState? data, long? timestamp)
    {
        if (!Active || data == null || timestamp == null || data.Paused == true || data.Mode == "menu")
        {
            foreach (var g in gauges.Values) g.Interrupt();
            pendingPlace = null;
            return;
        }
        if (stateAt.HasValue && timestamp <= stateAt) return;
        stateAt = timestamp;
        bool nextLoop = loop != null && data.LoopSeconds < loop - 3;
        if ((nextLoop || scene != data.Scene || mode != data.Mode) && last != null && gauges.ContainsKey(last.Key))
            last = null;
        if (nextLoop || (scene != null && scene != data.Scene))
        {
            Log("状态", nextLoop ? "循环重新开始" : $"进入 {data.Scene}");
            DropLight("场景已切换");
            location = pendingPlace = null;
            foreach (var g in gauges.Values)
            {
                g.Interrupt();
                g.Told = g.NeedsRecovery = false;
            }
        }
        if (mode != data.Mode)
        {
            foreach (var g in gauges.Values) { g.Interrupt(); g.Told = g.NeedsRecovery = false; }
            if (data.Mode is "ship" or "foot") Log("状态", data.Mode == "ship" ? "正在驾驶飞船" : "正在步行");
        }
        loop = data.LoopSeconds;
        scene = data.Scene;
        mode = data.Mode;
        if (data.Location is { } place && pendingPlace == place && location != place)
        {
            location = place;
            Log("区域", place);
        }
        pendingPlace = data.Location;
        foreach (var (key, g) in gauges)
        {
            int? value = key == "oxygen" ? data.Oxygen : key == "fuel" ? data.Fuel : data.Health;
            if (value == null) { g.Interrupt(); continue; }
            if (g.SampleAt != null && timestamp - g.SampleAt < 300)
            {
                // Contradicting evidence takes effect immediately, even within the debounce period.
                g.Value = value;
                if (value >= g.Limit) g.Under = 0;
                if (value < Math.Min(g.Limit + 3, 100)) g.Over = 0;
                continue;
            }
            if (timestamp - g.SampleAt > 1800) g.Interrupt();
            g.SampleAt = timestamp;
            g.Value = value;
            g.Under = value < g.Limit ? Math.Min(g.Under + 1, 2) : 0;
            g.Over = value >= Math.Min(g.Limit + 3, 100) ? Math.Min(g.Over + 1, 2) : 0;
            if ((g.Told || g.NeedsRecovery) && g.Over >= 2)
            {
                bool verified = g.Told && !g.NeedsRecovery;
                if (verified) recovered++;
                g.Told = g.NeedsRecovery = false;
                Log("状态复核", $"{Label(key)}已恢复至 {value}%，继续观察");
                if (verified && !Quiet) LatestRecovery = events[^1];
            }
        }
    }

    public Notice? Take(bool interruptible)
    {
        if (!Active || !interruptible || Quiet || Played < mayDeliverAt) return null;
        foreach (string key in Priority)
        {
            if (!gauges.TryGetValue(key, out var g) || g.Under < 2 || g.Told || g.NeedsRecovery) continue;
            g.Told = true;
            return Send(key, $"{Label(key)}只剩 {g.Value}%，低于你设的 {g.Limit}%。", "两次独立状态采样");
        }
        if (WatchingLight && isLit && !litSent)
        {
            litSent = true;
            return Send("light", "你框的按钮亮了。", "多帧局部亮度验证");
        }
        if (timer != null && Played >= due)
        {
            string text = timer;
            timer = null;
            return Send("timer", text == "时间到了" ? "时间到了。" : "时间到了，" + text, "前台计时");
        }
        return null;
    }

    private Notice Send(string key, string message, string proof)
    {
        delivered++;
        mayDeliverAt = Played + 3500;
        last = new(++sequence, key, message, proof);
        Log("提醒", message);
        return last;
    }

    public bool Current(Notice notice) =>
        Active && !Quiet && last == notice && (notice.Key switch
        {
            "light" => WatchingLight && isLit,
            "timer" => true,
            _ => gauges.TryGetValue(notice.Key, out var g) && g.Under == 2 && g.Told
        });

    public IEnumerable<TaskRow> Rows()
    {
        foreach (var (key, g) in gauges)
        {
            string detail = g.Value == null ? "等待游戏状态" :
                g.NeedsRecovery ? "已纠正，等待恢复" : g.Told ? "已提醒，等待恢复" :
                g.Under == 1 ? "正在复核" : g.Under == 2 ? "等待合适时机" : "观察中";
            yield return new(key, $"{Label(key)}低于 {g.Limit}%", (g.Value == null ? "" : $"{g.Value}%  ·  ") + detail);
        }
        if (WatchingLight) yield return new("light", "框选按钮亮起", litSent ? "已提醒，等待复暗" : isLit ? "已确认" : "观察中");
        if (timer != null) yield return new("timer", "计时 · " + timer, due <= Played ? "等待合适时机" : "剩余 " + Remaining(due - Played));
    }

    public string Status()
    {
        var lines = new List<string>();
        if (Goal != "") lines.Add("目标 · " + Goal);
        if (Quiet) lines.Add("安静剩余 " + Remaining(SilentRemaining));
        lines.AddRange(Rows().Select(row => row.Title + "  " + row.Detail));
        return lines.Count > 0 ? string.Join("\n", lines) : "还没有委托。试试说「三分钟后提醒我看地图」。";
    }
    public string Timeline() => events.Count == 0 ? "本局还没有事件。" :
        string.Join("\n", events.TakeLast(8).Select(row => row.ToString()));
    public string Summary() => $"前台 {Clock(Played)}，已提醒 {delivered} 次，确认恢复 {recovered} 次，纠正 {corrections} 次，转场 {changes} 次，完成目标 {finished} 个。";
    public string Recap() => Summary() + (Goal == "" ? "" : "\n待继续 · " + Goal) +
        (Count == 0 ? "" : $"\n仍有 {Count} 项委托。") +
        (events.Count == 0 ? "" : "\n" + string.Join("\n", events.TakeLast(3)));
}
