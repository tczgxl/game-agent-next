using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameAgent.Session;

public sealed record FieldItem(string Name,string Table,bool Quest,bool CanSell,int Value,int Stack);
public sealed record FieldCard(string Id,string Kind,string Title,string Answer,string Url,string Author,string Version,
    string Locator,string Status,string[] Keywords,string[] Items)
{
    public string Label => Kind switch {"route"=>"流程","gun"=>"枪械","chart"=>"一图流",_=>"统计表"};
    public string Scope => Status switch {"reviewed"=>"已核对","historical"=>"历史参考",_=>"待核实"};
    public string Citation => $"{Author} · {Version} · {Locator}";
    public string Show() => $"【{Label} · {Scope}】{Title}\n{Answer}\n{Citation}\n{Url}";
}

public sealed record ZeroFieldGuide(int Schema,int App,string Build,string Version,Dictionary<string,FieldItem> Items,FieldCard[] Cards)
{
    [System.Text.Json.Serialization.JsonIgnore] public ZeroUses? Uses { get; init; }
    private static readonly JsonSerializerOptions Options=new(){PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties=false, MaxDepth=12, RespectNullableAnnotations=true, RespectRequiredConstructorParameters=true};
    public static ZeroFieldGuide? Load(string path)
    {
        try
        {
            if(new FileInfo(path) is not {Exists:true,Length: >10 and <8_000_000})return null;
            var data=JsonSerializer.Deserialize<ZeroFieldGuide>(File.ReadAllBytes(path),Options);
            if(data is not { Schema:1, App:1782120, Build:ZeroPack.Build, Version:"1.5.2" } ||
                data.Items.Count is < 900 or > 5000 || data.Cards.Length>2500 ||
                data.Items.Any(p=>p.Value==null || p.Value.Name.Length>180 || p.Value.Value<0) ||
                data.Cards.Any(c=> c==null || c.Kind is not ("gun" or "route" or "chart" or "table") ||
                    c.Status is not ("reviewed" or "historical" or "candidate") ||
                    c.Status=="reviewed" && c.Version is not ("1.5.2" or ZeroPack.Build) ||
                    !Uri.TryCreate(c.Url,UriKind.Absolute,out var uri) || uri.Scheme!="https" ||
                    c.Keywords.Any(w=>string.IsNullOrWhiteSpace(w)) || c.Answer.Length>1600)) return null;
            return data with { Uses=ZeroUses.Load(Path.GetDirectoryName(Path.GetFullPath(path))!,data.Items) };
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or ArgumentException){return null;}
    }
    public string Name(string id) => Items.TryGetValue(id,out var item) ? item.Name : id;
    public IEnumerable<FieldCard> Find(string query,bool archive)
    {
        string q=query.Trim();
        return Cards.Where(c=>archive || c.Status=="reviewed").Select(c=>(card:c,score:
            (q.Length==0?1:0)+(c.Title.Contains(q,StringComparison.OrdinalIgnoreCase)?15:0)+
            (c.Answer.Contains(q,StringComparison.OrdinalIgnoreCase)?2:0)+
            (c.Label==q?20:0)+c.Keywords.Concat(c.Items).Where(k=>k.Length>=2 && q.Contains(k,StringComparison.OrdinalIgnoreCase)).Sum(k=>k.Length)))
            .Where(x=>x.score>0).OrderByDescending(x=>x.score).ThenBy(x=>x.card.Status=="reviewed"?0:1).Select(x=>x.card);
    }
    public string? ItemAnswer(string query,bool lookup,bool keep)
    {
        bool sell=Regex.IsMatch(query,"出售|能卖|卖掉|该卖|留吗|留着|留不留");
        if(sell?!keep:!lookup || !Regex.IsMatch(query,"查一下|查询|价格|价值|一格|堆叠|卖价"))return null;
        if(Regex.IsMatch(query,"现在|背包|库存|仓库|我有|还缺|对比|哪把|比较"))return null;
        var matches=Items.Where(x=>x.Value.Name.Length>=2 && query.Contains(x.Value.Name,StringComparison.OrdinalIgnoreCase)
            || x.Key.Length>=4 && query.Contains(x.Key,StringComparison.OrdinalIgnoreCase)).OrderByDescending(x=>x.Value.Name.Length).ToList();
        if(matches.Count==0)return null;
        var hit=matches[0];
        if(matches.Skip(1).Any(p=>p.Value.Name==hit.Value.Name || !hit.Value.Name.Contains(p.Value.Name)))return null;
        var i=hit.Value;
        string rule=i.Quest || !i.CanSell?"任务专用品或不可出售，请保留。":"原版允许出售，不代表没有后续用途。";
        return $"{i.Name} · 每格上限 {i.Stack}，基础价值 {i.Value}，以实际交易价为准。{rule}"+
            (sell?"需要看本局余量时，请到「库存与任务」只读跟随存档。":"")+$"\n来源 · 原版 1.5.2 / {i.Table} / {hit.Key}";
    }
    public string? MatchCard(string query,bool hints)
    {
        if(query.Length<4 || hints || Regex.IsMatch(query,"我现在|我的|几件|能卖|能不能卖|仓库里|背包里|只提示|不剧透|先提示|只给提示"))return null;
        var terms=Cards.Where(c=>c.Status=="reviewed" && c.Kind is "gun" or "route" && !c.Title.Contains("剧透"))
            .Select(c=>(card:c,score:c.Title==query.TrimEnd('？','?')?200:c.Keywords.Where(k=>k.Length>=4 &&
                query.Contains(k,StringComparison.OrdinalIgnoreCase)).Select(k=>k.Length).DefaultIfEmpty().Max()))
            .Where(h=>h.score>0).OrderByDescending(h=>h.score).Take(2).ToArray();
        if(terms.Length==0 || terms.Length==2 && terms[0].score==terms[1].score)return null;
        return terms[0].card.Show();
    }
    public string? SearchAnswer(string query)
    {
        if (!Regex.IsMatch(query,@"^(查攻略|搜攻略|查资料|攻略来源|查流程|攻略库|查旧攻略)")) return null;
        bool history=query.StartsWith("查旧攻略");
        string term=Regex.Replace(query,@"^(查攻略|搜攻略|查资料|攻略来源|查流程|攻略库|查旧攻略)[ ：:，,]*","").TrimEnd('？','?');
        var match=Find(term,history).Where(c=>c.Status!="candidate" && (!history || c.Status=="historical")).FirstOrDefault();
        return match==null?"没有已核对的匹配资料。可以在知识库按关键词或来源查找。":match.Show();
    }
}

