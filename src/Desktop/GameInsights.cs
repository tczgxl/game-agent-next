using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using GameAgent.Session;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private static readonly (string Title,string Topic,string Id)[] VideoPicks =
    [
        ("星露谷物语","开局第一天与日程安排","BV195411N7Hv"),
        ("空洞骑士","新手键位与操作思路","BV1yj4veAEeH"),
        ("星际拓荒","初次探索时如何减少失误","BV1Np4y1S7N1"),
        ("泰拉瑞亚","第一晚的生存准备","BV1hy4y1u7k8"),
        ("艾尔登法环","开荒路线与成长建议","BV1iLEw61EiA"),
        ("哈迪斯","从零开始熟悉战斗","BV1s3411n76V"),
        ("黑神话：悟空","首章流程实况","BV1Uy411e7DW"),
        ("赛博朋克 2077","旧版 1.6 开局实况","BV1ie4y1J7fb"),
        ("双人成行","双人合作首章实况","BV1GQ4y1D7YE"),
        ("博德之门 3","入门战斗技巧","BV1vm4y1W7Jo"),
        ("极限竞速：地平线 5","自己调校赛车","BV1dP4y1j7gR"),
        ("文明 VI","开局选择与基础策略","BV1rX4y1n7Fv")
    ];
    private static string Duration(long ms) => ms < 60000 ? $"{ms/1000} 秒" :
        ms < 3600000 ? $"{ms/60000} 分" : $"{ms/3600000} 小时 {ms/60000%60} 分";

    private string GameOverview(string id)
    {
        var page = memories.For(id);
        bool current = id == CurrentGameId;
        long live = current && game != null && boardId == id ? board.Played : 0;
        var history = page.History;
        List<string> lines = [];
        if (page.Limit == 0) lines.Add("已关闭这款游戏的历史记录。");
        else
        {
            var extra = NoStatistics ? 0 : Math.Max(0,live-writtenTime);
            int count = history.Sessions + (extra > 0 && !countedSession ? 1 : 0);
            lines.Add($"累计 {Duration(history.Milliseconds+extra)}    ·    {count} 场    ·    已完成 {history.CompletedGoals} 个目标");
        }
        if (live > 0) lines.Add("当前这局  " + Duration(live));
        if (current && game != null && StateFor(tracking.Snapshot()) is { } state) lines.Add("实时状态  " + state.Summary());
        if (history.Progress.Length > 0) lines.Add("记录的进度  " + history.Progress);
        if (page.Goal.Length > 0) lines.Add("下一步  " + page.Goal);
        if (page.LastSession.Length > 0) lines.Add("上次复盘  " + page.LastSession);
        if (page.Notes.Length > 0) lines.Add("笔记  " + page.Notes.Split('\n')[0]);
        return string.Join("\n", lines);
    }

    private static string GameKind(string name) =>
        LauncherSuggestions.FirstOrDefault(x => x.Name == name).Category ?? "";
    private string[] SuggestedTitles(string topic)
    {
        string current = CurrentGameId;
        var played = memories.Snapshot();
        var own = LauncherGames();
        string interests = topic + " " + memories.Player + " " + GameKind(current) + " " +
            string.Join(" ",played.OrderByDescending(x=>x.Value.History.Milliseconds)
                .Where(x=>x.Value.History.Milliseconds>0).Take(3).Select(x=>GameKind(x.Key)));
        return own.Concat(LauncherSuggestions.Select(x=>x.Name)).Where(t=>t!=current)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(t => topic.Contains(t, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(t => GameKind(t).Distinct().Count(c=>c!='与' && interests.Contains(c)) * 3 +
                (own.Contains(t)?2:0) + (played.ContainsKey(t)?0:1))
            .Take(4).ToArray();
    }
    private (string Title,string Topic,string Id)[] SelectedVideos(string topic)
    {
        var sequence = new[]{CurrentGameId}.Concat(SuggestedTitles(topic)).ToArray();
        return VideoPicks.OrderByDescending(x=>topic.Contains(x.Title,StringComparison.OrdinalIgnoreCase))
            .ThenBy(x=>Array.IndexOf(sequence,x.Title) is int i && i>=0 ? i : 100).Take(3).ToArray();
    }
    private string? GameInfoCommand(string question)
    {
        string q = question.Trim().TrimEnd('。','？','?','！','!');
        if (q is "游戏统计" or "游戏进度" or "我的游戏统计" or "我玩了多久" or "游戏时长" or "玩了多久" or "统计游戏时长")
        {
            if (CurrentGameId != "通用问答") return CurrentGameId + "\n" + GameOverview(CurrentGameId);
            var names = memories.Snapshot().Where(x=>ValidTitle(x.Key)).OrderByDescending(x=>x.Value.History.LastPlayed)
                .Select(p=>p.Key+"  ·  "+Duration(p.Value.History.Milliseconds)).Take(6).ToArray();
            return names.Length == 0 ? "还没有游玩记录。选择「开始游戏」并连接窗口后即可开始统计。" : string.Join("\n",names);
        }
        if (q.StartsWith("记录进度",StringComparison.Ordinal))
        {
            if(!ValidTitle(CurrentGameId)) return "先选择一款游戏，再告诉我进度。";
            var content=q[4..].Trim(' ','：',':','，');
            if(content.Length==0) return "试着说「记录进度 已通过第一章」。";
            return WriteNotes(()=>memories.SetProgress(CurrentGameId,content))?"已记录「"+CurrentGameId+"」的进度。":Note.Text;
        }
        if(q is "推荐游戏" or "游戏推荐" or "推荐一款游戏" or "下一个玩什么" or "推荐几个游戏")
            return "你可以试试\n" + string.Join("\n",SuggestedTitles(q).Select(x=>x+"   ·   "+(GameKind(x) is {Length:>0} kind?kind:"本地游戏")));
        if(q is "视频推荐" or "推荐视频" or "推荐攻略视频" or "推荐几个视频")
            return string.Join("\n",SelectedVideos(q).Select(x=>x.Title+" · "+x.Topic))+"\n点「游戏与视频推荐」查看视频链接。";
        return null;
    }

    private void ShowStats(object sender,RoutedEventArgs e)
    {
        var pane=OpenExtra("聊天   /   游戏统计",HomeTab);
        if(pane==null)return;
        HubActions(pane,HubButton("返回聊天",()=>Navigate(HomeTab,new())),HubButton("刷新",()=>ShowStats(this,new())),
            HubButton("本局事件",()=>OpenTasks(this,new())),HubButton("统计设置",ShowOtherSettings,"Ghost")).Margin=new(0,0,0,12);
        var names=new[]{CurrentGameId}.Concat(memories.Snapshot().OrderByDescending(x=>x.Value.History.LastPlayed).Select(x=>x.Key))
            .Concat(LauncherGames()).Where(ValidTitle).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(names.Length == 0)
        {
            var empty=HubCard(pane,"还没有可统计的游戏","连接游戏后，这里会记录有效的前台时长、目标和上次活动。也可以在聊天顶部先选游戏名，手动记录进度。");
            HubActions(empty,HubButton("开始游戏",()=>Navigate(LauncherTab,new()),"Primary"));
        }
        foreach(var id in names)
        {
            var card=HubCard(pane,id,GameOverview(id));
            var text=HubInput(card,"我的进度",memories.For(id).History.Progress,120);
            HubActions(card,HubButton("保存进度",()=>{
                if(WriteNotes(()=>memories.SetProgress(id,text.Text))) {ShowStats(this,new()); Note.Text="进度已保存。";}
            },"Primary"), HubButton("查看记忆",()=>OpenGameNotes(id)),HubButton("新聊天",()=>NewGameChat(id)));
        }
        Note.Text="时长从本版开始累计，仅统计已绑定的游戏窗口。进度以你的记录和游戏接口为准。";
    }
    private void ShowRecommendations(object sender,RoutedEventArgs e)
    {
        var pane=OpenExtra("聊天   /   游戏与视频推荐",HomeTab);
        if(pane==null)return;
        var own=LauncherGames();
        HubActions(pane,HubButton("返回聊天",()=>Navigate(HomeTab,new())),HubButton("打开游戏库",()=>Navigate(LauncherTab,new()),"Ghost")).Margin=new(0,0,0,10);
        var games=HubCard(pane,"下一局玩什么", "从本地游戏和内置精选中，结合偏好与常玩类型挑选。");
        var picks=HubInput(games,"偏好或游戏名，例如「合作」「动作」「空洞骑士」","",60);
        var stack=new StackPanel(); games.Children.Add(stack);
        var videos=HubCard(pane,"视频推荐","来自哔哩哔哩的精选内容，可能包含剧透。点击观看时会在浏览器打开视频。");
        var list=new StackPanel();videos.Children.Add(list);
        void One(Panel parent, string title, string action, Action go, bool allowed=true)
        {
            var bar=new DockPanel { Margin=new(0,10,0,0) };
            var button=HubButton(action,go);
            button.IsEnabled=allowed;DockPanel.SetDock(button,Dock.Right);bar.Children.Add(button);
            bar.Children.Add(new TextBlock { Text=title,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap });
            parent.Children.Add(bar);
        }
        void Refresh()
        {
            stack.Children.Clear(); list.Children.Clear();
            foreach(var title in SuggestedTitles(picks.Text))
            {
                bool installed=own.Contains(title);
                var kind=GameKind(title);
                One(stack,title+"    ·    "+(kind.Length>0?kind:"本地游戏"),installed?"开始游戏":"关联路径",()=>{
                    if(installed)LaunchConfigured(title);
                    else ConfigureGame(title);
                });
            }
            foreach(var v in SelectedVideos(picks.Text))
                One(list,v.Title+"    /    "+v.Topic,forceOffline?"离线模式":"观看视频  ↗",()=>{
                    if(forceOffline)return;
                    try{ Process.Start(new ProcessStartInfo("https://www.bilibili.com/video/"+v.Id+"/"){UseShellExecute=true}); }
                    catch(Exception err) when(err is InvalidOperationException or System.ComponentModel.Win32Exception)
                    { Note.Text="未能打开浏览器，视频编号 "+v.Id; }
                },!forceOffline);
        }
        picks.TextChanged+=(_,_)=>Refresh(); Refresh();
        Note.Text="推荐在本机生成。不会把游戏记录或搜索文字发送给视频网站。";
    }
}
