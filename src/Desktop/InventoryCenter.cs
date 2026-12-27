using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Text.Json;
using GameAgent.Session;
using Microsoft.Win32;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private static readonly Lazy<ZeroFieldGuide?> FieldBook=new(()=>ZeroFieldGuide.Load(
        Path.Combine(AppContext.BaseDirectory,"packs","game-center","steam-1782120","field-guide.json")));
    private readonly DispatcherTimer stockTimer=new(){Interval=TimeSpan.FromSeconds(2)};
    private string? stockPath;
    private InventoryReview? lastStock;
    private GoodsPolicy stockAccess=new();
    private string stockNotice="未读取存档。选择来源后仅在本机处理，切换游戏或退出后撤销。";
    private CancellationTokenSource? logRequest;
    private Action? redrawStock;
    private void ResetStock()
    {
        logRequest?.Cancel();logRequest=null;
        StopPickup();
        stockTimer.Stop();stockTimer.Tick-=WatchStock;
        lastStock=null;stockPath=null;stockNotice="本次读取已停止，临时物品数据已清空。";
        refreshPickup?.Invoke();
        redrawStock?.Invoke();
    }
    private void WatchStock(object? sender,EventArgs args)=>ReadStock(false);
    private void ReadStock(bool force)
    {
        if(stockPath==null || FieldBook.Value==null)return;
        var config=gameCenter.For(GameCenterStore.Zero);
        if(!config.Vanilla || !config.Catalog || !config.KeepSkill || IsZero && wrongBuild || closing) { ResetStock(); return; }
        try
        {
            if(!force && lastStock!=null && File.GetLastWriteTimeUtc(stockPath)==lastStock.AsOf.UtcDateTime)return;
            beforeScan=null;ClearItem();
            lastStock=ZeroSaveReader.Read(stockPath,FieldBook.Value,stockAccess);
            if(pickup!=null)pickupStatus="存档已刷新，继续监听。跟踪材料如有变更，请在基地重新扫描。";
            refreshPickup?.Invoke();
            stockNotice="每 2 秒检查一次。随身取自存档记录，含快捷栏。装备单列，不统计容器内部。未保存的变化不可见。";
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or
            KeyNotFoundException or InvalidOperationException or ArgumentException or OverflowException or FormatException)
        {
            beforeScan=null;lastStock=null;StopPickup();
            stockNotice=e is InvalidDataException?e.Message:"没有读到完整快照。已清除旧数据，等待游戏保存。";
        }
        redrawStock?.Invoke();
    }
    private void StartStock(string path,GoodsPolicy scope)
    {
        ResetStock();
        stockAccess=scope; stockPath=path;
        stockTimer.Tick+=WatchStock;stockTimer.Start();ReadStock(true);
    }
    private void DrawStockPage(Panel parent)
    {
        var config=gameCenter.For(GameCenterStore.Zero);
        if(FieldBook.Value is not { } library || !config.Catalog || !config.KeepSkill || !config.Vanilla || IsZero && wrongBuild)
        {
            HubCard(parent,"库存分析未启用","请检查物品去留技能、物品表、原版开关和游戏构建。");return;
        }
        var panel=HubCard(parent,"库存与任务","选择本次读取范围。只读原版 1.5.2，不向模型发送库存，不替你卖东西。");
        var bag=new CheckBox{Content="随身与快捷栏",IsChecked=stockAccess.Bag,Margin=new(0,0,22,0)};
        var stash=new CheckBox{Content="仓库各页",IsChecked=stockAccess.Storage,Margin=new(0,0,22,0)};
        var tasks=new CheckBox{Content="任务与跟踪计划",IsChecked=stockAccess.Tasks};
        GoodsPolicy Scope()=>new(bag.IsChecked==true,stash.IsChecked==true,tasks.IsChecked==true);
        HubActions(panel,bag,stash,tasks);
        foreach(var check in new[]{bag,stash,tasks})check.Click+=(_,_)=>{ResetStock();stockAccess=Scope();};
        bool CanStart()
        {
            if(!Scope().Bag && !Scope().Storage){ Note.Text="请至少选择随身或仓库。";return false; }
            return true;
        }
        void ChooseSlot()
        {
            if(!CanStart())return;
            var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ZERO_Sievert");
            var chooser=new OpenFileDialog{Title="只读跟随这个存档，选择 save_shared_数字.dat",InitialDirectory=folder,
                Filter="零希沃特主存档|save_shared_*.dat",Multiselect=false,CheckFileExists=true};
            try
            {
                var slots=Directory.EnumerateDirectories(folder).Where(path=>Path.GetFileName(path).All(char.IsAsciiDigit) &&
                    !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                    .SelectMany(path=>Directory.EnumerateFiles(path,"save_shared_*.dat")).Where(ZeroSaveReader.IsSlot).Take(2).ToList();
                if(slots.Count==1) {StartStock(slots[0],Scope());return;}
                if(slots.Count>1)chooser.InitialDirectory=Path.GetDirectoryName(slots[0])!;
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
            if(chooser.ShowDialog(this)==true && ZeroSaveReader.IsSlot(chooser.FileName) && LocalDirectory(chooser.FileName))
                StartStock(chooser.FileName, Scope());
        }
        var mod=new Button{Content="读取 Mod 样本",Padding=new(13,7,13,7),Margin=new(0,0,8,4)};
        mod.Click+=async(_,_)=>{
            if(!CanStart())return;
            if(game is not {Available:true} target || !IsZero || !GameCenterStore.IsZero(target.AppName) ||
                !config.ReadState || forceOffline || stateApi==null || !routing.Enabled(GameAgent.Inference.ModelChannel.State))
            {Note.Text="请连接游戏，开启全局状态输入及本游戏的状态读取权限。存档跟随不需要 Mod。";return;}
            ResetStock();stockAccess=Scope();
            using var token=new CancellationTokenSource();logRequest=token;
            stockNotice="等待配套 Mod 的新样本…";redrawStock?.Invoke();
            try
            {
                var shot=await ZeroInventoryBridge.ReadAsync(target.Pid,target.AppName,stockAccess.Bag,stockAccess.Storage,stockAccess.Tasks,token.Token);
                if(logRequest!=token || closing || !ReferenceEquals(game,target) || token.IsCancellationRequested)return;
                lastStock=shot==null?null:ZeroStock.FromLog(library,shot,stockAccess);
                stockNotice=shot==null?"未收到完整的新样本。请在单人基地打开仓库，触发 Ctrl + Shift + F8 后再读。":"手动样本，仅代表采集时刻。需要更新时请重新采样。";
                redrawStock?.Invoke();
            }
            catch(OperationCanceledException){}
            catch(Exception e) when(e is InvalidDataException or OverflowException or ArgumentException or IOException)
            { lastStock=null; stockNotice="样本无效，请重新采样。";redrawStock?.Invoke(); }
            finally{if(logRequest==token)logRequest=null;}
        };
        mod.ToolTip="需手动安装独立的 Xunji Inventory。热键由游戏侧控制，会将三类信息写入本机专用日志。";
        HubActions(panel,HubButton("只读跟随存档",ChooseSlot,"Primary"),mod,HubButton("停止并清空",ResetStock,"Ghost"));
        var notice=HubHint("");panel.Children.Add(notice);
        if(library.Uses!=null) AddPickupControls(panel,library);
        else panel.Children.Add(HubHint("剧情或配方索引不完整，已暂停定量出售与局内提示。"));
        var results=HubCard(parent,"去留清单");
        var overview=CenterText("",14,true);overview.Margin=new(0,8,0,0);results.Children.Add(overview);
        var plan=HubHint("");results.Children.Add(plan);
        var preview=HubHint("");results.Children.Add(preview);
        var filters=new DockPanel{Margin=new(0,10,0,4)};results.Children.Add(filters);
        var groups=new ComboBox{Width=154,Height=36,ItemsSource=new[]{"全部","可先卖","当前需求","随身物品","保护","建议留","待核对","后续任务","配方材料"},SelectedIndex=0};
        MarketDock(filters,groups,Dock.Left,new(0,0,8,0));
        var input=new TextBox{Height=36,MaxLength=64,ToolTip="按物品名称、物品 ID、任务或仓库页查找"};
        AutomationProperties.SetName(input,"搜索库存");filters.Children.Add(input);
        var rows=new StackPanel();results.Children.Add(rows);
        int shown=25;
        void Draw()
        {
            notice.Text=stockNotice;rows.Children.Clear();
            overview.Text=lastStock?.Summary??"等待本次读取";
            plan.Text="";preview.Text="";
            if(lastStock is not { } view)return;
            plan.Text=(view.OtherMods?"检测到 Mod，暂停批量出售建议。":"")+
                (view.Plans.Length>0?"跟踪中  "+string.Join("、",view.Plans)+"。":"")+
                (view.Unresolved?"有任务或版本未识别，暂停定量出售。":"")+"分支任务按条件提醒，旧配方不计入硬性需求。";
            var picks=view.Rows.Where(r=>r.Sell>0).Select(r=>r.Name+" ×"+r.Sell).ToArray();
            preview.Text=picks.Length==0?"没有足够依据建议出售。":"可先卖   "+string.Join("、",picks)+"。每种另留 2 件备用。";
            var term=input.Text.Trim();
            var matches=view.Rows.Where(r=>groups.SelectedIndex switch{0=>true,2=>r.Links.Length>0,3=>r.Bag>0||r.Equipped>0,
                7=>r.Uses.Any(u=>u.Type is "可能后续" or "后续可用" or "阵营分支" or "重复委托"),
                8=>r.Uses.Any(u=>u.Type.Contains("配方") || u.Type=="可制作") || view.Links.Any(l=>l.ItemId==r.Id && l.Kind=="craft"),
                _=>r.Advice==(string?)groups.SelectedItem})
                .Where(r=>term.Length==0 || (r.Text+r.Id).Contains(term,StringComparison.OrdinalIgnoreCase) ||
                    r.Uses.Any(u=>u.Detail.Contains(term,StringComparison.OrdinalIgnoreCase))).ToArray();
            if(matches.Length==0)rows.Children.Add(HubHint("没有匹配的物品。"));
            foreach(var r in matches.Take(shown))
            {
                var row=new StackPanel();
                var line=CenterText((r.Sell>0?$"可先卖 {r.Sell} 件":r.Advice)+"   /   "+r.Caption,14,true);
                line.ToolTip=r.Id;row.Children.Add(line);
                row.Children.Add(HubHint(r.Reason+(r.Links.Length>0?"\n"+string.Join("；",r.Links):"")));
                if(r.Uses.Length>0)
                {
                    var detail=HubHint(string.Join("\n",r.Uses.Select(u=>u.Detail+"　来源 · "+u.Source)));
                    detail.TextWrapping=TextWrapping.Wrap;
                    row.Children.Add(new Expander{Header=$"{r.Uses[0].Brief}    ·    查看 {r.Uses.Length} 项用途",Content=detail,Margin=new(0,6,0,0)});
                }
                rows.Children.Add(CenterLine(row));
            }
            if(matches.Length>shown)HubActions(rows,HubButton($"继续显示（剩余 {matches.Length-shown}）",()=>{shown+=25;Draw();}));
            if(view.Quests.Length>0)rows.Children.Add(CenterLine(HubHint("已识别任务  "+string.Join("、",view.Quests))));
        }
        redrawStock=Draw;
        panel.Unloaded+=(_,_)=>{if(redrawStock==Draw)redrawStock=null;};
        groups.SelectionChanged+=(_,_)=>{shown=25;Draw();};
        input.TextChanged+=(_,_)=>{shown=25;Draw();};
        Draw();
    }
}
