using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using GameAgent.Session;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private readonly DispatcherTimer pickupTimer=new(){Interval=TimeSpan.FromMilliseconds(240)};
    private GameWindow? pickupGame;
    private ZeroPickupStream? pickup;
    private PickupBubble? pickupBubble;
    private string pickupStatus="";
    private (DateTimeOffset When,StockRow Row,int Added)? recentPickup;
    private Action? refreshPickup;
    private InventoryReview? beforeScan;
    private void ClearItem()
    {
        recentPickup=null;
        pickupBubble?.Hide();
    }
    private void StopPickup(string status="")
    {
        pickupTimer.Stop();pickupTimer.Tick-=WatchPickup;
        pickup?.Dispose();pickup=null;pickupGame=null;
        ClearItem();pickupBubble?.Close();pickupBubble=null;
        if(beforeScan!=null)lastStock=beforeScan;
        beforeScan=null;
        pickupStatus=status;
        refreshPickup?.Invoke();
    }
    private bool AllowedPickup()=>!closing && IsZero && Policy.Vanilla && Policy.Catalog && Policy.KeepSkill && !wrongBuild &&
        game is {Alive:true} target && GameCenterStore.IsZero(target.AppName) && CanReadFeed && Policy.Feed==GameFeed.ZeroLog &&
        stockPath!=null && stockAccess.Full && lastStock is {Progress:not null} && FieldBook.Value?.Uses!=null;
    private void TogglePickup()
    {
        if(pickup!=null){StopPickup("已停止监听，回到存档快照。");redrawStock?.Invoke();return;}
        if(!AllowedPickup())
        {
            pickupStatus=lastStock==null || !stockAccess.Full || stockPath==null ?
                "请选中三项范围，先只读跟随本局存档。" :
                "请连接零希沃特窗口，开启全局状态输入、本游戏的「读取游戏状态」，并在 API 接入选择「零希沃特只读日志」。";
            refreshPickup?.Invoke();return;
        }
        try
        {
            pickup=ZeroPickupStream.Connect(game!.Pid);
            if(pickup==null){StopPickup("请只开启一个零希沃特窗口。");return;}
            pickupGame=game;
            pickupTimer.Tick+=WatchPickup;pickupTimer.Start();
            pickupStatus="监听已开启，等待新事件。可在单人基地按 Ctrl + Shift + F9 扫描。";
            refreshPickup?.Invoke();
        }
        catch(Exception ex)when(FeedFailure(ex)){StopPickup("监听启动失败，核对游戏进程与日志权限。");}
    }
    private static bool FeedFailure(Exception e)=>e is IOException or InvalidDataException or UnauthorizedAccessException or
        InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException or OverflowException or NotSupportedException;
    private void WatchPickup(object? sender,EventArgs args)
    {
        if(pickup==null || !ReferenceEquals(game,pickupGame) || !AllowedPickup()){StopPickup("连接或权限已改变，监听已停止。");redrawStock?.Invoke();return;}
        try
        {
            ReadStock(false);
            if(pickup==null || lastStock==null)return;
            foreach(var message in pickup.Poll())
            {
                if(message.Reset)ClearItem();
                pickupStatus=message.Status;
                if(message.Scan!=null)
                {
                    beforeScan??=lastStock;
                    lastStock=beforeScan;
                    try{lastStock=ZeroCompanion.MergeScan(FieldBook.Value!,beforeScan,message.Scan);}
                    catch(InvalidDataException e){pickupStatus=e.Message;}
                    redrawStock?.Invoke();
                }
                if(message.Take is {} take)
                {
                    var row=ZeroCompanion.Observe(FieldBook.Value!,lastStock,take);
                    recentPickup=(DateTimeOffset.Now,row,take.Added);
                    pickupStatus="物品获得 · "+DateTime.Now.ToString("HH:mm:ss");
                }
                refreshPickup?.Invoke();
            }
            if(recentPickup is {} item)
            {
                var age=DateTimeOffset.Now-item.When;
                if(age.TotalSeconds>30){ClearItem();refreshPickup?.Invoke();}
                else if(age.TotalSeconds<6 && game!.Focused)
                    (pickupBubble??=new()).Present(game,ZeroCompanion.Hint(item.Row,item.Added));
                else pickupBubble?.Hide();
            }
        }
        catch(Exception e)when(FeedFailure(e)){StopPickup("本次日志中断，已清除事件。请核对插件和游戏窗口。");redrawStock?.Invoke();}
    }
    private void AddPickupControls(StackPanel panel,ZeroFieldGuide book)
    {
        var live=HubButton("开启局内提示",TogglePickup);
        var state=HubHint("");var result=CenterText("",14,true);
        var inspect=new TextBox{Width=236,Height=34,MaxLength=48,ToolTip="输入物品名、物品 ID 或跟踪计划，例如 GPS、钉子、厨房2"};
        System.Windows.Automation.AutomationProperties.SetName(inspect,"查用途与后续任务");
        var answer=HubHint("");
        void Find()
        {
            string term=inspect.Text.Trim();
            if(lastStock==null || !stockAccess.Full){answer.Text="请先跟随存档并授权三个范围。";return;}
            if(term.Length==0){answer.Text="输入物品或计划名，例如 GPS定位器、智能手机、医务室3。";return;}
            answer.Text=ZeroCompanion.Ask(book,lastStock,term+" 有什么用途，后续任务或制作配方需要留几个？")??"没有精确匹配，请使用完整物品名或物品 ID。";
        }
        inspect.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter){Find();e.Handled=true;}};
        InventoryReview? rendered=null;
        void Refresh()
        {
            if(rendered!=lastStock){answer.Text="";rendered=lastStock;}
            live.Content=pickup==null?"开启局内提示":"停止局内提示";
            state.Text=pickupStatus!=""?pickupStatus:"启用 Xunji Pickup 后，基地按 Ctrl + Shift + F9 核对跟踪配方，进入单人局自动提示。";
            result.Text=recentPickup is {} latest?ZeroCompanion.Hint(latest.Row,latest.Added):"";
            result.Visibility=recentPickup==null?Visibility.Collapsed:Visibility.Visible;
            if(lastStock==null)answer.Text="";
        }
        HubActions(panel,live,inspect,HubButton("查用途和配方",Find));
        panel.Children.Add(state);panel.Children.Add(result);panel.Children.Add(answer);
        refreshPickup=Refresh;Refresh();
        panel.Unloaded+=(_,_)=>{if(refreshPickup==Refresh)refreshPickup=null;};
    }
}

