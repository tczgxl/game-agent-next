using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using GameAgent.Session;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    // Only --self-test <isolated path> --center-test --zero-window opts in to game capture.
    private async Task CheckGameCenter(Action<string> log, Action<string> render, bool live, bool vision)
    {
        static void Check(bool ok,string reason) { if(!ok) throw new InvalidOperationException(reason); }
        static IEnumerable<T> Elements<T>(DependencyObject root) where T : FrameworkElement
        {
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            {
                var c=VisualTreeHelper.GetChild(root,i);
                if(c is T x)yield return x;
                foreach(var item in Elements<T>(c))yield return item;
            }
        }
        Check(testing && forceOffline && ZeroLibrary.Value is {CardCount:15,ItemCount:0 or 270},"pack not available");
        bool guidesOnly=ZeroLibrary.Value!.ItemCount==0;
        var id=GameCenterStore.Zero;
        gameCenter.Save(id,GamePolicy.Defaults(id));
        for(int n=0;n<4;n++)
        {
            OpenCenter(id,n);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Check(ExtraHost.IsVisible && CurrentGameId=="通用问答","editor changed live session");
            render("center-"+n);
            if(n==0)
            {
                var toggle=Elements<CheckBox>(ExtraHost).Single(x=>AutomationProperties.GetName(x)=="物品查询与比较");
                toggle.IsChecked=false;toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                Check(!new GameCenterStore(dataRoot).For("ZERO Sievert").CatalogSkill,"toggle did not persist");
            }
            if(n==3)
            {
                var mode=Elements<ComboBox>(ExtraHost).Single(x=>AutomationProperties.GetName(x)=="游戏状态来源");
                mode.SelectedIndex=2;
                var port=Elements<TextBox>(ExtraHost).Single(x=>AutomationProperties.GetName(x)=="本机端口");
                port.Text="40201";
                var apply=Elements<Button>(ExtraHost).Single(x=>x.Content as string=="应用接口");
                apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(new GameCenterStore(dataRoot).For("ZERO Sievert") is {Feed:GameFeed.Loopback,Port:40201},"port not saved");
            }
        }
        OpenCenter(id,0);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var trial=Elements<Button>(ExtraHost).Single(x=>x.Content as string=="新手怎么撤离？");
        trial.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check(Home.IsVisible && IsZero && ReplyText.Text.Contains("绿色圆圈") && Evidence.Text.StartsWith("游戏包"),"guide trial");
        log("PASS • one-click offline extraction guide");
        Check(IsZero && CenterAnswer("绷带一格能放几个？")==null && CenterAnswer("绷带能卖吗？")!=null,"independent skill gate");
        Check(!Policy.External && !AllowRemoteImage && !MemoryAllowed && !CanReadFeed,"default privacy");
        SaveCenter(id,Policy with {Catalog=false, Guides=false});
        Check(CenterAnswer("绷带能卖吗？")==null && CenterAnswer("新手怎么撤离？")==null,"knowledge gates");
        SaveCenter(id,GamePolicy.Defaults(id) with { Hints=true });
        Check(CenterAnswer("新手怎么撤离？")!=CenterAnswer("新手怎么撤离？直接给我完整答案"),"hints");
        SaveCenter(id,GamePolicy.Defaults(id));
        UseScope("ZERO Sievert 2 Demo");
        Check(!IsZero && CenterAnswer("绷带能卖吗？")==null,"demo isolation");
        log("PASS • tabs / persisted API port / separate skills / knowledge gates / privacy / hints / Demo isolation");
        NewGameChat(id);
        if(guidesOnly)
        {
            Check(CenterAnswer("仓库哪些能卖")?.Contains("尚未生成物品索引")==true,"no local catalogue");
            log("PASS • portable guide without item data");
        }
        else
        {
            Check(CenterAnswer("查攻略 实验室入口钥匙")?.Contains("bilibili.com")==true,"Bilibili source");
            Check(CenterAnswer("利动人心技能有什么效果？")?.Contains("bilibili.com")==true,"Bilibili natural match");
            Check(CenterAnswer("查攻略 智能手机")?.Contains("7000")==true,"table lookup");
            Check(CenterAnswer("金手表价值多少")?.Contains("6800")==true,"extended catalog");
            Check(CenterAnswer("仓库哪些能卖")?.Contains("只读跟随")==true,"no inventory grant");
        }
        if(live)
        {
            using var process=Process.GetProcessesByName("ZERO Sievert").Single();
            var target=GameWindow.Inspect(process.MainWindowHandle);
            if(target==null || target.Pid!=process.Id || !target.Available || !GameCenterStore.IsZero(target.AppName))
                throw new InvalidOperationException("需要一代 ZERO Sievert 的可见游戏窗口。");
            ConnectFromCenter(id);
            for(int i=0;i<100 && newest==null;i++)await Task.Delay(50);
            var delivery=Interlocked.Exchange(ref newest,null);
            if(delivery==null || delivery.Source!=source || game?.Pid!=target.Pid || !IsZero) throw new InvalidOperationException("游戏窗口采集失败。"+Note.Text);
            tracking.Push(delivery.Image);UpdateView();
            log($"ZERO Sievert • {steamBuild ?? "unknown build"} • {delivery.Image.Width} × {delivery.Image.Height} • window connected");
        }
        List<(string,string)> queries=[
            ("新手怎么撤离？","绿色"),("第一次玩，开局先做啥？","酒保"),
            ("我附近最近的撤离点在哪边","不能确定"),("现在背包里还有多少绷带","没有读取本局"),
            ("我现在血量多少？","没有可核对"), ("绷带能卖吗？",guidesOnly?"尚未生成物品索引":"没有本局任务")];
        if(!guidesOnly) queries.AddRange([("绷带一格能放几个？","4 个"),
            ("军用绷带最多能叠几个？","2 个"), ("EC 74 和 EC 74U 哪把好？","轻 0.2 kg")]);
        foreach(var (q,expected) in queries)
        {
            var elapsed=Stopwatch.StartNew();
            await Ask(q);
            log($"{q}   {elapsed.ElapsedMilliseconds} ms   {Evidence.Text}\n{ReplyText.Text}\n");
            if(q.Contains("EC 74 "))render("comparison");
            Check(ReplyText.Text.Contains(expected) && Evidence.Text.StartsWith("游戏包"),"failed: "+q);
        }
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        render(live?"zero-window":"center-answer");
        if(live && vision)
        {
            Check(model.IsInstalled && !Policy.External && remote==null,"local vision required");
            const string prompt="只看当前游戏画面，这是哪个界面？说出一条清楚可见的依据，不确定就说不确定。";
            var watch=Stopwatch.StartNew();
            await Ask(prompt);
            log($"{prompt}  {watch.ElapsedMilliseconds} ms   {Evidence.Text}\n{ReplyText.Text}");
            render("vision");
            Check(Evidence.Text.Contains("本地视觉"),"visual route failed");
        }
        Stop();
        Width=MinWidth;Height=MinHeight;
        SwitchTheme(this,new());
        OpenCenter(id,2);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        render("center-compact");
    }
}