public sealed record GoodsPolicy(bool Bag=true,bool Storage=true,bool Tasks=true)
{
    public bool Full => Bag && Storage && Tasks;
}
public sealed record ItemLink(string ItemId,string Target,string Kind,int Amount,int? Progress,string TargetId="",string Note="",string Source="");
public sealed record StockRow(string Id,string Name,int? Bag,int? Quick,int? Equipped,int? Stash,int[] Pages,
    string Advice,int Sell,string Reason,string[] Links)
{
    public UseReason[] Uses { get; init; }=[];
    public int CurrentNeed {get;init;}
    public int FutureReserve {get;init;}
    public string Location => Pages.Length==0?"":"仓 "+string.Join("、",Pages)+" 页";
    public string Caption => $"{Name}    随身 {Bag?.ToString()??"?"}"+(Quick>0?$"（含快捷栏 {Quick}）":"")+
        (Equipped>0?$"   已装备 {Equipped}":"")+$"    仓库 {Stash?.ToString()??"?"}   {Location}";
    public string Text => $"{Advice} · {Caption}\n{Reason}"+(Links.Length==0?"":"\n"+string.Join("；",Links))+
        (Uses.Length==0?"":"\n"+string.Join("\n",Uses.Take(5).Select(u=>u.Detail))+(Uses.Length>5?$"\n另有 {Uses.Length-5} 项，在库存页展开。":""));
}
public sealed record InventoryReview(DateTimeOffset AsOf,string Source,GoodsPolicy Access,int? Pages,string[] Quests,string[] Plans,
    ItemLink[] Links,StockRow[] Rows,bool OtherMods)
{
    [System.Text.Json.Serialization.JsonIgnore] public QuestProgress? Progress {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public bool Unresolved {get;init;}
    public string Stamp => Source+" · "+AsOf.ToLocalTime().ToString("MM-dd HH:mm:ss");
    public string Summary => $"{Stamp}   ·   {Rows.Count(r=>r.Bag>0 || r.Stash>0 || r.Equipped>0)} 种物品   ·   仓库 {Pages?.ToString()??"?"} 页   ·   "+
        (Access.Tasks?$"{Quests.Length} 个已识别任务，{Plans.Length} 个跟踪计划":"任务未读");
    public static string QuestName(string id)=>id switch{
        "missing_group_2"=>"沼泽狩猎","laboratory_document"=>"实验室文件","new_arrivals"=>"新军抵达",
        "radiation_effect"=>"辐射效应","find_convoy_ga"=>"绿军车队","cutlery"=>"搜集餐具",
        "daily_quest_0"=>"独行者工作 1","daily_quest_1"=>"独行者工作 2","daily_quest_2"=>"士兵工作 1",
        "daily_quest_3"=>"士兵工作 2","daily_quest_6"=>"科学家工作 1","daily_quest_7"=>"科学家工作 2",_=>id};
    public string? Reply(string query)
    {
        if(!Regex.IsMatch(query,"卖|出售|留|库存|清仓|任务|能丢|仓库|背包|有几个|有多少|剩多少|跟踪计划|有用|用处|用途|捡|拾取|获得|要几个|需要|能做|配方|材料|后续|要不要|缺多少"))return null;
        var common=new Dictionary<string,string>{{"手机","智能手机"},{"充电宝","移动电源"},{"白漆","白色油漆"},{"分析仪","科学分析仪"},{"红水晶","火焰水晶"},{"金表","金手表"},{"银手镯","银手链"},{"黄金打火机","金打火机"}};
        foreach(var (nickname,name) in common)
            if(query.Contains(nickname) && !query.Contains(name) && !query.Contains("科学家的分析仪")) query=query.Replace(nickname,name);
        var hits=Rows.Where(r=>query.Contains(r.Name,StringComparison.OrdinalIgnoreCase)||
            query.Contains(r.Id,StringComparison.OrdinalIgnoreCase)).OrderByDescending(r=>r.Name.Length).ToArray();
        var candidates=hits.Where(r=>!hits.Any(x=>x.Name.Length>r.Name.Length && x.Name.Contains(r.Name)))
            .Take(3).ToArray();
        if(candidates.Length>0)return Stamp+"\n"+string.Join("\n",candidates.Select(r=>r.Text));
        if(Regex.IsMatch(query,"哪些|清仓|整理|卖什么|卖啥|留什么|卖掉什么|留哪些|去留|任务材料|仓库清单"))
        {
            string List(string group)=>string.Join("、",Rows.Where(r=>r.Advice==group).Take(8).Select(r=>r.Name+(r.Sell>0?$" ×{r.Sell}":"")));
            string sale=List("可先卖"),protect=List("任务保留");
            return Stamp+"\n可先卖（仅仓库建议量）"+(sale.Length>0?sale:"暂无足够依据")+
                "\n任务保留  "+(protect.Length>0?protect:"暂无已确认条目")+"\n按已知需求估算。分支任务与旧配方单独标出，出售前请核对游戏追踪。";
        }
        if(query.Contains("跟踪计划"))return Stamp+"\n"+(Access.Tasks?string.Join("、",Plans):"未授权任务读取");
        return null;
    }
}

public static class ZeroStock
{
    // Reserve amounts are conservative user-facing suggestions, not assertions about the economy.
    private static readonly Dictionary<string,int> Buffers=new(){
        ["wristwatch"]=2,["wristwatch_gold"]=2,["bracelet_silver"]=2,["zippo_gold"]=2,
        ["smartphone"]=2
    };
    public static InventoryReview Make(ZeroFieldGuide guide, DateTimeOffset stamp, string source,GoodsPolicy scope,
        int? pages,Dictionary<string,int> bag, Dictionary<string,int> hot,Dictionary<string,int> worn, Dictionary<string,int> stash,
        Dictionary<string,SortedSet<int>> where,List<ItemLink> links,string[] quests,string[] plans, bool modded,
        bool unresolved,Dictionary<string,ZeroInventoryItem>? bridge=null,QuestProgress? context=null,
        bool trackedInGame=false,string? extraItem=null)
    {
        var rows=new List<StockRow>();
        foreach(string key in bag.Keys.Concat(stash.Keys).Concat(worn.Keys).Concat(links.Select(l=>l.ItemId))
            .Concat(extraItem==null?Array.Empty<string>():[extraItem]).Distinct())
        {
            var prop=guide.Items.GetValueOrDefault(key);
            var observed=bridge?.GetValueOrDefault(key);
            var obligations=links.Where(l=>l.ItemId==key).ToArray();
            int held=bag.GetValueOrDefault(key), quick=hot.GetValueOrDefault(key), equipped=worn.GetValueOrDefault(key), have=stash.GetValueOrDefault(key);
            int goal=obligations.Sum(o=>o.Amount);
            string[] references=obligations.Select(o=>o.Target+(o.Amount==0?" · 数量待核":(o.Kind=="craft"?" · 制作一批用 ":" · 目标总量 ")+o.Amount)+
                (o.Progress is int progress?$"（记录计数 {progress}，不等于已交）":"")+(o.Note==""?"":" · "+o.Note)).ToArray();
            var uses=scope.Tasks && context!=null && guide.Uses!=null ?
                guide.Uses.References(key,context,obligations,trackedInGame).OrderBy(u=>u.Type switch{
                    "跟踪·旧配方"=>1,"可制作"=>2,"历史配方"=>3,_=>0}).ToArray() : [];
            var future=uses.Where(u=>u.Type is "后续可用" or "可能后续" or "阵营分支").ToArray();
            // Future requirements can be mutually exclusive. Reserve for one objective at a time.
            int later=future.Select(x=>x.Count).DefaultIfEmpty().Max();
            int total=checked(held+have);
            string quantity=goal>0?$"当前目标合计 {goal} 件（任务总量与跟踪制作各一批），"+(total>=goal?"现有数量够覆盖。":$"按总量还差 {goal-total} 件。"):"";
            (string name,int sell,string why) Action()
            {
                if(observed?.IsQuestItem==true || prop?.Quest==true || key.StartsWith("quest_") || observed?.CanSell==false || prop?.CanSell==false)
                    return("保护",0,"专用物品或原版未允许出售，整组保留。"+(later>0?$"后续单项最多需要 {later} 件，已完成的放置目标无需重复准备。":""));
                if(equipped>0) return ("保护",0,"当前装备，保留。");
                if(!scope.Full || modded || unresolved || prop==null || (observed!=null && observed.CanSell!=true))
                    return(goal>0? "任务保留":"待核对",0,goal>0?"有活动需求，暂不出售。":"权限、版本、任务或物品信息不完整，不推算可卖数量。");
                if(obligations.Any(o=>o.Amount==0))return("任务保留",0,"有任务用途，数量待核，先保留。"+quantity);
                if(future.Length!=0)
                    return(goal>0?"任务保留":"建议留",0,quantity+(later>0?
                        $"后续先为单项最高需求预留 {later} 件，合计建议留 {goal+later}。分支与可选目标不累加，完成后再核对。":"有后续用途，数量待核，暂不卖。"));
                if(uses.Any(u=>u.Type=="跟踪·旧配方"))
                    return(goal>0?"任务保留":"建议留",0,quantity+"跟踪计划的旧表有此材料，先留。基地扫描可核对本版用量。");
                // Older packages may only contain the three reference cards.
                if(guide.Uses==null && !trackedInGame) foreach (string plan in new[]{"base_infirmary_3","base_kitchen_2","base_ammo_4"})
                {
                    if (!plans.Contains(guide.Name(plan))) continue;
                    string card=plan switch{"base_infirmary_3"=>"loot-venom-med","base_kitchen_2"=>"loot-venom-kitchen",_=>"loot-venom-ammo"};
                    if (guide.Cards.Any(c=>c.Id==card && c.Status=="historical" && c.Items.Contains(key)))
                        return("建议留",0,$"正在跟踪「{guide.Name(plan)}」。旧表列过此材料，先到本版制作页核实，再决定是否清理。");
                }
                if (Buffers.TryGetValue(key,out var spare) && prop.Stack==1 && prop.Value>0 && uses.Length==0 &&
                    guide.Cards.Any(c=>c.Status=="reviewed" && c.Kind=="table" && c.Items.Contains(key)))
                {
                    int reserve=checked(goal+spare);
                    int limit=Math.Max(0,have-reserve);
                    if(limit>0)return("可先卖",limit,$"仅从仓库考虑卖 {limit} 件，保留 {reserve} 件（需求 {goal} ＋ 自定备用 {spare}）。未排除其他制作用途，先确认无追踪标记。");
                }
                if(goal>0) return("任务保留",0,quantity+(total>goal?$"超出 {total-goal} 件，原版可交易，先核对其他用途。":"先保留，已交付或已放置的目标不用重复准备。"));
                if(uses.Length>0)return("建议留",0,"有制作用途，按需保留。未追踪或旧版配方不计入当前数量。");
                if(quick>0 || held>0 && prop.Table is "ammo" or "medication")return("随身保留",0,"随身补给或快捷栏正在使用，先别卖。");
                if(key is "fork" or "knife" or "spoon" or "pot_cooking")return("建议留",0,"旧任务文本涉及厨具，暂未确认本版需交付。");
                if(key is "red_cigarettes" or "blue_cigarettes" or "cristallo_red")
                    return("建议留",0,"有任务用途记录，先看委托与制作标记。");
                if(prop.Table is "key" or "upgrade_base_kit" or "documents" || key.StartsWith("scrap_"))
                    return("建议留",0,"钥匙、文件、基地或制作材料，避免批量清仓。");
                return("待核对",0,"没有已核实的多余数量。未命中当前任务，不代表没有制作或后续用途。");
            }
            var a=Action();
            rows.Add(new(key,guide.Name(key),scope.Bag && (bridge==null || observed?.Carried!=null)?held:null,scope.Bag && bridge==null?quick:null,
                scope.Bag && bridge==null?equipped:null,scope.Storage && (bridge==null || observed?.Stash!=null)?have:null,where.TryGetValue(key,out var slots)?slots.ToArray():[],
                a.name,a.sell,a.why,references){Uses=uses,CurrentNeed=goal,FutureReserve=later});
        }
        string[] order=["可先卖","任务保留","保护","随身保留","建议留","待核对"];
        return new(stamp,source,scope,pages,quests,plans,links.ToArray(),
            rows.OrderBy(r=>Array.IndexOf(order,r.Advice)).ThenByDescending(r=>r.Sell).ThenBy(r=>r.Name).ToArray(),modded)
            {Progress=context,Unresolved=unresolved};
    }

    public static InventoryReview FromLog(ZeroFieldGuide guide,ZeroInventorySnapshot shot,GoodsPolicy scope)
    {
        var seen=shot.Items.ToDictionary(i=>i.ItemId);
        var links=new List<ItemLink>();
        var bag=new Dictionary<string,int>();var stash=new Dictionary<string,int>();
        foreach(var it in shot.Items)
        {
            if(!(scope.Bag && it.Carried>0 || scope.Storage && it.Stash>0))continue;
            if(scope.Bag && it.Carried is int n && n>0)bag[it.ItemId]=n;
            if(scope.Storage && it.Stash is int m && m>0)stash[it.ItemId]=m;
            if(scope.Tasks && it.Needs!=null)foreach(var need in it.Needs)
                links.Add(new(it.ItemId,need.Kind=="quest"?InventoryReview.QuestName(need.TargetId):guide.Name(need.TargetId),need.Kind,need.Need,null));
        }
        return Make(guide,shot.CapturedAt,"Mod 采样 · 仅持有物品的关联需求",scope,scope.Storage?shot.StashPages:null,
            bag,new(),new(),stash,new(),links,links.Where(x=>x.Kind=="quest").Select(x=>x.Target).Distinct().ToArray(),
            links.Where(x=>x.Kind=="craft").Select(x=>x.Target).Distinct().ToArray(),false,
            shot.Items.Any(i=>i.Carried==null||i.Stash==null||i.Needs==null),seen);
    }
}
