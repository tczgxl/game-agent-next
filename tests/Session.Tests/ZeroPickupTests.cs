namespace GameAgent.Session.Tests;

public class ZeroPickupTests
{
    static string Signal(int n,string kind="hello",int sid=1)=>$"time XJPICK/1|[{sid},{n},\"{kind}\",\"\",0,0,0,[],0,0]";
    const string Take="""XJPICK/1|[1,2,"take","smartphone",1.0,1,26,[["quest","daily_quest_2",1.0],["craft","tool",2]],0,1]""";
    const string Need="""XJPICK/1|[1,2,"need","smartphone",0,0,0,[["quest","daily_quest_2",1],["craft","tool",2]],0,0]""";
    static UseEntry Story(string id,string faction="",int count=1)=>new(id,id,"条件","中文表",[new("gps",count)],Faction:faction);
    static ZeroFieldGuide Guide()=>new(1,1782120,ZeroPack.Build,"1.5.2",new(){
        ["gps"]=new("定位器","barter",false,true,60,1),["smartphone"]=new("智能手机","barter",false,true,900,1),
        ["tool"]=new("建造套件: 工具2","upgrade_base_kit",false,false,300,1)},
        [new("table","table","手机","说明","https://example.org","作者","1.5.2","P1","reviewed",[],["smartphone"])])
        { Uses=new([Story("old"),Story("current"),Story("green","Green Army",2),Story("corp","Crimson Corporation",10)],
            [new("tool","工具2","历史","旧表",[new("gps",99)])])};
    static InventoryReview Stock(ZeroFieldGuide guide)
    {
        var progress=new QuestProgress(["current","daily_quest_2"],["old"],["tool"],"Green Army",true);
        return ZeroStock.Make(guide,DateTimeOffset.Now,"测试",new(),2,new(),new(),new(),new(){["smartphone"]=26,["gps"]=2},new(),
            [new("gps","current","story",1,null,"current"),new("smartphone","士兵工作 1","collect",1,null,"daily_quest_2")],
            ["current","士兵工作 1"],["建造套件: 工具2"],false,false,context:progress);
    }
    [Fact]
    public void FutureNeedsFilterCompletedAndOppositeBranchesAndOldRecipesNeverInflateCurrent()
    {
        var g=Guide();var report=Stock(g);var row=report.Rows.Single(r=>r.Id=="gps");
        Assert.Equal(1,row.CurrentNeed);Assert.Equal(2,row.FutureReserve);
        Assert.Equal(new[]{"green","tool"},row.Uses.Select(u=>u.Target));Assert.Contains("旧配方",row.Text);
        Assert.Contains("green",ZeroCompanion.Ask(g,report,"捡到定位器有什么用"));
        Assert.Contains("旧版参考",ZeroCompanion.Ask(g,report,"工具2需要什么材料？"));
    }
    [Fact]
    public void OfflinePickupDoesNotCountTheSaveTwice()
    {
        var g=Guide();var save=Stock(g);var f=PickupFrame.Parse(Take)!;
        var r=ZeroCompanion.Observe(g,save,f,simulated:true);
        Assert.Equal(1,r.CurrentNeed);Assert.Equal(23,r.Sell);
        var gps=ZeroCompanion.Observe(g,save,f with{Item="gps",Storage=2,Needs=[]},simulated:true);
        Assert.Equal(1,gps.CurrentNeed);Assert.Equal(2,gps.FutureReserve);
        Assert.Contains("旧配方",gps.Text);
    }
    [Fact]
    public void AScanReplacesTrackedOldRecipesAndNeverDoubleCounts()
    {
        var g=Guide();var r=Stock(g);
        var next=ZeroCompanion.MergeScan(g,r,[PickupFrame.Parse(Need)!]);
        var row=next.Rows.Single(r=>r.Id=="smartphone");
        Assert.Equal(3,row.CurrentNeed);Assert.Equal(21,row.Sell);Assert.Equal(2,row.Links.Length);
        Assert.DoesNotContain("旧配方",next.Rows.Single(r=>r.Id=="gps").Text);
        Assert.Contains("只做该项还差 0",ZeroCompanion.Ask(g,next,"工具2需要什么？"));
        Assert.Equal(23,r.Rows.Single(r=>r.Id=="smartphone").Sell);
        Assert.Throws<InvalidDataException>(()=>ZeroCompanion.MergeScan(g,r,[]));
    }
    [Fact]
    public void ReceivedQuantitiesReplaceOnlyThatItemAndRequireFullScope()
    {
        var g=Guide();var r=Stock(g);var f=PickupFrame.Parse(Take)!;
        var seen=ZeroCompanion.Observe(g,r,f);
        Assert.Equal(21,seen.Sell);Assert.Equal(3,seen.CurrentNeed);Assert.Equal(1,seen.Bag);
        Assert.Contains("留 5",ZeroCompanion.Hint(seen,1));
        Assert.Equal(0,ZeroCompanion.Observe(g,r,f with{Sellable=false}).Sell);
        Assert.Equal(0,ZeroCompanion.Observe(g,r,f with{Protected=true}).Sell);
        Assert.Equal(0,ZeroCompanion.Observe(g,r,f with{Storage=12}).Sell);
        Assert.Throws<InvalidDataException>(()=>ZeroCompanion.Observe(g,r with{Access=new(true,false,true)},f));
        Assert.Throws<InvalidDataException>(()=>ZeroCompanion.MergeScan(g,r with{Access=new(true,true,false)},[PickupFrame.Parse(Need)!]));
    }
    [Theory]
    [InlineData("1.0,1,26","1.5,1,26")]
    [InlineData("1.0,1,26","0,1,26")]
    [InlineData("1.0,1,26","1,-1,26")]
    [InlineData("1.0,1,26","1,1,1000001")]
    [InlineData("smartphone","../unknown")]
    [InlineData("quest","exec")]
    [InlineData("take","stop")]
    [InlineData("tool","")]
    public void RejectBadFrames(string before,string after)=>Assert.Null(PickupFrame.Parse(Take.Replace(before,after)));
    [Fact]
    public void ScanMustHaveBeginningEndAndContinuousSequence()
    {
        var s=new PickupSequence();
        Assert.Null(s.Read(Need,1)?.Scan);s.Read(Signal(1,"scan"),2);s.Read(Need,3);s.Read(Signal(3,"beat"),4);
        Assert.Single(s.Read(Signal(4,"done"),5)!.Scan!);
        s.Read(Signal(1,"scan"),6);s.Read(Need,7);
        Assert.Null(s.Read(Signal(4,"done"),8)!.Scan);
        s.Read(Signal(1,"scan"),9);s.Read(Need,10);s.Read(Signal(3,"stop"),11);
        Assert.Null(s.Read(Signal(4,"done"),12)!.Scan);
    }
    [Fact]
    public void DuplicateTimeoutAndSessionSwitchClearOldEvent()
    {
        var s=new PickupSequence();s.Read(Signal(1),0);
        Assert.NotNull(s.Read(Take,200)!.Take);Assert.True(s.Read(Take,210)!.Reset);Assert.False(s.Listening);
        s.Read(Signal(1),300);Assert.True(s.Expire(4000)!.Reset);Assert.Null(s.Read(Take,4001)!.Take);
        s.Read(Signal(1),4010);Assert.True(s.Read(Signal(2,"beat",2),4020)!.Reset);
        s.Read(Signal(1,"beat"),5000);Assert.NotNull(s.Read(Take,5010)!.Take);
    }
    [Fact]
    public void TailIgnoresStoredEventsAndWaitsForCompleteLine()
    {
        var root=Directory.CreateTempSubdirectory("xj-test-");
        var dir=root.CreateSubdirectory("mod_logs");var file=Path.Combine(dir.FullName,"xunji.pickup.log");
        try
        {
            File.WriteAllText(file,Signal(1)+"\n"+Take+"\n");
            using var tail=new ZeroPickupStream(root.FullName,0,default);
            long now=Environment.TickCount64;
            Assert.Empty(tail.ReadTail(now));
            File.AppendAllText(file,Signal(1)+"\n"+Take[..20]);
            Assert.Null(Assert.Single(tail.ReadTail(now+10)).Take);
            File.AppendAllText(file,Take[20..]+"\n");
            Assert.NotNull(Assert.Single(tail.ReadTail(now+20)).Take);
            Assert.Empty(tail.ReadTail(now+30));
            File.WriteAllText(file,"");
            Assert.True(Assert.Single(tail.ReadTail(now+40)).Reset);
        }
        finally{File.Delete(file);dir.Delete();root.Delete();}
    }
}
