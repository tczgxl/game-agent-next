using System.Text.Json;
using System.Windows.Threading;
using GameAgent.Session;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private async Task InventoryTest(string folder,string file,Action<string> log,Action<string> render)
    {
        if(!testing || !forceOffline || !ZeroSaveReader.IsSlot(file) || !LocalDirectory(file))
            throw new InvalidOperationException("测试仅支持本机存档。");
        var guide=FieldBook.Value??throw new InvalidDataException("知识索引加载失败");
        NewGameChat(GameCenterStore.Zero);
        OpenCenter(GameCenterStore.Zero,5);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        render("workshop");
        log($"{guide.Items.Count} 物品，资料 {guide.Cards.Length} 条，已核对 {guide.Cards.Count(c=>c.Status=="reviewed")} 条");
        OpenCenter(GameCenterStore.Zero,4);
        StartStock(file,new());
        var first=lastStock??throw new InvalidOperationException(stockNotice);
        if (Environment.GetCommandLineArgs().Contains("--watch-stock-test"))
        {
            log("开始跟随  "+first.Summary);
            for(int i=0;i<50 && (lastStock==null || lastStock.AsOf==first.AsOf);i++) await Task.Delay(1000);
            if(lastStock is {} after && after.AsOf!=first.AsOf)
            {
                var delta=first.Rows.Concat(after.Rows).Select(r=>r.Id).Distinct().Select(key=>{
                    var a=first.Rows.FirstOrDefault(r=>r.Id==key);var b=after.Rows.FirstOrDefault(r=>r.Id==key);
                    return (a?.Bag??0)!=(b?.Bag??0) || (a?.Stash??0)!=(b?.Stash??0) ?
                        $"{guide.Name(key)}  随身 {a?.Bag??0} → {b?.Bag??0}，仓 {a?.Stash??0} → {b?.Stash??0}":null;
                }).Where(x=>x!=null).ToArray();
                log($"读到游戏新写入的存档  {after.Stamp}，活动任务 {first.Quests.Length} → {after.Quests.Length}，数量变化 {delta.Length} 项。"+string.Join(" · ",delta.Take(10)));
            }
            else log("观察期无新写入，仍使用最近一次可读快照。");
        }
        var shot=lastStock??throw new InvalidOperationException(stockNotice);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        render("inventory");
        log(shot.Summary);
        log(string.Join("、",shot.Quests));log(string.Join("、",shot.Plans));
        var options=new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
            Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
        File.WriteAllText(Path.Combine(folder,"inventory.json"),JsonSerializer.Serialize(shot,options));
        Navigate(HomeTab,new());
        foreach(var q in new[]{"查攻略 实验室入口钥匙","利动人心技能有什么效果？","查攻略 智能手机","现在仓库里哪些东西能卖？","科学分析仪要留吗？","智能手机能卖吗？"})
        {
            if(CenterAnswer(q)==null) {log("当前没有匹配条目 · "+q);continue;}
            await Ask(q);
            if(!Evidence.Text.StartsWith("游戏包"))throw new InvalidDataException("没有在本机处理");
            log(q+"\n"+ReplyText.Text);
        }
        render("stock-answer");
        StartStock(file,new(true,false,true));
        if(lastStock==null || lastStock.Rows.Any(r=>r.Sell>0 || r.Stash!=null || r.Pages.Length>0))
            throw new InvalidDataException("仓库权限撤销后仍有结果");
        ResetStock();
        if(lastStock!=null || stockTimer.IsEnabled || stockPath!=null)throw new InvalidOperationException("停止跟随失败");
        log("PASS · 撤销仓库权限、清除跟随状态");
    }
}
