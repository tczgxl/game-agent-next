using System.Text.RegularExpressions;

namespace GameAgent.Session;

// The game reports objective totals, not outstanding quantities. Avoid merging a second copy
// of the same goal from a save, but preserve separate repeated objectives in the live stream.
public static class ZeroCompanion
{
    static ItemLink Link(ZeroFieldGuide guide,string item,ZeroItemNeed need) =>
        new(item,need.Kind=="craft"?guide.Name(need.TargetId):guide.Uses?.Quest(need.TargetId)??InventoryReview.QuestName(need.TargetId),
            need.Kind,need.Need,null,need.TargetId,"游戏跟踪","Mod API 5 · ItemGetTracked");
    static void Check(ZeroFieldGuide guide,InventoryReview save)
    {
        if(!save.Access.Full || save.Progress==null || guide.Uses==null)throw new InvalidDataException("请先选择相同游戏存档，并授权随身、仓库和任务。");
    }
    public static InventoryReview MergeScan(ZeroFieldGuide guide,InventoryReview save,PickupFrame[] scan)
    {
        Check(guide,save);
        var progress=save.Progress!;
        if(scan.Any(f=>f.Kind!="need" || !guide.Items.ContainsKey(f.Item)))throw new InvalidDataException("扫描物品与本机原版不一致。");
        var read=scan.SelectMany(f=>f.Needs.Select(n=>Link(guide,f.Item,n))).ToList();
        var planIds=read.Where(n=>n.Kind=="craft").Select(n=>n.TargetId).Distinct().ToArray();
        if(!planIds.ToHashSet().SetEquals(progress.Tracked) ||
            read.Any(r=>r.Kind=="quest" && !progress.Active.Contains(r.TargetId)))
            throw new InvalidDataException("跟踪目标与存档不一致，请核对槽位，游戏保存后重新扫描。");
        // Some placement/story objectives do not appear in the game's collection tracker.
        var missing=save.Links.Where(l=>l.Kind!="craft" && !read.Any(r=>r.Kind=="quest" && r.TargetId==l.TargetId && r.ItemId==l.ItemId)).ToArray();
        read.AddRange(missing);
        Dictionary<string,int> Values(Func<StockRow,int?> selector)=>save.Rows.Where(row=>selector(row)>0).ToDictionary(row=>row.Id,row=>selector(row)!.Value);
        return ZeroStock.Make(guide,save.AsOf,"存档＋本次基地扫描",save.Access,save.Pages,Values(r=>r.Bag),Values(r=>r.Quick),Values(r=>r.Equipped),
            Values(r=>r.Stash),save.Rows.Where(r=>r.Pages.Length>0).ToDictionary(r=>r.Id,r=>new SortedSet<int>(r.Pages)),read,
            save.Quests,save.Plans,save.OtherMods,save.Unresolved,context:progress,trackedInGame:true);
    }
    // A pickup is an observation of one item. Never replace the whole inventory with one event.
    public static StockRow Observe(ZeroFieldGuide guide,InventoryReview save,PickupFrame take,bool simulated=false)
    {
        Check(guide,save);
        if(take.Kind!="take")throw new InvalidDataException("需要物品获得事件。");
        string id=take.Item;
        var progress=save.Progress!;
        var old=save.Rows.FirstOrDefault(r=>r.Id==id);
        bool mismatch=take.Needs.Any(n=>!(n.Kind=="craft"?progress.Tracked:progress.Active).Contains(n.TargetId)) ||
            old?.Stash>take.Storage;
        var links=simulated?save.Links.Where(l=>l.ItemId==id).ToList():take.Needs.Select(n=>Link(guide,id,n)).ToList();
        if(!simulated) foreach(var l in save.Links.Where(l=>l.ItemId==id && l.Kind!="craft" && !links.Any(r=>r.TargetId==l.TargetId && r.Kind=="quest")))
            links.Add(l);
        var sample=new ZeroInventoryItem(id,take.Bag,take.Storage,take.Needs){CanSell=take.Sellable,IsQuestItem=take.Protected};
        var row=ZeroStock.Make(guide,save.AsOf,"获得时",save.Access,null,new(){[id]=take.Bag},new(),
            new(){[id]=old?.Equipped??0},new(){[id]=take.Storage},new(),links,save.Quests,save.Plans,save.OtherMods,
            save.Unresolved || mismatch,new(){[id]=sample},progress,!simulated).Rows.Single();
        return mismatch?row with{Reason="游戏和所选快照不一致，先保留并核对槽位。",Sell=0,Uses=[],FutureReserve=0}:row;
    }
    public static string Hint(StockRow row,int added)
    {
        var next=row.Uses.FirstOrDefault(u=>u.Type is "可能后续" or "后续可用" or "阵营分支");
        var current=string.Join("、",row.Links.Select(n=>n.Split(" · ")[0]).Distinct().Take(3));
        var use=next??row.Uses.FirstOrDefault();
        string detail=current+(row.CurrentNeed>0?$"  合计 {row.CurrentNeed}  ":"")+
            (use==null?"":use.Type.Contains("旧") || use.Type=="历史配方"?"旧表参考 · "+use.Name:use.Brief);
        string recommendation=row.Sell>0?$"仓库可考虑卖 {row.Sell}，留 {row.Stash-row.Sell}":
            row.Advice=="待核对"?"未核实余量，暂不卖":row.Advice=="保护"?"保护物品，全部保留":
            row.CurrentNeed+row.FutureReserve>0?$"建议先留 {row.CurrentNeed+row.FutureReserve}，已完成目标可扣除":"先留，核对用途";
        return $"{row.Name}  +{added}    随身 {row.Bag}   仓库 {row.Stash}\n"+recommendation+(detail.Length>0?"\n"+detail:"");
    }
    static string Normalize(string q)=>q.Replace("充电宝","移动电源").Replace("白漆","白色油漆").Replace("金表","金手表")
        .Replace("汤匙","勺子").Replace("红水晶","火焰水晶");
    public static string? Ask(ZeroFieldGuide guide,InventoryReview save,string query)
    {
        var q=Normalize(query);
        if(!save.Access.Tasks || guide.Uses==null || save.Progress==null)return save.Reply(q);
        var mission=guide.Uses.Story.Values.Where(x=>x.Name.Length>=2 && q.Contains(x.Name) &&
            (x.Faction=="" || save.Progress.Faction is not ("Green Army" or "Crimson Corporation") || x.Faction==save.Progress.Faction))
            .OrderByDescending(x=>x.Name.Length).FirstOrDefault();
        if(mission!=null && Regex.IsMatch(q,"材料|物品|任务|需要|要什么|要带|要几个|留几个|交什么|怎么做"))
        {
            string stage=save.Progress.Active.Contains(mission.Id)?"进行中":save.Progress.Completed.Contains(mission.Id)?"已完成":"剧情参考";
            return $"{stage} · {mission.Name}\n{mission.Condition}\n"+string.Join("\n",mission.Needs.Select(n=>{
                var row=save.Rows.FirstOrDefault(r=>r.Id==n.Item);
                return guide.Name(n.Item)+(n.Count>0?$" ×{n.Count}":"")+
                    (save.Access.Full?$"　随身 {row?.Bag??0}　仓库 {row?.Stash??0}":"")+"　"+n.Note;
            }))+"\n"+mission.Source;
        }
        if(guide.Uses.PlanAnswer(guide,save,q) is {} plan)return plan;
        bool wantsUse=Regex.IsMatch(q,"后面|后续|配方|能做|能造|有啥用|有什么用|用处|用途|有用|要不要|任务|留几个|留多少|卖|捡|拾取|获得|需要");
        if(wantsUse && save.Access.Full)
        {
            string clean=Regex.Replace(q,@"\s","").ToLowerInvariant();
            var hits=guide.Items.Select(p=>(key:p.Key,name:Regex.Replace(p.Value.Name,@"\s","").ToLowerInvariant()))
                .Where(p=>p.name.Length>=2 && clean.Contains(p.name) || p.key.Length>=4 && clean.Contains(p.key) && Regex.IsMatch(clean,@"(?<![a-z0-9_])"+Regex.Escape(p.key)+@"(?![a-z0-9_])"))
                .OrderByDescending(p=>p.name.Length).ToArray();
            if(hits.Length==0 && clean.Contains("gps"))hits=[("gps_marker","gps")];
            if(hits.Length==0 && Regex.IsMatch(clean,"(捡到|拿到|获得|^)(刀|锅|盐|茶)(子|$|有|是|能|留|需|该|可|要)"))
                hits=guide.Items.Where(p=>p.Value.Name.Length==1 && clean.Contains(p.Value.Name)).Select(p=>(p.Key,p.Value.Name)).ToArray();
            if(hits.Length==0 && clean.Contains("手机"))hits=[("smartphone","手机")];
            if(hits.Length>0 && hits.Skip(1).All(x=>x.name!=hits[0].name && hits[0].name.Contains(x.name)))
            {
                string id=hits[0].key;
                var row=save.Rows.FirstOrDefault(r=>r.Id==id) ??
                    ZeroStock.Make(guide,save.AsOf,"查用途",save.Access,save.Pages,new(),new(),new(),new(),new(),[],save.Quests,
                        save.Plans,save.OtherMods,save.Unresolved,context:save.Progress,extraItem:id).Rows.Single();
                var info=guide.Items.GetValueOrDefault(id);
                string sell=info?.CanSell==true && !info.Quest?"原版可交易":info?.CanSell==false?"原版不可卖":"专用或未核对物品";
                return save.Stamp+"\n"+row.Text+"\n"+sell+"。"+(row.Sell>0?"只计算仓库，随身另留。":"未给出可清仓量，先核对游戏追踪。");
            }
        }
        return save.Reply(q);
    }
}
