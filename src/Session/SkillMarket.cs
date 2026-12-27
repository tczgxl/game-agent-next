using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameAgent.Session;

// The catalogue is compiled into the app. Local data can select a definition by ID,
// but can never supply executable code, tool calls, URLs or instructions to a model.
public sealed record GameSkill(string Id, string Name, string Kind, string Tagline,
    string Example, string Keywords, string Guidance);
public sealed record SkillListing(GameSkill Skill, bool Owned, bool Enabled, int Stars, string Review);
public enum SkillOrder { Default, Rating, Recent, Name }
public enum SkillView { Discover, Library, Enabled }

public sealed class SkillMarket
{
    private static readonly GameSkill[] Catalog =
    [
        new("clues", "无剧透提示", "探索", "先给一个观察方向，保留自己解开谜题的乐趣。",
            "这扇门怎么开？先给一个提示。", "",
            "先提示一个可观察的线索，例如符号的重复、光线或机关的变化。除非明确追问答案，不揭露谜底、后续剧情或未确认的地点。"),
        new("duel", "首领战复盘", "战斗", "从起手、命中到收招，找出下次能改的一个动作。",
            "打这个 Boss 总被第二下击中，怎么躲？", "Boss 首领 战斗 怎么躲 连招 翻滚 死了 复盘 格挡",
            "把一次交锋拆成起手信号、攻击命中和收招空档。先确认被哪一击打到，再建议下次只改变距离或闪避时机。单帧看不出时序，需让玩家补充。"),
        new("map", "路线规划", "探索", "利用可见地标拆分路线，标出第一个转向点。",
            "去北边的塔怎么走？从现在的位置开始。", "地图 路线 迷路 怎么走 在哪 去哪 方向 找路 前往 带路",
            "先对照玩家位置和已知地标，分段说明路径。先给一个可辨认的转向点和走错时的回退方法，朝向不明时用屏幕左右，勿猜测隐藏道路。"),
        new("build", "装备搭配", "养成", "从现有装备里挑出适合打法的组合，讲清取舍。",
            "这两件装备选哪件？我想打得稳一点。", "装备 配装 搭配 加点 武器 属性 词条 套装 build",
            "先问打法和限制，再按生存、伤害或资源消耗比较两个现有选项。推荐一组并说明代价。没有面板数据时不虚构倍率或数值。"),
        new("craft", "材料清单", "制作", "按配方和现有库存倒推缺口，合并重复材料。",
            "做三把斧子，每把要两块铁，手上有四块，还缺多少？", "配方 材料 合成 制作 缺多少 库存 采集 锻造",
            "按每批产量向上取整计算批次。先合并重复原料，再逐项扣掉现有库存，缺口最低为零。缺少配方或产量时列出待确认项。"),
        new("language", "游戏内翻译", "语言", "解释界面里的外语和缩写，保留原词方便对照。",
            "这个菜单里的 Cooldown 和 Duration 有什么区别？", "翻译 英文 日文 外语 什么意思 缩写 菜单 术语 cooldown",
            "按画面顺序给出原词、中文和实际影响。区分冷却时间与持续时间、提高百分比与百分点。无法辨认的词单独标记，不能猜测按钮作用。"),
        new("trophy", "成就清单", "收集", "把成就条件拆成可核对的小步骤，优先防止漏项。",
            "这个成就还有哪些条件没完成？", "成就 奖杯 全收集 收集 隐藏条件 进度",
            "逐项拆解成就描述，分开标明已确认、尚缺和未知。先提醒明确的不可逆条件，再给一个能验证进度的动作。不猜测隐藏结局。"),
        new("race", "赛道教练", "竞速", "从入弯到出弯，确定下一圈最值得练的一个弯。",
            "每次入弯都冲出去，刹车点该怎么调？", "入弯 出弯 赛道 刹车 赛车 圈速 漂移 制动",
            "以固定路牌或路肩做参考，按制动、转向、回正、给油分段。先建议下一圈只改变一个变量。没有车辆和路面信息时不给具体速度。")
    ];