internal sealed class PickupBubble : Window
{
    private readonly TextBlock hint=new(){FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=14,
        LineHeight=23,TextWrapping=TextWrapping.Wrap,Foreground=Brushes.White,MaxHeight=139};
    internal PickupBubble()
    {
        WindowStyle=WindowStyle.None;AllowsTransparency=true;ResizeMode=ResizeMode.NoResize;
        Background=Brushes.Transparent;ShowInTaskbar=false;ShowActivated=false;Topmost=true;IsHitTestVisible=false;
        Width=366;SizeToContent=SizeToContent.Height;WindowStartupLocation=WindowStartupLocation.Manual;
        Content=new Border{Background=new SolidColorBrush(Color.FromArgb(239,18,42,45)),CornerRadius=new(9),BorderBrush=Brushes.Aquamarine,
            BorderThickness=new(3,0,0,0),Padding=new(16,11,16,12),Child=hint};
        SourceInitialized+=(_,_)=>{var h=new WindowInteropHelper(this).Handle;Native.SetStyle(h,-20,Native.GetStyle(h,-20)|0x080000A0);};
    }
    internal void Present(GameWindow win,string text)
    {
        if(!win.Focused || !Native.Bounds(win.Handle,out var r) || r.Width<430 || r.Height<250){Hide();return;}
        if(hint.Text!=text)hint.Text=text;
        if(!IsVisible) Show();
        var dpi=VisualTreeHelper.GetDpi(this);
        Native.SetWindowPos(new WindowInteropHelper(this).Handle,-1,r.Right-(int)(Width*dpi.DpiScaleX)-22,
            r.Top+Math.Min(160,r.Height/4),0,0,0x11);
    }
}
