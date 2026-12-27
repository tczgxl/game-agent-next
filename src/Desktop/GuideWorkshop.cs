using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using GameAgent.Session;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private string ResearchFile => Path.Combine(dataRoot,"zero-1782120-notes.json");
    private static readonly JsonSerializerOptions NotesFormat=new(){ PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        RespectNullableAnnotations=true,RespectRequiredConstructorParameters=true,AllowDuplicateProperties=false,MaxDepth=6};
    private FieldCard[]? myNotes;
    private static FieldCard[] ReadResearch(string path)
    {
        if(new FileInfo(path) is not {Exists:true,Length:>1 and <4_000_000})throw new InvalidDataException();
        var notes=JsonSerializer.Deserialize<FieldCard[]>(File.ReadAllBytes(path),NotesFormat);
        if(notes==null || notes.Length>1200 || notes.Any(c=>c==null || c.Title.Length is 0 or >150 ||
            c.Answer.Length is 0 or >1600 || c.Author.Length is 0 or >160 || c.Locator.Length is 0 or >450 ||
            c.Keywords==null || c.Keywords.Any(k=>string.IsNullOrWhiteSpace(k) || k.Length>110) ||
            c.Items==null || c.Items.Any(k=>string.IsNullOrWhiteSpace(k) || k.Length>120) ||
            c.Kind is not ("gun" or "route" or "chart" or "table") || c.Status is not ("reviewed" or "historical" or "candidate") ||
            c.Status=="reviewed" && c.Version!="1.5.2" || !Uri.TryCreate(c.Url,UriKind.Absolute,out var url) || url.Scheme!="https"))
            throw new InvalidDataException();
        return notes;
    }
    private ZeroFieldGuide Research(ZeroFieldGuide source)
    {
        if(myNotes==null)
        {
            try {myNotes=File.Exists(ResearchFile)?ReadResearch(ResearchFile):[];}
            catch(Exception e) when(e is InvalidDataException or JsonException or IOException or UnauthorizedAccessException)
            { return source; }
        }
        return myNotes.Length==0?source:source with{Cards=[..myNotes,..source.Cards]};
    }
    private void ShowResearch(Panel host,ZeroFieldGuide source)
    {
        var book=Research(source);
        var box=HubCard(host,"攻略资料库",$"{book.Cards.Count(c=>c.Status=="reviewed")} 条已核对   ·   {book.Cards.Count(c=>c.Status=="historical")} 条历史资料   ·   {book.Cards.Count(c=>c.Status=="candidate")} 条待核   ·   {book.Items.Count} 条物品索引");
        var search=new DockPanel{Margin=new(0,12,0,0)};box.Children.Add(search);
        var filter=new ComboBox {Width=132,Height=36,ItemsSource=new[]{"已核对","枪械","流程","一图流","统计表","历史参考","待核实","我的资料"},SelectedIndex=0};
        MarketDock(search,filter,Dock.Left,new(0,0,8,0));
        var input=new TextBox{Height=36, MaxLength=100,ToolTip="按物品、任务、攻略关键词查找"};
        AutomationProperties.SetName(input,"搜索攻略资料");
        search.Children.Add(input);
        var results=new StackPanel();
        var edit=new StackPanel{Visibility=Visibility.Collapsed};
        var type=new ComboBox{Width=125,Height=36,ItemsSource=new[]{"枪械","流程","一图流","统计表"},SelectedIndex=1};
        var status=new ComboBox{Width=160,Height=36,Margin=new(8,0,0,0),ItemsSource=new[]{"待核实","历史参考","已核对 1.5.2"},SelectedIndex=0};
        HubActions(edit,type,status);
        var title=HubInput(edit,"标题","",150);
        var tags=HubInput(edit,"关键词，用逗号分隔","",250);
        var sourceUrl=HubInput(edit,"来源链接（HTTPS）","",600);
        var who=HubInput(edit,"作者","",80);
        var where=HubInput(edit,"分 P 与时间、图表行号或其他定位依据","",220);
        var version=HubInput(edit,"适用版本","1.5.2",40);
        var content=HubInput(edit,"用自己的话写结论、条件与例外。保存前请核对原文。","",1000,89);
        void Update(FieldCard[] notes)
        {
            if(myNotes==null){ Note.Text="个人资料文件异常，为避免覆盖已停止写入。";return; }
            if(!MarketWrite(()=>{
                string temp=ResearchFile+"."+Guid.NewGuid().ToString("N")+".tmp";
                try{
                    File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(notes,NotesFormat));ReadResearch(temp);
                    File.Move(temp,ResearchFile,true);
                } finally {if(File.Exists(temp))File.Delete(temp);}
            },out var message)){Note.Text=message;return;}
            myNotes=notes;book=Research(source);OpenCenter(GameCenterStore.Zero,5);Note.Text="本机资料已更新。";
        }
        HubActions(edit,HubButton("保存本机记录",()=>{
            var words=tags.Text.Split([',','，','、','|'],StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
            if(words.Length==0 || !Uri.TryCreate(sourceUrl.Text.Trim(),UriKind.Absolute,out var link) || link.Scheme!="https" ||
                new[]{title,who,where,version,content}.Any(t=>string.IsNullOrWhiteSpace(t.Text)) ||
                status.SelectedIndex==2 && version.Text.Trim()!="1.5.2")
            {Note.Text="请补全内容。当前版已核对记录的版本必须为 1.5.2。";return;}
            string[] kinds=["gun","route","chart","table"], states=["candidate","historical","reviewed"];
            var card=new FieldCard("local-"+Guid.NewGuid().ToString("N"),kinds[type.SelectedIndex],title.Text.Trim(),content.Text.Trim(),
                sourceUrl.Text.Trim(),who.Text.Trim(),version.Text.Trim(),where.Text.Trim(),states[status.SelectedIndex],words,[]);
            Update([card,..myNotes??[]]);
        },"Primary"));
        HubActions(box,HubButton("＋ 整理攻略",()=>{edit.Visibility=edit.IsVisible?Visibility.Collapsed:Visibility.Visible;}),
            HubButton("查看仓库一图流",()=>{
                var file=Path.Combine(AppContext.BaseDirectory,"packs","game-center","steam-1782120","仓库去留一图流.html");
                if(!File.Exists(file)) {Note.Text="未找到本机图表。";return;}
                try {System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file){UseShellExecute=true});}
                catch(Exception e) when(e is System.ComponentModel.Win32Exception or InvalidOperationException){ Note.Text="无法打开图表。"; }
            },"Ghost"));
        box.Children.Add(HubHint("聊天可以问「查攻略 智能手机」。历史内容单独列出，待核实的条目只供查看。"));
        box.Children.Add(edit);box.Children.Add(results);
        int limit=8;
        void Refresh()
        {
            results.Children.Clear();
            var list=book.Find(input.Text,true).Where(c=>filter.SelectedIndex switch{
                0=>c.Status=="reviewed",5=>c.Status=="historical",6=>c.Status=="candidate",
                7=>c.Id.StartsWith("local-"),_=>c.Label==filter.SelectedItem as string && c.Status=="reviewed"}).ToArray();
            if(list.Length==0)results.Children.Add(HubHint("此分类没有匹配的资料。"));
            foreach(var item in list.Take(limit))
            {
                var body=new StackPanel();
                body.Children.Add(CenterText(item.Label+"   /   "+item.Title+"    ·    "+item.Scope,14,true));
                body.Children.Add(HubHint(item.Answer));
                body.Children.Add(HubHint(item.Citation));
                var line=HubActions(body,HubButton("复制原文链接",()=>{
                    try{ Clipboard.SetText(item.Url);Note.Text="来源链接已复制。"; }
                    catch(System.Runtime.InteropServices.COMException){Note.Text="剪贴板被占用。";}
                },"Ghost"));
                if(item.Id.StartsWith("local-"))line.Children.Add(HubButton("移除本条",()=>{
                    if(Confirm("移除这条本机整理记录吗？")) Update((myNotes??[]).Where(c=>c.Id!=item.Id).ToArray());
                },"Ghost"));
                results.Children.Add(CenterLine(body));
            }
            if(list.Length>limit)HubActions(results,HubButton("显示更多",()=>{limit+=12;Refresh();}));
        }
        input.TextChanged+=(_,_)=>{limit=8;Refresh();};
        filter.SelectionChanged+=(_,_)=>{limit=8;Refresh();};
        Refresh();
    }
}
