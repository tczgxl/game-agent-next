using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using GameAgent.Guides;
using GameAgent.Session;
using GameAgent.Inference;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private string? lastCenterGame;
    private void ShowCenter(object sender, RoutedEventArgs e) =>
        OpenCenter(ValidTitle(CurrentGameId) ? CurrentGameId : lastCenterGame ?? GameCenterStore.Zero);

    private static TextBlock CenterText(string title,int size=14,bool strong=false,bool sub=false)
    {
        var block=LauncherText(title,size,strong,sub);
        block.TextWrapping=TextWrapping.Wrap;
        block.TextTrimming=TextTrimming.None;
        return block;
    }
    private static Border CenterLine(UIElement child)
    {
        var row=new Border { BorderThickness=new(0,1,0,0),Padding=new(0,12,0,4),Margin=new(0,8,0,0),Child=child };
        row.SetResourceReference(Border.BorderBrushProperty,"Edge");
        return row;
    }
    private bool SaveCenter(string name,GamePolicy policy)
    {
        if (!MarketWrite(()=>gameCenter.Save(name,policy),out var error))
        {
            Note.Text=error; return false;
        }
        if (GameCenterStore.Key(name)==GameCenterStore.Key(CurrentGameId))
        {
            ResetGameAccess();
            RefreshRoute(); RefreshTools();
        }
        if(GameCenterStore.IsZero(name)) ResetStock();
        Note.Text=$"已保存「{name}」的配置。";
        return true;
    }
    internal void OpenCenter(string name,int tab=0)
    {
        string title=ValidTitle(name) && !GameCenterStore.IsZero(name)?name:GameCenterStore.Zero;
        bool zero=GameCenterStore.IsZero(title);
        if(tab<0 || tab>(zero?5:3))tab=0;
        var pane=OpenExtra("游戏管理中心", CenterTab);
        if (pane==null) return;
        if (!zero && (stockPath!=null || lastStock!=null || logRequest!=null)) ResetStock();
        lastCenterGame=title;
        bool current=GameCenterStore.Key(CurrentGameId)==GameCenterStore.Key(title);
        var pack=zero?ZeroLibrary.Value:null;
        var policy=gameCenter.For(title);
        var bar=new DockPanel { Margin=new(0,1,0,14) };
        pane.Children.Add(bar);
        var options=new[]{title,CurrentGameId,GameCenterStore.Zero}.Concat(gameCenter.Games)
            .Concat(LauncherGames()).Concat(memories.Games).Concat(MarketData.Games)
            .Concat(PackPicker.Items.OfType<LibraryItem>().Where(x=>x.Pack!=null).Select(x=>GameCenterStore.Display(x.Pack!.Game)))
            .Where(ValidTitle).DistinctBy(GameCenterStore.Key).ToList();
        var choose=new ComboBox { Width=193, Height=36, ItemsSource=options,SelectedIndex=0,FontSize=14 };
        AutomationProperties.SetName(choose,"配置游戏");
        MarketDock(bar,choose,Dock.Left,new(0,0,8,0));
        choose.SelectionChanged+=(_,_)=>{if(choose.SelectedItem is string picked) OpenCenter(picked,tab);};
        var create=new StackPanel { Visibility=Visibility.Collapsed,Margin=new(0,0,0,14) };
        pane.Children.Add(create);
        var createRow=new DockPanel();
        create.Children.Add(createRow);
        var gameName=new TextBox { MaxLength=48, Height=36 };
        AutomationProperties.SetName(gameName,"新游戏名称");
        void Add()
        {
            string n=gameName.Text.Trim();
            if (!ValidTitle(n)) { Note.Text="请输入有效的游戏名称，最多 48 个字。";return; }
            if (SaveCenter(n,gameCenter.For(n))) OpenCenter(n);
        }
        MarketDock(createRow,HubButton("添加并配置",Add,"Primary"),Dock.Right,new(8,0,0,0));
        createRow.Children.Add(gameName);
        gameName.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;Add();}};
        MarketDock(bar,HubButton("＋ 添加游戏",()=>{
            create.Visibility=create.IsVisible?Visibility.Collapsed:Visibility.Visible;
            if(create.IsVisible) gameName.Focus();
        },"Ghost"),Dock.Left);
        MarketDock(bar,HubButton("开始问答",()=>NewGameChat(title),"Primary"),Dock.Right);
        MarketDock(bar,HubButton("连接窗口",()=>ConnectFromCenter(title)),Dock.Right,new(0,0,8,0));
        MarketDock(bar,HubButton("路径与偏好",()=>EditGameProfile(title),"Ghost"),Dock.Right,new(0,0,10,0));
        bar.Children.Add(new Border());

        var banner=new DockPanel { LastChildFill=true };
        var hero=new Border { Background=new SolidColorBrush(Color.FromRgb(24,37,46)),
            CornerRadius=new(14),Padding=new(21,17,21,18), Child=banner, Margin=new(0,0,0,14) };
        pane.Children.Add(hero);
        static TextBlock HeroText(string text,int size,bool strong,Color color) =>
            new() {Text=text,FontSize=size,FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,
                Foreground=new SolidColorBrush(color), TextTrimming=TextTrimming.CharacterEllipsis};
        var pale=Color.FromRgb(192,210,221);
        var accent=Color.FromRgb(143,231,203);
        var badge=new Border { Background=new SolidColorBrush(Color.FromRgb(46,64,72)),
            Padding=new(11,6,11,6), CornerRadius=new(9), VerticalAlignment=VerticalAlignment.Center,
            Child=HeroText(current?"当前游戏":"独立配置",12,true,accent) };
        MarketDock(banner,badge,Dock.Right,new(14,0,0,0));
        var main=new StackPanel();
        banner.Children.Add(main);
        var label=HeroText(zero?"零希沃特   /   ZERO Sievert":title,21,true,Colors.White);
        main.Children.Add(label);
        bool guidesOnly=pack is {ItemCount:0};
        string stats=zero ? pack==null ? "内置游戏包未通过校验，请检查版本或重新解压到新目录。" :
            $"原版 1.5.2     ·     {pack.CardCount} 张新手卡     ·     " +
            (!policy.Vanilla || current && wrongBuild ? "原版资料暂停" : guidesOnly ? "未生成本机物品索引" :
                $"{FieldBook.Value?.Items.Count??pack.ItemCount} 种物品") :
            $"{CompatibleGuides(title).Count()} 个匹配攻略包     ·     本游戏配置独立保存";
        var detail=HeroText(stats,13,false,pale);
        detail.Margin=new(0,6,0,0);main.Children.Add(detail);
        var nav=new WrapPanel { Margin=new(0,0,0,9) };pane.Children.Add(nav);
        string[] labels=zero?["Skill 技能","权限","知识库","API 接入","库存与任务","攻略资料库"]:["Skill 技能","权限","知识库","API 接入"];
        for (int i=0;i<labels.Length;i++)
        {
            int index=i;
            var button=HubButton(labels[i],()=>OpenCenter(title,index),i==tab?"Primary":"Ghost");
            button.Padding=new(18,8,18,8);
            AutomationProperties.SetName(button,labels[i]);
            nav.Children.Add(button);
        }
        var content=new StackPanel();pane.Children.Add(content);
        if(guidesOnly && tab is 0 or 2 or 4 or 5)
        {
            var help=HubCard(content,"新手攻略可直接试问",
                "查询详细物品、分析库存与使用拾取提示需原版 1.5.2 和 Python 3.11 或更高版本。关闭寻迹，在免安装版程序目录或源码根目录打开 PowerShell。");
            help.Children.Add(new TextBox { IsReadOnly=true, TextWrapping=TextWrapping.Wrap, Margin=new(0,8,0,0),
                Text="python -B -X utf8 tools/ZeroKnowledge/bootstrap.py --publish" });
            help.Children.Add(HubHint("核验成功后，免安装版直接重启寻迹。源码版请重新构建。其他 Steam 库路径见 tools/ZeroKnowledge/本机生成.md。"));
        }
        var status=HubHint("开关自动保存，只影响这款游戏。切换配置不会中断其他游戏。");
        pane.Children.Add(status);
        if (!gameCenter.Readable)
        {
            content.IsEnabled=false;
            Note.Text="本机配置损坏或无法读取。已暂停使用，请检查 game-center.v1.json。";
        }
        bool Save(GamePolicy next)
        {
            if(!SaveCenter(title,next)) { status.Text=Note.Text;return false; }
            policy=next; status.Text=Note.Text;
            return true;
        }
        void Toggle(Panel panel,string caption,string description,bool value,Func<bool,GamePolicy> setting)
        {
            var check=new CheckBox { IsChecked=value, Content=CenterText(caption,14,true) };
            AutomationProperties.SetName(check,caption);
            var row=new StackPanel();row.Children.Add(check);
            var hint=HubHint(description);hint.Margin=new(22,1,0,0);row.Children.Add(hint);
            panel.Children.Add(CenterLine(row));
            check.Click+=(_,_)=>{
                bool enabled=check.IsChecked==true;
                if (!Save(setting(enabled))) check.IsChecked=!enabled;
            };
        }

        if(tab==0)
        {
            if(zero)
            {
                var links=new WrapPanel{Margin=new(0,0,0,8)};
                links.Children.Add(HubButton("查看哪些东西能卖  →",()=>OpenCenter(title,4)));
                links.Children.Add(HubButton("查 B 站攻略与道具表",()=>OpenCenter(title,5),"Ghost"));content.Children.Add(links);
            }
            var skills=HubCard(content,zero?"专属技能":"游戏技能");
            Toggle(skills,"攻略问答","查找匹配的攻略卡。高置信回答直接显示，附带本机来源。",policy.GuideSkill,b=>policy with{GuideSkill=b});
            if(zero)
            {
                Toggle(skills,"物品查询与比较","查看物品堆叠和基础价值，对比游戏装备的伤害、后坐力与重量。",policy.CatalogSkill,b=>policy with{CatalogSkill=b});
                Toggle(skills,"物品去留建议","说明能否出售。任务和库存未接入时会明确提示。",policy.KeepSkill,b=>policy with{KeepSkill=b});
            }
            Toggle(skills,"优先提示，减少剧透","先给线索。想看解法时可以说“直接给我完整答案”。",policy.Hints,b=>policy with{Hints=b});
            if(zero && pack!=null)
            {
                var demoArea=HubCard(content,"用游戏包试问","点击问题进入此游戏的聊天。若切换正在连接的游戏，会先询问。");
                var row=HubActions(demoArea);
                string[] trials=guidesOnly ? ["新手怎么撤离？","第一次玩，开局先做啥？"] :
                    ["新手怎么撤离？","绷带能卖吗？","EC 74 和 EC 74U 哪把好？"];
                foreach(string q in trials)
                {
                    var b=new Button{Content=q,Margin=new(0,0,8,4),Padding=new(13,7,13,7)};
                    b.Click+=async(_,_)=>{
                        if(CenterTrialBlocked(q)) { Note.Text="示例所需的技能或原版知识库不可用，请先检查开关。";return; }
                        NewGameChat(title);
                        if(Home.IsVisible && IsZero && CenterAnswer(q)!=null) await Ask(q);
                    };
                    row.Children.Add(b);
                }
                bool CenterTrialBlocked(string q) => !policy.Vanilla ||
                    (guidesOnly || q.Contains("撤离") ? !policy.GuideSkill || !policy.Guides || policy.GuideId.Length>0 :
                        !policy.Catalog || (q.Contains("卖")?!policy.KeepSkill:!policy.CatalogSkill));
            }
            var shared=HubCard(content,"通用 Skill","用于模型问答。开关只更新当前游戏，启用时会加入你的技能库。");
            foreach(var entry in MarketData.Browse(title))
            {
                var skill=entry.Skill;
                var check=new CheckBox { IsChecked=entry.Enabled,Content=CenterText(skill.Name+"   ·   "+skill.Tagline,13) };
                AutomationProperties.SetName(check,skill.Name);
                check.Click+=(_,_)=>{
                    bool on=check.IsChecked==true;
                    if(!MarketWrite(()=>{if(on)MarketData.Add(skill.Id);MarketData.Enable(skill.Id,title,on);},out var err))
                    {check.IsChecked=!on; Note.Text=err;return;}
                    if(current) AbortQuestion();
                    Note.Text="已更新「"+title+"」的 Skill。";
                };
                shared.Children.Add(CenterLine(check));
            }
            HubActions(shared,HubButton("查看 Skill 市场",()=>OpenSkillsFor(title)));
        }
        else if(tab==1)
        {
            var local=HubCard(content,"本机读取","每项授权独立生效。关闭后取消当前游戏尚未完成的请求。");
            Toggle(local,"模型识别画面","影响模型看图和自动看图。窗口预览与手动标记仍可用。",policy.UseVision,b=>policy with{UseVision=b});
            Toggle(local,"读取游戏状态","只在连接匹配窗口后读取。还需在 API 接入中设置数据来源。",policy.ReadState,b=>policy with{ReadState=b});
            var external=HubCard(content,"外部模型","这里设置允许范围。使用时仍需连接服务并确认具体分享项。");
            Toggle(external,"允许外部问答","关闭后仅使用本机模型或攻略。",policy.External,b=>policy with{External=b});
            Toggle(external,"允许分享单帧画面","还需允许模型识别，并在聊天中选择附图。",policy.ShareImage,b=>policy with{ShareImage=b});
            Toggle(external,"允许分享状态","还需在本次连接中授权状态分享。",policy.ShareState,b=>policy with{ShareState=b});
            Toggle(external,"允许分享相关记忆","包括偏好、进度与技能。每次切换游戏后重新确认。",policy.ShareMemory,b=>policy with{ShareMemory=b});
        }
        else if(tab==2)
        {
            var data=HubCard(content,"知识来源","只使用匹配这款游戏的攻略包。原版数据与玩家建议分开管理。");
            Toggle(data,"使用攻略卡","关闭后不再向本地问答提供卡片或已关联的存档线索。",policy.Guides,b=>policy with{Guides=b});
            if (zero)
            {
                Toggle(data,"使用物品数据表","包含枪械、弹药、护甲、背包、药品和消耗品。",policy.Catalog,b=>policy with{Catalog=b});
                Toggle(data,"适用原版 1.5.2","启用改变数值或规则的 Mod 时请关闭。已知游戏构建不符时自动暂停原版资料。",policy.Vanilla,b=>policy with{Vanilla=b});
            }
            var packs=CompatibleGuides(title).ToArray();
            var choices=new List<string>{zero?"使用内置新手攻略":"跟随工坊中匹配的攻略"};
            choices.AddRange(packs.Select(p=>p.Name+"   ·   "+p.Version));
            int selected=Array.FindIndex(packs,x=>x.Id==policy.GuideId && x.Version==policy.GuideVersion)+1;
            if(selected==0 && policy.GuideId.Length>0) { selected=choices.Count;choices.Add("绑定的版本已缺失，请重新选择"); }
            var picker=new ComboBox { Margin=new(0,0,8,0),ItemsSource=choices,SelectedIndex=selected,Width=306,Height=36 };
            AutomationProperties.SetName(picker,"绑定攻略包");
            picker.SelectionChanged+=(_,_)=>{
                int index=picker.SelectedIndex;
                if(index<0||index>packs.Length||index==selected)return;
                var next=index==0?null:packs[index-1];
                if(Save(policy with {GuideId=next?.Id??"",GuideVersion=next?.Version??""})) selected=index;
                else picker.SelectedIndex=selected;
            };
            HubActions(data,picker,HubButton("导入与编辑攻略",ShowGuideLibrary,"Ghost"));
            if(pack!=null)
            {
                var search=HubCard(content,"浏览内置资料","可预览全部原版资料。检索结果只在本页面显示，不改变问答权限。");
                var input=HubInput(search,guidesOnly?"输入关键词，如“撤离”“地堡”":"输入关键词，如“绷带”“撤离”“护甲”","",64);
                var output=HubHint("");search.Children.Add(output);
                void Refresh()
                {
                    var list=pack.Search(input.Text,limit:6);
                    if(!string.IsNullOrWhiteSpace(input.Text) && list.Count<6 && FieldBook.Value is { } fields)
                    {
                        var more=fields.Items.Where(p=>p.Value.Name.Contains(input.Text.Trim(),StringComparison.OrdinalIgnoreCase) ||
                            p.Key.Equals(input.Text.Trim(),StringComparison.OrdinalIgnoreCase))
                            .Where(p=>!list.Any(line=>line.Contains("["+p.Key+"]"))).Take(6-list.Count)
                            .Select(p=>$"{p.Value.Name} · 每格 {p.Value.Stack} · 基础价值 {p.Value.Value}  [{p.Key}]");
                        list=list.Concat(more).ToList();
                    }
                    output.Text=list.Count==0?"没有匹配的条目。":string.Join("\n",list);
                }
                input.TextChanged+=(_,_)=>Refresh(); Refresh();
                var sources=HubCard(content,"来源与版本","在攻略资料库中按类型检索 B 站与图表记录。历史资料单独展示。");
                sources.Children.Add(HubHint("Steam 1782120   ·   构建 "+ZeroPack.Build+"   ·   来源清单保存在游戏包的 sources.json"));
            }
        }
        else if(zero && tab==4)
        {
            if(!guidesOnly) DrawStockPage(content);
        }
        else if(zero && tab==5)
        {
            if(FieldBook.Value is { } guide) ShowResearch(content,guide);
            else if(!guidesOnly) HubCard(content,"没有读到已编译资料","请核对游戏包中的 field-guide.json。");
        }
        else
        {
            var api=HubCard(content,"游戏状态接口","全局状态读取和本游戏权限同时开启后生效。只连接所选游戏窗口，不操作游戏。");
            var modes=new List<GameFeed>{GameFeed.Disabled,GameFeed.Inherit,GameFeed.Loopback};
            var choices=new List<string>{"关闭","沿用全局本机接口","指定本机端口"};
            if(zero) {modes.Add(GameFeed.ZeroLog);choices.Add("零希沃特只读日志 · 实验性");}
            var feed=new ComboBox {Width=263,Height=36,Margin=new(0,0,9,0),ItemsSource=choices,SelectedIndex=modes.IndexOf(policy.Feed)};
            AutomationProperties.SetName(feed,"游戏状态来源");
            var endpoint=new TextBox { Text=policy.Port.ToString(),Margin=new(0,0,9,0),Width=90,Height=36,MaxLength=5 };
            AutomationProperties.SetName(endpoint,"本机端口");
            var result=HubHint("");
            void Describe()
            {
                if (feed.SelectedIndex<0) return;
                var mode=modes[feed.SelectedIndex];
                endpoint.Visibility=mode==GameFeed.Loopback?Visibility.Visible:Visibility.Collapsed;
                result.Text=mode switch {
                    GameFeed.Disabled=>"不读取游戏状态。攻略和物品查询仍然可用。",
                    GameFeed.ZeroLog=>"仅用于已安装配套 Mod 的 VM 版。生命值和物品为独立插件。启用 Xunji Pickup 后去「库存与任务」开启局内提示。",
                    _=>"GET  127.0.0.1:"+(mode==GameFeed.Inherit?preferences.StatePort.ToString():endpoint.Text)+"/v1/state    ·    校验进程、时间和字段"
                };
            }
            feed.SelectionChanged+=(_,_)=>Describe();endpoint.TextChanged+=(_,_)=>Describe();
            HubActions(api,feed,endpoint,HubButton("应用接口",()=>{
                if (feed.SelectedIndex<0)return;
                var mode=modes[feed.SelectedIndex];
                int port=policy.Port;
                if(mode==GameFeed.Loopback && (!int.TryParse(endpoint.Text,out port)||port is <1024 or >65535))
                {Note.Text="请输入 1024 到 65535 之间的本机端口。";return;}
                if(Save(policy with{Feed=mode,Port=port})) { OpenCenter(title,3);Note.Text="接口已保存。"; }
            },"Primary"));
            api.Children.Add(result);Describe();
            var live=HubCard(content,"当前连接");
            string message=policy.Feed==GameFeed.Disabled?"本游戏接口已关闭。":!policy.ReadState?"请先在权限页允许读取游戏状态。":
                forceOffline?"离线启动已禁用状态接口。":stateApi==null || !routing.Enabled(ModelChannel.State)?"全局接口或状态通道已关闭。":
                !current || game==null?"等待连接这款游戏的窗口。":StateFor(tracking.Snapshot())?.Summary()??"没有匹配本局的新数据。请检查插件和游戏版本。";
            live.Children.Add(HubHint(message));
            HubActions(live,HubButton("刷新状态",()=>OpenCenter(title,3)),HubButton("本游戏权限",()=>OpenCenter(title,1)),
                HubButton("全局接口",()=>ShowPlay(this,new()),"Ghost"));
            var ai=HubCard(content,"问答模型 API",!policy.External?"外部问答已关闭，本游戏仅使用本机。":
                "当前偏好    "+(memories.For(title).Profile.Model is {Length:>0} modelName?modelName:"沿用全局模型")+"。凭据只在本次连接中使用。");
            HubActions(ai,HubButton("选择本游戏模型",()=>EditGameProfile(title)),HubButton("管理 AI 来源",()=>OpenRouting("AI 来源"),"Ghost"));
        }
    }
}
