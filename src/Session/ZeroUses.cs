using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameAgent.Session;

public sealed record UseMaterial(string Item,int Count,string Note="");
public sealed record UseEntry(string Id,string Name,string Condition,string Source,UseMaterial[] Needs,
    bool Verified=false,string Faction="",string Match="",bool Repeat=false);
public sealed record UseSet(string Version,UseEntry[] Entries);
public sealed record QuestProgress(string[] Active,string[] Completed,string[] Tracked,string Faction,bool CompleteHistory);
public sealed record UseReason(string Type,string Target,string Name,int Count,string Note,string Source)
{
    public string Brief => Type+" · "+Name+(Count>0?" ×"+Count:"（数量待核）");
    public string Detail => Brief+(string.IsNullOrWhiteSpace(Note)?"":"　"+Note);
}

public sealed class ZeroUses
{
    public Dictionary<string,UseEntry> Story { get; }
    public Dictionary<string,UseEntry> Recipes { get; }
    private readonly ILookup<string,(UseEntry Goal,UseMaterial Material)> goals,formulas;
    public ZeroUses(IEnumerable<UseEntry> story,IEnumerable<UseEntry> recipes)
    {
        Story=story.ToDictionary(q=>q.Id);
        Recipes=recipes.ToDictionary(r=>r.Id);
        static ILookup<string,(UseEntry,UseMaterial)> Map(IEnumerable<UseEntry> all) =>
            all.SelectMany(e=>e.Needs.Select(n=>(e,n))).ToLookup(x=>x.n.Item);
        goals=Map(Story.Values);formulas=Map(Recipes.Values);
    }
    public static ZeroUses? Load(string folder,Dictionary<string,FieldItem> catalog)
    {
        UseEntry[] Read(string file)
        {
            var f=new FileInfo(Path.Combine(folder,file+".json"));
            if(!f.Exists || f.Length is <16 or >4_000_000 || f.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException();
            var data=JsonSerializer.Deserialize<UseSet>(File.ReadAllBytes(f.FullName),new JsonSerializerOptions{
                PropertyNamingPolicy=JsonNamingPolicy.CamelCase,MaxDepth=10,AllowDuplicateProperties=false,
                RespectRequiredConstructorParameters=true,RespectNullableAnnotations=true});
            if(data is not {Version:"1.5.2",Entries.Length:>0 and <=3000} ||
                data.Entries.Any(q=>q==null || q.Id.Length is <1 or >160 || q.Name.Length is <1 or >180 ||
                    q.Source.Length is <1 or >900 || q.Condition.Length>800 || q.Needs.Length>200 ||
                    q.Needs.Any(m=>m==null || !catalog.ContainsKey(m.Item) || m.Count is <0 or >100000 || m.Note.Length>700)))
                throw new InvalidDataException();
            return data.Entries;
        }
        try{return new(Read("story"),Read("recipes"));}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException or InvalidDataException){return null;}
    }
    public string Quest(string key)=>Story.GetValueOrDefault(key)?.Name??InventoryReview.QuestName(key);
    public IEnumerable<UseReason> References(string item,QuestProgress progress,IReadOnlyList<ItemLink> links,bool trackedInGame)
    {
        foreach(var (q,n) in goals[item])
        {
            if(progress.Active.Contains(q.Id) || (!q.Repeat && progress.Completed.Contains(q.Id)) ||
                links.Any(l=>l.Target==q.Name || l.TargetId==q.Id))continue;
            if(!string.IsNullOrWhiteSpace(q.Faction) && (progress.Faction is "Green Army" or "Crimson Corporation") &&
                progress.Faction!=q.Faction) continue;
            var condition=string.Join(" ",new[]{q.Condition,n.Note}.Where(s=>!string.IsNullOrEmpty(s)));
            string kind=(!progress.CompleteHistory||q.Match=="locale"?"可能后续":q.Faction!="" && progress.Faction!=q.Faction?"阵营分支":"后续可用");
            yield return new(q.Repeat?"重复委托":kind,q.Id,q.Name,n.Count,condition,q.Source);
        }
        foreach(var (q,n) in formulas[item])
        {
            if(links.Any(l=>l.Kind=="craft" && (l.TargetId==q.Id || l.Target==q.Name)))continue;
            bool tracked=progress.Tracked.Contains(q.Id);
            if(tracked && trackedInGame)continue;
            yield return new(q.Verified?"可制作":tracked?"跟踪·旧配方":"历史配方",q.Id,q.Name,n.Count,
                string.Join(" ",new[]{q.Verified?"":"旧版参考，不计入需求。",q.Condition,n.Note}.Where(s=>!string.IsNullOrEmpty(s))),q.Source);
        }
    }
    public string? PlanAnswer(ZeroFieldGuide book,InventoryReview report,string query)
    {
        if(!Regex.IsMatch(query,"配方|做什么|制作|差多少|缺什么|缺哪些|材料|原料|要什么|需要什么|怎么做|要多少|怎么建"))return null;
        static string Clean(string name)=>Regex.Replace(name,@"建造套件|[\s：:·级]","").Replace("制弹机","弹药");
        var queryKey=Clean(query);
        var key=report.Progress?.Tracked.OrderByDescending(t=>book.Name(t).Length).FirstOrDefault(t=>queryKey.Contains(Clean(book.Name(t))) || query.Contains(t));
        var spec=key!=null?Recipes.GetValueOrDefault(key):Recipes.Values.Where(x=>Clean(x.Name).Length>=2 &&
            (queryKey.Contains(Clean(x.Name))||query.Contains(x.Id))).OrderByDescending(x=>x.Name.Length).FirstOrDefault();
        key??=spec?.Id;
        if(key==null)return null;
        var known=report.Links.Where(l=>l.Kind=="craft" && l.TargetId==key).ToArray();
        if(known.Length>0)
            return report.Stamp+"\n"+book.Name(key)+" · 一次制作\n"+string.Join("\n",known.Select(l=>{
                var row=report.Rows.FirstOrDefault(r=>r.Id==l.ItemId);
                string have=row?.Stash is int n && row.Bag is int b?$"　持有 {b+n}，只做该项还差 {Math.Max(0,l.Amount-b-n)}":"";
                return book.Name(l.ItemId)+" ×"+l.Amount+have;
            }))+"\n各计划可能共用材料，请按物品查看合计。";
        if(spec==null)return "尚无这项配方的可核材料。可在基地用 Ctrl + Shift + F9 扫描已跟踪的计划。";
        return spec.Name+" · "+(spec.Verified?"已核对":"旧版参考，不用来计算当前缺口")+"\n"+
            string.Join("、",spec.Needs.Select(n=>book.Name(n.Item)+(n.Count>0?" ×"+n.Count:"（数量待核）")))+
            "\n"+spec.Condition+"\n"+spec.Source;
    }
}