    private sealed record Rating(string Id, int Stars, string Text);
    private sealed record Binding(string Id, string Game);
    private sealed record Shelf(int Version, Guid Revision, string[] Library, Rating[] Reviews, Binding[] Enabled);
    private static readonly Shelf Empty = new(1, Guid.Empty, [], [], []);
    private const int MaxBytes = 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        MaxDepth = 6, AllowDuplicateProperties = false, RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private static bool ValidId(string id) => Catalog.Any(s => s.Id == id);
    private static bool Same(string a, string b) => GameCenterStore.Key(a) == GameCenterStore.Key(b);
    private static bool ValidGame(string? game) => !string.IsNullOrWhiteSpace(game) && game.Length <= 256 &&
        game == game.Trim() && game != "未识别窗口" && !game.Any(char.IsControl);
    private static bool ValidReview(string? value) => value is { Length: <= 240 } &&
        !value.Any(c => char.IsControl(c) && c is not ('\r' or '\n'));

    private readonly string? path;
    private Shelf shelf = Empty;
    public bool Readable { get; private set; } = true;
    public int Count => shelf.Library.Length;
    public string[] Games => shelf.Enabled.Select(b => b.Game).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    // null is an explicit volatile store for the desktop's offline self-test.
    public SkillMarket(string? folder)
    {
        if (folder == null) return;
        path = Path.Combine(Path.GetFullPath(folder), "skill-market.json");
        try { shelf = Read(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        { Readable = false; }
    }

    private static Shelf Read(string file)
    {
        try
        {
            using var input = File.OpenRead(file);
            if (input.Length is <= 0 or > MaxBytes) throw new InvalidDataException();
            var data = JsonSerializer.Deserialize<Shelf>(input, Options);
            if (data is not { Version: 1, Library: not null, Reviews: not null, Enabled: not null } ||
                data.Revision == Guid.Empty ||
                data.Library.Length > Catalog.Length || !data.Library.All(ValidId) ||
                data.Library.Distinct().Count() != data.Library.Length ||
                data.Reviews.Length > Catalog.Length ||
                data.Reviews.Any(r => r == null || !ValidId(r.Id) || r.Stars is < 1 or > 5 || !ValidReview(r.Text)) ||
                data.Reviews.DistinctBy(r => r.Id).Count() != data.Reviews.Length ||
                data.Enabled.Length > 1024 ||
                data.Enabled.Any(b => b == null || !data.Library.Contains(b.Id) || !ValidGame(b.Game)) ||
                data.Enabled.DistinctBy(b => b.Id + "/" + b.Game, StringComparer.OrdinalIgnoreCase).Count() != data.Enabled.Length)
                throw new InvalidDataException();
            return data;
        }
        catch (FileNotFoundException) { return Empty; }
        catch (DirectoryNotFoundException) { return Empty; }
    }

    private void Save(Shelf changed)
    {
        if (!Readable) throw new IOException("本地 Skill 数据不可读，原文件已保留。");
        var updated = changed with { Revision = Guid.NewGuid() };
        if (path != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var guard = File.Open(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            var current = Read(path);
            if (current.Revision != shelf.Revision)
            {
                shelf = current;
                throw new InvalidOperationException("其他窗口已更新技能库，已重新载入。请确认后再试。");
            }
            var bytes = JsonSerializer.SerializeToUtf8Bytes(updated, Options);
            if (bytes.Length > MaxBytes) throw new ArgumentException("技能库已满，请移除不再使用的关联。");
            var temp = path + "." + updated.Revision.ToString("N") + ".tmp";
            try
            {
                using (var stream = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    stream.Write(bytes);
                File.Move(temp, path, overwrite: true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        shelf = updated;
    }

    public IReadOnlyList<SkillListing> Browse(string game, string query = "",
        SkillView view = SkillView.Discover, SkillOrder order = SkillOrder.Default)
    {
        var data = shelf;
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var rows = Catalog.Select(s =>
        {
            var review = data.Reviews.FirstOrDefault(r => r.Id == s.Id);
            return new SkillListing(s, data.Library.Contains(s.Id),
                data.Enabled.Any(b => b.Id == s.Id && Same(b.Game, game.Trim())),
                review?.Stars ?? 0, review?.Text ?? "");
        }).Where(x => view switch
        {
            SkillView.Library => x.Owned,
            SkillView.Enabled => x.Enabled,
            _ => true
        }).Where(x => words.All(w => string.Join(" ", x.Skill.Name, x.Skill.Kind, x.Skill.Tagline,
            x.Skill.Keywords, x.Skill.Example).Contains(w, StringComparison.OrdinalIgnoreCase)));
        return (order switch
        {
            SkillOrder.Recent => rows.OrderByDescending(x => Array.IndexOf(data.Library, x.Skill.Id)),
            SkillOrder.Rating => rows.OrderByDescending(x => x.Stars),
            SkillOrder.Name => rows.OrderBy(x => x.Skill.Name, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("zh-CN"), true)),
            _ => rows
        }).ToArray();
    }

    public void Add(string id)
    {
        if (!ValidId(id)) throw new ArgumentException("未找到这个 Skill。");
        if (!shelf.Library.Contains(id)) Save(shelf with { Library = [.. shelf.Library, id] });
    }

    public void Remove(string id)
    {
        if (shelf.Library.Contains(id))
            Save(shelf with
            {
                Library = shelf.Library.Where(x => x != id).ToArray(),
                Enabled = shelf.Enabled.Where(b => b.Id != id).ToArray()
            });
    }

    public void Enable(string id, string game, bool enabled)
    {
        game = game.Trim();
        if (!ValidGame(game)) throw new ArgumentException("请先选择一个有名称的游戏。");
        if (!shelf.Library.Contains(id)) throw new ArgumentException("请先把这个 Skill 加入库。");
        var updated = shelf.Enabled.Where(b => b.Id != id || !Same(b.Game, game)).ToList();
        if (enabled == (updated.Count < shelf.Enabled.Length)) return;
        if (enabled) updated.Add(new(id, game));
        if (updated.Count > 1024) throw new ArgumentException("请先移除不再使用的游戏关联。");
        Save(shelf with { Enabled = updated.ToArray() });
    }

    // Zero with an empty comment explicitly deletes a local rating.
    public void Review(string id, int stars, string comment)
    {
        if (!ValidId(id) || stars is < 0 or > 5 || !ValidReview(comment) || stars == 0 && comment.Length > 0)
            throw new ArgumentException("请选择 1 至 5 颗星，短评最多 240 字。");
        var ratings = shelf.Reviews.Where(r => r.Id != id).ToList();
        if (stars != 0) ratings.Add(new(id, stars, comment.Trim()));
        Save(shelf with { Reviews = ratings.ToArray() });
    }

    public string Summary(string game) =>
        string.Join("、", Browse(game, view: SkillView.Enabled).Select(x => x.Skill.Name));

    public string Prompt(string game, string question)
    {
        if (string.IsNullOrWhiteSpace(question)) return "";
        var chosen = Browse(game, view: SkillView.Enabled).Select(x => x.Skill)
            .Select(s => (Skill: s, Score: s.Keywords.Length == 0 ? int.MaxValue :
                s.Keywords.Split(' ').Count(word => question.Contains(word, StringComparison.OrdinalIgnoreCase))))
            .Where(x => x.Score > 0).OrderByDescending(x => x.Score).Take(3)
            .Select(x => x.Skill.Name + " · " + x.Skill.Guidance);
        return string.Join("\n", chosen);
    }
}
