using System.Text;
using System.Text.Json;

namespace GameAgent.Session.Tests;

public class ZeroSaveTests
{
    private static readonly DateTimeOffset Stamp = DateTimeOffset.Parse("2026-11-30T10:03:05Z");
    private static FieldCard Card(string id,string status,string name,string[] items) =>
        new(id,"table",name,"参考 "+name,"https://example.org/guide","作者","1.5.2","位置 1",status,[name],items);
    private static readonly ZeroFieldGuide Guide = new(1,1782120,ZeroPack.Build,"1.5.2",new() {
        ["wristwatch"]=new("手表","barter",false,true,125,1),
        ["bandage"]=new("绷带","medication",false,true,50,4),
        ["specimen"]=new("样本","documents",true,true,1,1),
        ["safe"]=new("保险箱","barter",false,false,1,1),
        ["armour"]=new("护甲","armor",false,true,1,1),
        ["base_infirmary_3"]=new("医务室三级","upgrade_base_kit",false,true,1,1),
        ["med_part"]=new("敷料","barter",false,true,1,2)
    },[Card("verified","reviewed","手表",["wristwatch"]),
       Card("loot-venom-med","historical","医务室",["med_part"]),Card("waiting","candidate","戒指",[])]);
    private const string Fixture="""
    {"format":"json","version_major":1,"version_minor":5,"version_patch":2,"data":{
      "general":{"mods":{"enabled":[]},"tracking":{"items":{"base_infirmary_3":true,"unused":false}},
       "daily quests":{"generated":[{"id":"daily_quest_0","objective":[
          {"type":"kill","amount_max":1},{"type":"collect","item":"wristwatch","amount_max":4},
          {"type":"collect","item_id":"bandage","amount_max":7}]}]},
       "quest":{"0":{"state":"active","id":"daily_quest_0","amount_now":[1,2]},
                "1":{"state":"complete","id":"daily_quest_8"},"count":1}},
      "pre_raid":{"Inventory":{"items":[{"item":"bandage","quantity":3,"placement":"player inventory"},
        {"item":"bandage","quantity":1,"placement":"quick slot 1"},
        {"item":"armour","quantity":1,"placement":"armor slot"}]}},
      "chest":{"Storage":{"slot now":2},
        "chest_0":{"items":[{"item":"wristwatch","quantity":5},{"item":"safe","quantity":1},{"item":"med_part","quantity":3}]},
        "chest_1":{"items":[{"item":"wristwatch","quantity":4},{"item":"specimen","quantity":1}]},
        "chest_2":{"items":[{"item":"wristwatch","quantity":90}]}}}}
    """;
    private static InventoryReview Load(string data=Fixture,GoodsPolicy? access=null,ZeroFieldGuide? guide=null) =>
        ZeroSaveReader.Parse(Encoding.UTF8.GetBytes(data),Stamp,guide??Guide,access??new());
    private static StockRow Row(InventoryReview r,string key)=>Assert.Single(r.Rows,x=>x.Id==key);

    [Fact]
    public void OneSnapshotCountsQuickSlotsOnlyOnceAndExcludesLockedPages()
    {
        var r=Load();
        Assert.Equal(Stamp,r.AsOf);Assert.Equal(2,r.Pages);
        Assert.Equal(4,Row(r,"bandage").Bag); Assert.Equal(1,Row(r,"bandage").Quick);
        Assert.Equal(0,Row(r,"armour").Bag); Assert.Equal(1,Row(r,"armour").Equipped);
        var watch=Row(r,"wristwatch");
        Assert.Equal(9,watch.Stash);Assert.Equal(new[]{1,2},watch.Pages);
        Assert.Equal(3,watch.Sell);
        Assert.Equal(0,Row(r,"safe").Sell);Assert.Equal(0,Row(r,"specimen").Sell);
        Assert.Equal("保护",Row(r,"armour").Advice);
        Assert.Contains(r.Stamp,r.Reply("手表能卖吗")!);
    }
    [Fact]
    public void ActiveDailyObjectiveKeepsItsOriginalIndexAndMissingProgressIsUnknown()
    {
        var r=Load();
        Assert.Single(r.Quests);Assert.Equal(2,r.Links.Length);
        var link=Assert.Single(r.Links,l=>l.ItemId=="wristwatch");
        Assert.Equal(4,link.Amount);Assert.Equal(2,link.Progress);
        Assert.Null(Assert.Single(r.Links,l=>l.ItemId=="bandage").Progress);
        Assert.Equal("任务保留",Row(r,"bandage").Advice);
        Assert.Equal("医务室三级",Assert.Single(r.Plans));
        Assert.Equal("建议留",Row(r,"med_part").Advice);
        Assert.DoesNotContain("unused",r.Reply("跟踪计划")!);
    }
    [Fact]
    public void DeniedCollectionsAreSkippedEvenIfMalformed()
    {
        var bag=Load(Fixture.Replace("\"chest\":","\"other\":").Replace("\"quest\":","\"other\":"),new(true,false,false));
        Assert.Null(bag.Pages);Assert.Empty(bag.Plans);Assert.Empty(bag.Links);
        Assert.DoesNotContain(bag.Rows,x=>x.Id=="wristwatch");
        Assert.All(bag.Rows,x=>{Assert.Null(x.Stash);Assert.Empty(x.Pages);Assert.Equal(0,x.Sell);});
        var stash=Load(Fixture.Replace("pre_raid","hidden"),new(false,true,false));
        Assert.DoesNotContain(stash.Rows,x=>x.Id=="armour");
        Assert.All(stash.Rows,x=>{Assert.Null(x.Bag);Assert.Null(x.Quick);Assert.Null(x.Equipped);Assert.Equal(0,x.Sell);});
        Assert.Empty(Load(Fixture,new(false,false,false)).Rows);
    }
    [Fact]
    public void MissingObjectiveModConflictOrHiddenTasksPreventsSale()
    {
        Assert.Equal(0,Row(Load(Fixture.Replace("\"generated\":[{\"id\":\"daily_quest_0\"","\"generated\":[{\"id\":\"daily_quest_6\"")),"wristwatch").Sell);
        var modded=Load(Fixture.Replace("\"enabled\":[]","\"enabled\":[\"other\"]"));
        Assert.True(modded.OtherMods);Assert.Equal(0,Row(modded,"wristwatch").Sell);
        Assert.Equal(0,Row(Load(Fixture,new(true,true,false)),"wristwatch").Sell);
        Assert.Equal(0,Row(Load(guide:Guide with{Cards=[]}),"wristwatch").Sell);
    }
    [Theory]
    [InlineData("\"quantity\":5","\"quantity\":-1")]
    [InlineData("\"quantity\":5","\"quantity\":0.25")]
    [InlineData("\"slot now\":2","\"slot now\":0")]
    [InlineData("\"slot now\":2","\"slot now\":256")]
    [InlineData("\"version_patch\":2","\"version_patch\":3")]
    public void RejectImpossibleCountsOrSaveVersions(string before,string after) =>
        Assert.Throws<InvalidDataException>(()=>Load(Fixture.Replace(before,after)));

