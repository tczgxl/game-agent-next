using System.Text;
using System.Text.Json;
using GameAgent.Session;

Console.OutputEncoding=Encoding.UTF8;
if(args.Length!=3){Console.WriteLine("ZeroReplay <游戏包目录> <save_shared_数字.dat> <空的本机报告目录>");return 2;}
var book=ZeroFieldGuide.Load(Path.Combine(args[0],"field-guide.json"))??throw new InvalidDataException("未读到物品索引。");
var data=book.Uses??throw new InvalidDataException("未读到剧情或配方。");
var save=ZeroSaveReader.Read(args[1],book,new());
var progress=save.Progress!;
var output=Directory.CreateDirectory(args[2]);
if(output.EnumerateFileSystemInfos().Any())throw new IOException("请指定空目录。");
var options=new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
void Write(string file,string text)
{
    using var handle=new FileStream(Path.Combine(output.FullName,file),FileMode.CreateNew,FileAccess.Write);
    handle.Write(Encoding.UTF8.GetBytes(text));
}
var checks=new StringBuilder();
void Log(string s){checks.AppendLine(s);Console.WriteLine(s);}
Log(save.Summary);
Log("活动 "+string.Join("、",save.Quests));
Log("跟踪 "+string.Join("、",save.Plans));
Log($"剧情库 {data.Story.Count} · 已完成 {progress.Completed.Length} · 其中匹配 {progress.Completed.Count(data.Story.ContainsKey)} · 活动剧情匹配 {progress.Active.Count(data.Story.ContainsKey)}");
Log($"配方 {data.Recipes.Count} · 用途 {data.Recipes.Values.Sum(x=>x.Needs.Length)} · 旧版 {data.Recipes.Values.Count(x=>!x.Verified)}");
Log("原版外其他 Mod "+save.OtherMods+" · 未识别任务或资料缺失 "+save.Unresolved);
Write("inventory.json",JsonSerializer.Serialize(save,options));
foreach(var q in new[]{"哪些能卖？","智能手机要留几个？","捡到GPS定位器有什么用？","勺子有什么用途？","厨房2的配方是什么？","医务室3需要什么材料？","通往电厂的铁路要什么任务材料？"})
    Log("\n"+q+"\n"+(ZeroCompanion.Ask(book,save,q)??"暂无匹配"));
Log("\n以下是模拟获得一件物品，使用存档的已有数量与当前需求，无游戏连接。");
var pipe=new PickupSequence();int i=0;
var examples=new List<object>();
void Send(string kind,string id,int add,int bag,int stash,object[][] links,int protect,int canSell)
{
    string wire="XJPICK/1|"+JsonSerializer.Serialize(new object[]{1,++i,kind,id,add,bag,stash,links,protect,canSell});
    var evt=pipe.Read(wire,10*i);
    if(id=="")return;
    if(evt?.Take is not {} frame)throw new InvalidDataException("模拟帧失败 "+id);
    var result=ZeroCompanion.Observe(book,save,frame,simulated:true);
    var row=save.Rows.FirstOrDefault(x=>x.Id==id);
    if(row!=null && (row.CurrentNeed!=result.CurrentNeed || row.Sell!=result.Sell))
        throw new InvalidDataException("试算不应改变目标或仓库余量 "+id);
    var hint=ZeroCompanion.Hint(result,add);
    if(id is "gps_marker" or "smartphone" or "scientific_analyzer" or "nw_expedition_manifest" or "fork" or "spoon")Log("\n"+hint);
    examples.Add(new{id,result.Name,hint,result.Sell,result.Reason,result.Links,uses=result.Uses.Select(u=>u.Detail).ToArray()});
}
Send("hello","",0,0,0,[],0,0);
foreach(var (id,it) in book.Items)
{
    var row=save.Rows.FirstOrDefault(r=>r.Id==id);
    var links=save.Links.Where(l=>l.ItemId==id && l.Amount>0 && l.Kind!="story")
        .Select(l=>new object[]{l.Kind=="craft"?"craft":"quest",l.TargetId,l.Amount}).ToArray();
    Send("take",id,1,1+(row?.Bag??0),row?.Stash??0,links,it.Quest?1:0,it.CanSell?1:0);
}
Log($"通过 {examples.Count} 个物品的事件解码与数量试算。模拟不代表游戏已接通，旧方无法替代实时采样。");
Write("examples.json",JsonSerializer.Serialize(examples,options));
Write("checks.log",checks.ToString());
return 0;
