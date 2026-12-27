using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameAgent.Session;

// Reads one user-selected ordinary JSON save. Never opens a backup or writes to the game.
public static class ZeroSaveReader
{
    public static bool IsSlot(string file)=>Regex.IsMatch(Path.GetFileName(file),@"^save_shared_[0-9]{1,3}\.dat$",RegexOptions.IgnoreCase);
    public static InventoryReview Read(string file,ZeroFieldGuide guide,GoodsPolicy access)
    {
        var info=new FileInfo(file);
        if(!IsSlot(file) || !info.Exists || info.Length is <60 or > 16_777_216 ||
            info.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException("请选择原版 save_shared_数字.dat 文件。");
        var length=info.Length;var write=info.LastWriteTimeUtc;
        using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        var payload=new byte[length];stream.ReadExactly(payload);info.Refresh();
        if(!info.Exists || info.Length!=length || info.LastWriteTimeUtc!=write || write>DateTime.UtcNow.AddSeconds(3))
            throw new InvalidDataException("游戏正在更新，请等待下一次读取。");
        return Parse(payload,new DateTimeOffset(write),guide,access);
    }
    static int Number(JsonElement v)
    {
        double n=v.GetDouble();
        if(!double.IsFinite(n)|| n<0 || n>100000000 || n!=Math.Truncate(n)) throw new InvalidDataException("数量格式异常。");
        return (int)n;
    }
    static string Id(JsonElement element)
    {
        var s=element.GetString();
        if(string.IsNullOrWhiteSpace(s)||s.Length>160 || s.Any(char.IsControl))throw new InvalidDataException("物品标识无效。");
        return s;
    }

    public static InventoryReview Parse(ReadOnlyMemory<byte> bytes,DateTimeOffset stamp,ZeroFieldGuide guide,GoodsPolicy access)
    {
        using var doc=JsonDocument.Parse(bytes,new(){MaxDepth=80,AllowDuplicateProperties=false});
        var root=doc.RootElement;
        if(root.GetProperty("format").GetString()!="json" || Number(root.GetProperty("version_major"))!=1 ||
            Number(root.GetProperty("version_minor"))!=5 || Number(root.GetProperty("version_patch"))!=2)
            throw new InvalidDataException("暂只核对了原版 1.5.2 存档结构。");
        var d=root.GetProperty("data");
        var general=d.GetProperty("general");
        bool modded=general.GetProperty("mods").GetProperty("enabled").EnumerateArray().Any(mod=>{
            string? id=mod.ValueKind==JsonValueKind.String?mod.GetString():
                mod.ValueKind==JsonValueKind.Object && mod.TryGetProperty("id",out var k) && k.ValueKind==JsonValueKind.String?k.GetString():null;
            return id is not ("xunji.pickup" or "xunji.inventory");
        });
        Dictionary<string,int> bag=new(), quick=new(), equipment=new(),stash=new();
        var pages=new Dictionary<string,SortedSet<int>>();
        static void Add(Dictionary<string,int> counts,string id,int count)=>counts[id]=checked(counts.GetValueOrDefault(id)+count);
        if(access.Bag)
        {
            foreach(var it in d.GetProperty("pre_raid").GetProperty("Inventory").GetProperty("items").EnumerateArray())
            {
                string id=Id(it.GetProperty("item"));int amount=Number(it.GetProperty("quantity"));
                string where=Id(it.GetProperty("placement"));
                if(where.StartsWith("quick slot ")) { Add(quick,id,amount);Add(bag,id,amount); }
                else if(where=="player inventory")Add(bag,id,amount);
                else Add(equipment,id,amount);
            }
        }
        int? count=null;
        if(access.Storage)
        {
            var chests=d.GetProperty("chest");
            count=Number(chests.GetProperty("Storage").GetProperty("slot now"));
            if(count is <1 or >128)throw new InvalidDataException("仓库页数异常。");
            for(int i=0;i<count;i++)
                foreach(var it in chests.GetProperty("chest_"+i).GetProperty("items").EnumerateArray())
                {
                    string id=Id(it.GetProperty("item"));Add(stash,id,Number(it.GetProperty("quantity")));
                    if(!pages.TryGetValue(id,out var ids))pages[id]=ids=[];
                    ids.Add(i+1);
                }
        }
        var quests=new List<string>();var links=new List<ItemLink>();var plans=new List<string>();
        bool unresolved=guide.Items.Count>=900 && guide.Uses==null;
        var active=new List<string>();var tracked=new List<string>();var completed=new List<string>();
        bool history=false;string faction="";
        if(access.Tasks)
        {
            foreach(var item in general.GetProperty("tracking").GetProperty("items").EnumerateObject())
                if(item.Value.ValueKind==JsonValueKind.True){plans.Add(guide.Name(item.Name));tracked.Add(item.Name);}
            if(general.TryGetProperty("quest line",out var line) && line.TryGetProperty("completed",out var finished)){
                history=true;
                foreach(var done in finished.EnumerateObject())if(done.Value.ValueKind==JsonValueKind.True &&
                    !done.Name.StartsWith("daily_quest_"))completed.Add(done.Name);
            }
            if(general.TryGetProperty("factions",out var groups) && groups.TryGetProperty("joined",out var side)
                && side.ValueKind==JsonValueKind.String)faction=side.GetString()??"";
            if(guide.Uses is {} uses){
                if(!history)unresolved=true;
                foreach(var id in tracked)
                    if(uses.Recipes.GetValueOrDefault(id) is {Verified:true} spec)
                        foreach(var n in spec.Needs)links.Add(new(n.Item,spec.Name,"craft",n.Count,null,id,n.Note,spec.Source));
            }
            var daily=general.GetProperty("daily quests").GetProperty("generated").EnumerateArray()
                .ToDictionary(entry=>Id(entry.GetProperty("id")));
            foreach(var slot in general.GetProperty("quest").EnumerateObject())
            {
                if(!int.TryParse(slot.Name,out _))continue;
                var task=slot.Value;
                if(task.GetProperty("state").GetString()!="active")continue;
                string key=Id(task.GetProperty("id"));
                active.Add(key);
                string name=guide.Uses?.Quest(key)??InventoryReview.QuestName(key);
                quests.Add(name);
                if(!key.StartsWith("daily_quest_"))
                {
                    if(guide.Uses?.Story.GetValueOrDefault(key) is { } story)
                        foreach(var need in story.Needs)links.Add(new(need.Item,name,"story",need.Count,null,key,need.Note,story.Source));
                    else unresolved=true;
                    continue;
                }
                if(!daily.TryGetValue(key,out var spec)){unresolved=true;continue;}
                var progress=task.GetProperty("amount_now");
                int index=-1;
                foreach(var job in spec.GetProperty("objective").EnumerateArray())
                {
                    index++;
                    if(!job.TryGetProperty("item",out var obj) && !job.TryGetProperty("item_id",out obj))continue;
                    int amount=Number(job.GetProperty("amount_max"));
                    if(amount==0) {unresolved=true;continue;}
                    int? done=progress.GetArrayLength()>index?Number(progress[index]):null;
                    links.Add(new(Id(obj),name,Id(job.GetProperty("type")),amount,done,key));
                }
            }
        }
        return ZeroStock.Make(guide,stamp,"存档快照",access,count,bag,quick,equipment,stash,pages,links,
            quests.ToArray(),plans.ToArray(),modded,unresolved,context:access.Tasks?
                new(active.ToArray(),completed.Except(active).ToArray(),tracked.ToArray(),faction,history):null);
    }
}