    [Fact]
    public void BadJsonAndMissingPagesCannotBecomeEmptyInventory()
    {
        Assert.ThrowsAny<JsonException>(()=>Load(Fixture[..^4]));
        Assert.ThrowsAny<JsonException>(()=>Load(Fixture.Replace("\"slot now\":2","\"slot now\":2,\"slot now\":1")));
        var ex=Record.Exception(()=>Load(Fixture.Replace("chest_1","missing")));
        Assert.True(ex is KeyNotFoundException or InvalidDataException);
    }
    [Fact]
    public void HistoricalAndCandidateCardsCannotParticipateInStandardAnswers()
    {
        Assert.DoesNotContain("参考 医务室",Guide.SearchAnswer("查攻略 医务室")!);
        Assert.Contains("参考 医务室",Guide.SearchAnswer("查旧攻略 医务室")!);
        Assert.DoesNotContain("参考 戒指",Guide.SearchAnswer("查攻略 戒指")!);
        Assert.Contains("参考 手表",Guide.SearchAnswer("查资料 手表")!);
        Assert.Null(Guide.SearchAnswer("普通提问"));
    }
    [Fact]
    public void LiveDataKeepsRecipeAndQuestTotalsSeparate()
    {
        var live=new ZeroInventorySnapshot(Stamp,2,[
            new ZeroInventoryItem("wristwatch",1,10,[new("quest","daily_quest_0",3),new("craft","base_infirmary_3",2)])
                {CanSell=true,IsQuestItem=false}]);
        var r=ZeroStock.FromLog(Guide,live,new());
        Assert.Equal(Stamp,r.AsOf);Assert.Equal(2,r.Links.Length);
        Assert.All(r.Links,l=>Assert.Null(l.Progress));
        Assert.Null(Row(r,"wristwatch").Quick);
        Assert.Equal(3,Row(r,"wristwatch").Sell);
        Assert.Equal("医务室三级",Assert.Single(r.Plans));
        var partial=live with{Items=[live.Items[0] with{Needs=null}]};
        Assert.Equal(0,Row(ZeroStock.FromLog(Guide,partial,new()),"wristwatch").Sell);
    }
    [Fact]
    public void ReducedLiveAccessCannotReExposeHiddenRowsOrMakeUnknownCountsZero()
    {
        var live=new ZeroInventorySnapshot(Stamp,3,[
            new ZeroInventoryItem("bandage",1,null,null){CanSell=true},
            new ZeroInventoryItem("wristwatch",0,10,[new("quest","daily_quest_0",3)]){CanSell=true}]);
        var reduced=ZeroStock.FromLog(Guide,live,new(true,false,true));
        Assert.Equal("bandage",Assert.Single(reduced.Rows).Id);
        Assert.Empty(reduced.Quests);Assert.Empty(reduced.Links);
        Assert.Null(reduced.Pages);
        Assert.Null(Row(ZeroStock.FromLog(Guide,live,new()),"bandage").Stash);
    }
    [Fact]
    public void UnresolvedRegularQuestOrTrackedPlanCannotAuthorizeASale()
    {
        var ordinary=Load(Fixture.Replace("daily_quest_0","unknown_regular_task"));
        Assert.Equal(0,Row(ordinary,"wristwatch").Sell);
        var cards=Guide.Cards.Select(c=>c.Id=="loot-venom-med"?c with{Items=["wristwatch"]}:c).ToArray();
        Assert.Equal(0,Row(Load(guide:Guide with{Cards=cards}),"wristwatch").Sell);
    }
    [Fact]
    public void TemporarySyntheticSaveUsesItsFileTimeAndRejectsFutureOrBackup()
    {
        var folder=Directory.CreateTempSubdirectory("zero-synthetic-");
        string path=Path.Combine(folder.FullName,"save_shared_42.dat");
        try
        {
            File.WriteAllText(path,Fixture);
            File.SetLastWriteTimeUtc(path,Stamp.UtcDateTime);
            Assert.Equal(Stamp,ZeroSaveReader.Read(path,Guide,new()).AsOf);
            Assert.False(ZeroSaveReader.IsSlot(path+".bak"));
            File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddMinutes(10));
            Assert.Throws<InvalidDataException>(()=>ZeroSaveReader.Read(path,Guide,new()));
        }
        finally{File.Delete(path);folder.Delete();}
    }
}
