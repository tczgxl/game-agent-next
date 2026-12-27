using System.Diagnostics;
using System.Text.RegularExpressions;
using GameAgent.Guides;
using GameAgent.Session;
using GameAgent.Inference;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private readonly GameCenterStore gameCenter;
    private static readonly Lazy<ZeroPack?> ZeroLibrary = new(() => ZeroPack.Load(
        Path.Combine(AppContext.BaseDirectory, "packs", "game-center", "steam-1782120")));
    private GamePolicy Policy => gameCenter.For(CurrentGameId);
    private bool IsZero => GameCenterStore.IsZero(CurrentGameId);
    private bool CanReadFeed => stateApi != null && Policy.AllowsFeed(CurrentGameId, forceOffline,
        StateEnabled.IsChecked == true, routing.Enabled(ModelChannel.State)) &&
        (Policy.Feed != GameFeed.ZeroLog || game != null && GameCenterStore.IsZero(game.AppName));
    private string? effectiveKey;
    private GameWindow? effectiveWindow;
    private string? steamBuild;
    private bool wrongBuild => steamBuild != null && steamBuild != ZeroPack.Build;
    private GuidePack? indexedPack;
    private GuideRepository? pinnedRepository;

    // Check only the store metadata next to the selected game. Do not open save files.
    private static string? InstalledBuild(GameWindow? target)
    {
        if (target == null || !GameCenterStore.IsZero(target.AppName)) return null;
        try
        {
            using var process = Process.GetProcessById((int)target.Pid);
            string? exe = process.MainModule?.FileName;
            if (exe == null) return null;
            var folder = Directory.GetParent(exe);
            if (folder?.Name.Equals("VM",StringComparison.OrdinalIgnoreCase) == true) folder=folder.Parent;
            if (folder?.Parent?.Parent is not { } steam || !steam.Name.Equals("steamapps",StringComparison.OrdinalIgnoreCase)) return null;
            var file = new FileInfo(Path.Combine(steam.FullName, "appmanifest_1782120.acf"));
            if (file is not { Exists:true, Length: < 131072 }) return null;
            var match = Regex.Match(File.ReadAllText(file.FullName), "\"buildid\"\\s+\"(\\d+)\"", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or
            ArgumentException or System.ComponentModel.Win32Exception or NotSupportedException) { return null; }
    }

    private void ResetGameAccess()
    {
        CancelSpeech(); AbortQuestion(); RevokeExtras(); CancelPoll();
        priorChatState = null; priorStateAt=null; sharedGame=null;
        AttachOnce.IsChecked=false;
        if (remote is { Image:true } old) { remote=old with { Image=false }; ShareImage.IsChecked=false; }
        detector.Reset();
    }
    private void SyncGameAccess()
    {
        if (!toolsReady) return;
        string key=GameCenterStore.Key(CurrentGameId);
        if (effectiveKey==key && ReferenceEquals(effectiveWindow,game)) return;
        bool revoke = effectiveKey != null && (effectiveKey!=key || effectiveWindow!=null);
        effectiveKey=key;
        effectiveWindow=game;
        steamBuild=InstalledBuild(game);
        if(!IsZero || wrongBuild || logRequest!=null || pickup!=null || lastStock!=null && stockPath==null)ResetStock();
        if (revoke) ResetGameAccess();
        else CancelPoll();
    }
    private IEnumerable<GuidePack> CompatibleGuides(string name) => PackPicker.Items.OfType<LibraryItem>()
        .Select(i => i.Pack).OfType<GuidePack>()
        .Where(p => GameCenterStore.Key(p.Game)==GameCenterStore.Key(name))
        .DistinctBy(p => (p.Id,p.Version));

    private GameContext ScopedContext()
    {
        string current=CurrentGameId;
        var settings=Policy;
        var empty=new GameContext(current,null,null);
        if (!settings.Guides || !settings.GuideSkill) return empty;
        if (settings.GuideId.Length == 0)
        {
            if (IsZero || active==null || GameCenterStore.Key(active.Game)!=GameCenterStore.Key(current)) return empty;
            return new(active.Game,repository,facts,recent);
        }
        var pack=CompatibleGuides(current).FirstOrDefault(p=>p.Id==settings.GuideId && p.Version==settings.GuideVersion);
        if (pack==null) return empty;
        if (pack==active) return new(pack.Game,repository,facts,recent);
        if (indexedPack!=pack)
        {
            var db=new GuideRepository();
            try { db.Load(pack); } catch { db.Dispose(); throw; }
            pinnedRepository?.Dispose(); pinnedRepository=db; indexedPack=pack;
        }
        return new(pack.Game,pinnedRepository,null);
    }
    // Provide an explicit connection without automatically starting a game or enabling full-screen fallback.
    private void ConnectFromCenter(string title)
    {
        if ((game!=null || FullDisplayActive || stillOwner!=null || demo!=null) &&
            GameCenterStore.Key(CurrentGameId)!=GameCenterStore.Key(title) && !testing &&
            !Confirm("切换游戏会停止当前画面和委托，继续吗？")) return;
        GameWindow? window=null;
        if (GameCenterStore.IsZero(title))
        {
            var found=Process.GetProcessesByName("ZERO Sievert");
            try
            {
                if (found.Length==1 && GameWindow.Inspect(found[0].MainWindowHandle) is { } target &&
                    target.Pid==found[0].Id && GameCenterStore.IsZero(target.AppName)) window=target;
            }
            catch(Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException) { }
            finally {foreach(var proc in found) proc.Dispose();}
        }
        else window=LauncherEntry(title)?.FindWindow();
        if (window==null)
        {
            if(GameCenterStore.IsZero(title)) {Note.Text="请先打开《零希沃特》一代，并确保只运行一个游戏窗口。";return;}
            PickRunningGame();
            return;
        }
        Navigate(HomeTab,new());
        if(Home.IsVisible) Connect(window,profileName:title);
    }

    private string? CenterAnswer(string query)
    {
        if (query.Length is 0 or >256) return null;
        var p=Policy;
        bool zero=IsZero;
        bool onScreen=Regex.IsMatch(query, "画面|截图|标注|圈出|框出|上一帧|刚才|我在哪|我现在在哪|屏幕|帮我找一下");
        if(zero && pickup!=null && AllowedPickup() && Regex.IsMatch(query,"刚才|刚捡|刚拿|刚获得|刚拾取|刚刚捡|上一个物品") &&
            !Regex.IsMatch(query,"画面|截图|屏幕|标注"))
            return recentPickup is {} item && (DateTimeOffset.Now-item.When).TotalSeconds<30?
                "获得时 "+item.When.ToString("HH:mm:ss")+" · +"+item.Added+"\n"+item.Row.Text:"暂未收到近期物品事件。";
        if (onScreen) return null;
        if(zero && p.Vanilla && !wrongBuild && ZeroLibrary.Value is {ItemCount:>0} && FieldBook.Value is { } db)
        {
            if(p.Guides && p.GuideSkill && Research(db).SearchAnswer(query) is string research) return research;
            if(p.Catalog && p.KeepSkill)
            {
                if(stockPath!=null) ReadStock(false);
                if(lastStock is { } report && ZeroCompanion.Ask(db,report,query) is string text)return text;
            }
        }
        if (zero && Regex.IsMatch(query,"^(我(的|现在)?|当前|现在)?(血量|生命值|HP)(是|还剩|还有|剩下|是多少|有多少|多少|还剩多少|还有多少|呢|怎么样)*[？?。 ]*$",RegexOptions.IgnoreCase|RegexOptions.NonBacktracking))
            return StateFor(tracking.Snapshot())?.Health is int hp ? $"当前生命值为 {hp}%。" :
                "没有可核对的实时生命值。请检查游戏管理中心的状态读取权限和 API 连接。";
        if (zero && Regex.IsMatch(query,"(我|现在|当前|背包|随身|仓库).*(多少|几个|几件|几发|剩几|还缺|还剩)") &&
            !Regex.IsMatch(query,"一格|堆叠|最多|容量|多重|价值|卖|单价|数据|价格|面板|基础|伤害|后坐力|弹匣能|弹夹能"))
            return "没有读取本局背包、仓库或当前弹量。打开对应界面后，可以问我画面上能看到的数量。";
        bool hint = (p.Hints || query.Contains("只给提示") || query.Contains("不剧透")) &&
            !Regex.IsMatch(query,"完整|直接说|直接给|不用提示|不要提示|详细|告诉我答案");
        if (zero && p.Vanilla && !wrongBuild && ZeroLibrary.Value is { } pack)
        {
            var text=pack.Answer(query,p.Guides && p.GuideSkill && p.GuideId.Length==0,
                p.Catalog && p.CatalogSkill,p.Catalog && p.KeepSkill,hint);
            if (!string.IsNullOrWhiteSpace(text)) return text;
            if(pack.ItemCount==0 && p.GuideId.Length==0 && p.Catalog &&
                (p.KeepSkill && Regex.IsMatch(query,"能卖|要留|哪些.*卖|清仓|卖什么|去留清单") ||
                 p.CatalogSkill && Regex.IsMatch(query,"堆叠|一格|基础价值|后坐力|哪把好|有哪些枪")))
                return "本机尚未生成物品索引，无法判断物品属性或去留。请查看「游戏管理中心 → 零希沃特 → 库存与任务」中的生成步骤。";
            if(pack.ItemCount>0 && p.Catalog && FieldBook.Value?.ItemAnswer(query,p.CatalogSkill,p.KeepSkill) is string indexed) return indexed;
            if(pack.ItemCount>0 && p.Catalog && p.KeepSkill && Regex.IsMatch(query,"哪些.*卖|清仓|卖什么|去留清单") && lastStock==null)
                return "请先到「游戏管理中心 → 零希沃特 → 库存与任务」选择只读跟随存档，再问哪些能卖。";
            if (pack.ItemCount>0 && p.Guides && p.GuideSkill && p.GuideId.Length==0 && FieldBook.Value is { } currentBook &&
                Research(currentBook).MatchCard(query,hint) is string guideText) return guideText;
        }
        if (zero && (!p.Vanilla || wrongBuild) && p.GuideId.Length==0 &&
            Regex.IsMatch(query,"撤离|绷带|物品|堆叠|快捷栏|保留|能卖|新手|出击"))
            return "本机安装版本或 Mod 组合与原版 1.5.2 资料不匹配。已暂停内置结论，请切换到适用的知识库。";
        if (p.Guides && p.GuideSkill && (p.GuideId.Length>0 || active!=null))
        {
            var match=ScopedContext().Find(query).FirstOrDefault(h=>h.Score>=.65);
            if (match!=null) return hint ? match.Entry.Hint : match.Entry.Answer;
        }
        return null;
    }
}
