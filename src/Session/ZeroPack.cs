using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GameAgent.Guides;

namespace GameAgent.Session;

/// <summary>Read-only ZERO Sievert vanilla data. The caller controls which tools may answer.</summary>
public sealed class ZeroPack
{
    public const string Build = "27653889";
    private const string Game = "steam:1782120", GuideFile = "ZERO-Sievert-新手攻略.gamepack";
    public int CardCount => cards.Count;
    public int ItemCount => items.Count;

    private sealed record Item(string Table, string Name, string NameOriginal, bool CanSell,
        int StackMax, decimal WeightKg, int BaseValue, string? CaliberId = null, int? BaseMagazine = null,
        int? Damage = null, int? Ergo = null, int? Recoil = null);
    private sealed record Catalog(string GameId, string Build, string Profile, Dictionary<string, Item> Items);
    private sealed record Rule(string Id, string[][] Match, string[]? Exclude = null);
    private sealed record Routing(Rule[] Guides, Dictionary<string, string[]> Aliases);

    private readonly Dictionary<string, GuideEntry> cards;
    private readonly Dictionary<string, string> evidence;
    private readonly Dictionary<string, Item> items;
    private readonly Dictionary<string, string[]> names;
    private readonly Rule[] rules;

    private ZeroPack(GuidePack guide, Catalog? catalog, Routing routing, Dictionary<string, string> sources)
    {
        cards = guide.Entries.ToDictionary(x => x.Id);
        items = catalog is null ? [] : catalog.Items;
        evidence = sources;
        rules = routing.Guides;
        if (cards.Keys.Any(k => !sources.ContainsKey(k)) || rules.Length is 0 or > 128 ||
            rules.Any(r => r is null || !cards.ContainsKey(r.Id) || r.Match.Length == 0 ||
                r.Match.Any(group => group.Length == 0 || group.Any(string.IsNullOrWhiteSpace))) ||
            catalog != null && (routing.Aliases.Keys.Any(k => !items.ContainsKey(k)) || items.Count is 0 or > 5000) ||
            items.Values.Any(i => i is null || string.IsNullOrWhiteSpace(i.Name) || i.WeightKg < 0 ||
                i.StackMax < 1 || i.BaseValue < 0 || i.Table == "weapon" && (i.BaseMagazine is null or <= 0 || i.CaliberId == null)))
            throw new InvalidDataException("物品、来源或问法不完整。");

        names = items.SelectMany(pair => new[] { pair.Value.Name, pair.Value.NameOriginal, pair.Key }
                .Concat(routing.Aliases.GetValueOrDefault(pair.Key, []))
                .Select(text => (Name: Clean(text), Id: pair.Key)))
            .Where(x => x.Name.Length > 0)
            .GroupBy(x => x.Name)
            .OrderByDescending(group => group.Key.Length)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Id).Distinct().ToArray());
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        AllowDuplicateProperties = false, MaxDepth = 12, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true
    };

    // No manifest-provided paths, code, instructions or permissions. Keep the legacy ZIP reader.
    public static ZeroPack? Load(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return null;
        try
        {
            string Read(string file, int max, string? hash = null)
            {
                using var stream = File.OpenRead(Path.Combine(directory, file));
                if (stream.Length < 1 || stream.Length > max) throw new InvalidDataException();
                var bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
                var text = new UTF8Encoding(false, true).GetString(bytes).Replace("\r\n", "\n");
                if (hash != null && Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))) != hash)
                    throw new InvalidDataException();
                return text;
            }
            var m = JsonSerializer.Deserialize<JsonElement>(Read("manifest.json", 16_384), Json);
            var k = m.GetProperty("knowledge");
            if (m.GetProperty("schema").GetString() != "xunji.game-center/1" ||
                m.GetProperty("gameId").GetString() != Game || m.GetProperty("build").GetString() != Build ||
                m.GetProperty("title").GetString() != "ZERO Sievert" || m.GetProperty("contentProfile").GetString() != "vanilla" ||
                m.GetProperty("sources").GetString() != "sources.json" || m.GetProperty("intents").GetString() != "intents.json" ||
                k.GetProperty("guide").GetString() != GuideFile || k.GetProperty("items").GetString() != "items.json" ||
                k.GetProperty("format").GetInt32() != 1) return null;
            string Sidecar(string file) => Read(file, 1_048_576, m.GetProperty("hashesLF").GetProperty(file).GetString() ?? "");
            string path = Path.Combine(directory, GuideFile);
            using var zip = File.OpenRead(path);
            if (zip.Length > 2_162_688 || Convert.ToHexStringLower(SHA256.HashData(zip)) != k.GetProperty("sha256").GetString())
                return null;
            var guide = GuideFiles.Read(path);
            if (guide.Game != "ZERO Sievert" || guide.Id != k.GetProperty("id").GetString() ||
                guide.Version != k.GetProperty("version").GetString()) return null;
            // The portable distribution omits the local catalogue. An unreadable, broken
            // or invalid entry is an error, never an invitation to bypass validation.
            Catalog? catalog = null;
            if (m.GetProperty("hashesLF").GetProperty("items.json").GetString() is not { Length: 64 } digest ||
                !digest.All(char.IsAsciiHexDigit)) return null;
            if (Directory.EnumerateFileSystemEntries(directory, "items.json").Any())
            {
                catalog = JsonSerializer.Deserialize<Catalog>(Sidecar("items.json"), Json);
                if (catalog is not { GameId: Game, Build: Build, Profile: "vanilla" }) return null;
            }
            var routing = JsonSerializer.Deserialize<Routing>(Sidecar("intents.json"), Json);
            var index = JsonSerializer.Deserialize<JsonElement>(Sidecar("sources.json"), Json);
            if (routing == null || index.GetProperty("gameId").GetString() != Game) return null;
            Dictionary<string, string> sources = [];
            bool dataset = false;
            foreach (var s in index.GetProperty("sources").EnumerateArray())
            {
                if (s.GetProperty("status").GetString() != "verified" || s.GetProperty("build").GetString() != Build ||
                    s.TryGetProperty("requiresMods", out var mods) && mods.GetArrayLength() != 0) continue;
                var id = s.GetProperty("id").GetString();
                if (id == "local-items") dataset = true;
                if (id is not ("guide-local" or "update-15")) continue;
                foreach (var entry in s.GetProperty("byCard").EnumerateObject())
                    sources[entry.Name] = id == "guide-local" ? "游戏内说明" : "官方 1.5 更新";
            }
            return dataset ? new ZeroPack(guide, catalog, routing, sources) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or
            InvalidDataException or ArgumentException or InvalidOperationException or KeyNotFoundException or
            FormatException or NotSupportedException or OverflowException or NullReferenceException)
        {
            return null;
        }
    }

    private static string Clean(string input) => new(input.ToLowerInvariant().Replace('×', 'x')
        .Where(char.IsLetterOrDigit).ToArray());

    private static string Category(Item item) => item.Table switch
    {
        "weapon" => "枪械", "ammo" => "弹药", "armor" => "护甲", "backpack" => "背包",
        "medication" => "药品", "consumable" => "消耗品", _ => "物品"
    };

    public IReadOnlyList<string> Search(string text, bool guides = true, bool catalog = true, int limit = 8)
    {
        string q = Clean(text ?? "");
        IEnumerable<string> results = [];
        if (guides)
            results = cards.Values.Where(c => c.Questions.Concat(c.Keywords).Prepend(c.Title).Any(t => Clean(t).Contains(q)))
                .Select(c => $"攻略 · {c.Title}　{c.Hint}");
        if (catalog)
        {
            var rows = names.Where(n => n.Key.Contains(q)).OrderByDescending(n => n.Key == q)
                .SelectMany(n => n.Value).Concat(items.Where(p => Category(p.Value) == q).Select(p => p.Key)).Distinct();
            results = results.Concat(rows.Select(id => $"{Category(items[id])} · {Describe(items[id])}  [{id}]"));
        }
        return results.Take(Math.Clamp(limit, 0, 50)).ToArray();
    }

    // Longest match at each position avoids losing “军用绷带” to “绷带” or “EC 74U” to “EC 74”.
    private IEnumerable<string[]> Mentions(string q)
    {
        for (int i = 0; i < q.Length; i++)
        {
            foreach (var (name, ids) in names)
            {
                if (name[0] != q[i] || !q.AsSpan(i).StartsWith(name, StringComparison.Ordinal)) continue;
                int end = i + name.Length;
                if (char.IsAsciiLetterOrDigit(name[0]) && i != 0 && char.IsAsciiLetterOrDigit(q[i - 1]) ||
                    char.IsAsciiLetterOrDigit(name[^1]) && end < q.Length && char.IsAsciiLetterOrDigit(q[end])) continue;
                yield return ids;
                i = end - 1;
                break;
            }
        }
    }

    private static string Describe(Item item)
    {
        var amount = item.BaseMagazine is int mag ? $"基础弹匣 {mag} 发" : $"每格最多堆叠 {item.StackMax} 个";
        if (item.Table == "weapon")
        {
            if (item.Damage is > 0) amount += $"，基础伤害 {item.Damage}";
            if (item.Ergo is > 0) amount += $"，人体工学 {item.Ergo}";
            if (item.Recoil is > 0) amount += $"，后坐力 {item.Recoil}";
        }
        return FormattableString.Invariant($"{item.Name}　{amount}，单件 {item.WeightKg:0.###} kg，基础价值 {item.BaseValue}。");
    }

    private string Ammo(Item item) => string.Join("、", items.Values.Where(a => a.Table == "ammo" &&
        a.CaliberId == item.CaliberId).Select(a => a.Name));

    public string? Answer(string question, bool guides, bool catalog, bool keep, bool hints)
    {
        if (items.Count == 0) catalog = keep = false;
        if (string.IsNullOrWhiteSpace(question) || question.Length > 256 || (!guides && !catalog && !keep)) return null;
        string q = Clean(question);
        int pos = q.IndexOf("vs", StringComparison.Ordinal);
        bool versus = pos > 0 && names.ContainsKey(q[..pos]);
        if (versus) q = q[..pos] + "和" + q[(pos + 2)..];
        bool Has(params string[] words) => words.Any(w => q.Contains(w, StringComparison.Ordinal));
        if (q.Length == 0 || Has("截屏", "截图", "看图", "标出", "标记一下", "帮我圈", "屏幕上", "画面中",
            "刚才", "还剩多少", "现在有几个", "现在有多少", "帮我卖掉", "我的背包里", "这局还有", "创意工坊", "装了mod",
            "还剩几发", "还有几发", "现在几发", "现在多少发", "当前弹匣", "当前弹夹", "我还缺几个",
            "茶几", "奶茶", "茶叶", "面包车"))
            return null;

        const string source = "\n来源 · 零希沃特原版物品表 1.5.2";
        if (catalog && Has("有哪些枪", "多少种枪", "多少把枪", "枪械清单", "枪械列表", "枪械有哪些", "枪械有多少"))
        {
            var guns = items.Values.Where(i => i.Table == "weapon").Select(i => i.Name).ToArray();
            return $"原版表收录 {guns.Length} 条枪械记录，包括{string.Join("、", guns.Take(7))}等。" +
                "可以直接问「EC 74 用什么子弹」或「EC 74 和 EC 74U 有什么区别」。" + source;
        }
        bool selling = Has("卖", "出售", "该留", "能留", "要留", "留不留", "留着", "要不要留", "有必要留", "保留吗", "值得捡",
            "能丢", "该丢", "能扔", "该扔", "要不要捡", "要不要扔", "去留", "需要留", "用不用留", "值得留", "要保留");
        bool compare = versus || Has("比较", "对比", "区别", "差别", "差多少", "哪个好", "怎么选", "哪把", "哪个重", "哪个贵", "哪个轻", "哪个更", "哪一个更", "哪个强");
        bool unsupported = Has("射速", "穿透", "最强", "强不强");
        bool lookup = compare || unsupported || Has("伤害", "后坐", "人体工学", "人机工效", "ergo", "数据", "数值", "查一下", "查下", "查询", "介绍一下", "面板", "图鉴", "参数", "基础值", "价值",
            "价格", "多少钱", "值多少", "多重", "重量", "几公斤", "多沉", "一格", "叠", "最多放", "最多几个", "几发",
            "多大弹匣", "弹容", "弹夹容量", "弹匣容量", "多少发", "什么弹", "什么子弹", "配啥弹", "用哪种弹", "用哪种子弹", "用啥子弹", "口径");
        if (selling ? keep : catalog && (lookup || names.ContainsKey(q)))
        {
            var mentions = Mentions(q).ToArray();
            if (mentions.Length > 0)
            {
                if (mentions.FirstOrDefault(m => m.Length > 1) is { } variants)
                {
                    var id = variants.FirstOrDefault(k => q == Clean(k) || q.Contains("id" + Clean(k)));
                    if (id == null)
                        return $"原版表里有多条「{items[variants[0]].Name}」。请直接输入物品 ID，如 {string.Join("、", variants)}。";
                    mentions[Array.IndexOf(mentions, variants)] = [id];
                }
                var keys = mentions.Select(m => m[0]).Distinct().ToArray();
                if (keys.Length > 2) return "请一次选两件物品比较，最好用游戏里显示的完整名称。";
                if (compare && keys.Length == 1) return $"只认出「{items[keys[0]].Name}」。请再说一件物品的完整名称。";
                var rows = keys.Select(id => items[id]).ToArray();
                if (selling)
                {
                    var text = string.Join(" ", rows.Select(i => i.CanSell
                        ? $"{i.Name}在原版允许出售，基础价值 {i.BaseValue}，实际报价以商人为准。"
                        : $"{i.Name}在原版未标为可出售。"));
                    return text + "我没有本局任务、背包和仓库数据。建议先留着，核对任务与制作需求再决定。" + source;
                }
                string info = string.Join("\n", rows.Select(Describe));
                if (rows.Length == 2)
                {
                    decimal difference = rows[0].WeightKg - rows[1].WeightKg;
                    info += difference == 0 ? "\n两者单件重量相同。" :
                        FormattableString.Invariant($"\n{rows[difference < 0 ? 0 : 1].Name} 轻 {Math.Abs(difference):0.###} kg。");
                    if (rows.All(i => i.Table == "weapon"))
                    {
                        info += rows[0].CaliberId == rows[1].CaliberId ? "原版口径相同。" : "原版口径不同。";
                        if (rows.All(i => i.Damage is > 0) && rows[0].Damage != rows[1].Damage)
                            info += $"看重基础伤害选 {rows[rows[0].Damage > rows[1].Damage ? 0 : 1].Name}。";
                        else if (rows.All(i => i.Recoil is > 0) && rows[0].Recoil != rows[1].Recoil)
                            info += $"想要较低的后坐力数值可选 {rows[rows[0].Recoil < rows[1].Recoil ? 0 : 1].Name}。";
                        if (difference != 0) info += $"想多留背包负重选 {rows[difference < 0 ? 0 : 1].Name}。";
                    }
                }
                else if (rows[0].Table == "weapon" && Ammo(rows[0]) is { Length: > 0 } ammo)
                    info += $"\n原版同口径弹药有{ammo}。";
                if (rows.Any(i => i.Table == "weapon")) info += "以上为原版基础值，配件可能改变实际面板。";
                if (unsupported) info += "当前资料未核实射速或穿透，无法判断整体强弱。";
                if (Has("多少钱", "价格", "值多少")) info += "实际报价以商人为准。";
                return info + source;
            }
        }
        if (!guides) return null;
        var card = cards.Values.FirstOrDefault(c => c.Questions.Prepend(c.Title).Any(t => Clean(t) == q));
        if (card == null)
        {
            if (selling || lookup) return null;
            var rule = rules.FirstOrDefault(r => r.Match.All(Has) && !(r.Exclude?.Any(w => q.Contains(w)) ?? false));
            if (rule == null) return null;
            card = cards[rule.Id];
        }
        bool hint = (hints || Has("只给", "给个提示", "给点提示", "不剧透", "不要剧透", "别剧透", "别说答案", "只提示"))
            && !Has("完整", "直接说", "直接给", "不用提示", "不要提示", "详细", "告诉我答案");
        return (hint ? card.Hint : card.Answer) + $"\n来源 · {evidence[card.Id]} · {card.Title}";
    }
}
