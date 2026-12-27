using System.Text.Json;

namespace GameAgent.Session.Tests;

public sealed class ZeroInventoryBridgeTests
{
    private const string Body =
        """[["bandage",2,3,[["quest","starting_task",4],["craft","kit_1",2]],0,1],["quest_doc",0,1,[],1,0],["water",1,0,[],0,1]]""";
    private const string Batch = "[date] XJINV/1|4|0|1|3|3|" + Body + "\r\n";
    private static ZeroInventorySnapshot? Parse(string wire)=>ZeroInventoryBridge.Parse(wire,true,true,true);

    [Fact]
    public void AReportedTotalIsNotReducedOrConfusedWithCraftNeeds()
    {
        var snap = Assert.IsType<ZeroInventorySnapshot>(Parse(Batch));
        Assert.Equal(3,snap.StashPages);
        Assert.Equal(3,snap.Items.Count);
        var item = snap.Items[0];
        Assert.Equal("bandage",item.ItemId);
        Assert.Equal(2,item.Carried);
        Assert.Equal(3,item.Stash);
        Assert.True(item.CanSell);
        Assert.False(item.IsQuestItem);
        Assert.Collection(item.Needs!,
            n=>Assert.Equal(new ZeroItemNeed("quest","starting_task",4),n),
            n=>Assert.Equal(new ZeroItemNeed("craft","kit_1",2),n));
        Assert.Empty(snap.Items[1].Needs!);
        Assert.True(snap.Items[1].IsQuestItem);
        Assert.False(snap.Items[1].CanSell);
        Assert.Equal(0,snap.Items[2].Stash);
    }

    [Fact]
    public void ScopeHidesIdsCountsAndUnrequestedLinks()
    {
        var bag = ZeroInventoryBridge.Parse(Batch,true,false,false)!;
        Assert.Null(bag.StashPages);
        Assert.Equal(2,bag.Items.Count);
        Assert.DoesNotContain(bag.Items,i=>i.ItemId=="quest_doc");
        Assert.All(bag.Items,i=>{
            Assert.Null(i.Stash);
            Assert.Null(i.Needs);
            Assert.Null(i.IsQuestItem);
        });
        var box = ZeroInventoryBridge.Parse(Batch,false,true,true)!;
        Assert.Equal(3,box.StashPages);
        Assert.DoesNotContain(box.Items,i=>i.ItemId=="water");
        Assert.All(box.Items,i=>Assert.Null(i.Carried));
        Assert.Null(ZeroInventoryBridge.Parse(Batch,false,false,true));
    }

    [Fact]
    public void CanDistinguishAnEmptyAuthorizedCollectionFromOffline()
    {
        var empty=Parse("XJINV/1|3|0|1|1|0|[]\n");
        Assert.NotNull(empty);
        Assert.Empty(empty.Items);
        Assert.Null(Parse(""));
        Assert.Equal(3,Parse(Batch.Replace("2,3,","2.0,3.0,"))!.Items[0].Stash);
    }

    [Theory]
    [InlineData("XJINV/1","XJINV/2")]
    [InlineData("|0|1|","|1|1|")]
    [InlineData("|0|1|","|0|2|")]
    [InlineData("|3|3|","|0|3|")]
    [InlineData("|3|3|","|3|2|")]
    [InlineData("2,3,","0,0,")]
    [InlineData("2,3,","-1,3,")]
    [InlineData("2,3,","0.5,3,")]
    [InlineData("2,3,","null,3,")]
    [InlineData("water","bandage")]
    [InlineData("water","\\nnot-a-key")]
    [InlineData("water","x|trailing")]
    [InlineData("starting_task","extra words")]
    [InlineData("kit_1\",2","kit_1\",0")]
    [InlineData("\"craft\"","\"other\"")]
    [InlineData("[],1,0","[],1,2")]
    [InlineData("\r\n","")]
    [InlineData("\r\n","\ntrailing\n")]
    public void RejectBadFrames(string find,string replacement)
    {
        Assert.Null(Parse(Batch.Replace(find,replacement)));
    }

    [Fact]
    public void NoPartialPageOrCrossBatchAssembly()
    {
        var rows=Enumerable.Range(0,90).Select(n=>new object[]{"item_"+n,1,0,Array.Empty<string>(),0,1});
        var json=JsonSerializer.Serialize(rows);
        Assert.InRange(json.Length,1501,3000);
        string a="XJINV/1|9|0|2|7|90|"+json[..1500]+"\n";
        string b="XJINV/1|9|1|2|7|90|"+json[1500..]+"\n";
        Assert.Equal(90,Parse(a+b)!.Items.Count);
        Assert.Null(Parse(a));Assert.Null(Parse(b));Assert.Null(Parse(b+a));
        Assert.Null(Parse(a+b.Replace("|9|1|","|10|1|")));
        Assert.Null(Parse(a+b.Replace("|7|90|","|6|90|")));
        Assert.Null(Parse(a+b+Batch));
    }

    [Fact]
    public async Task NoReadForBadScopeDifferentGameOrRevokedRequest()
    {
        Assert.Null(await ZeroInventoryBridge.ReadAsync(1,"ZERO Sievert 2 Demo",true,true,true,default));
        Assert.Null(await ZeroInventoryBridge.ReadAsync(0,"ZERO Sievert",true,true,true,default));
        Assert.Null(await ZeroInventoryBridge.ReadAsync(1,"ZERO Sievert",false,false,true,default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>
            ZeroInventoryBridge.ReadAsync(1,"ZERO Sievert",true,true,true,new CancellationToken(true)));
    }

    [Fact]
    public async Task ReadsNewRowsOnlyAndRejectsTruncationCancellationAndTimeout()
    {
        string path=Path.GetTempFileName();
        try
        {
            File.WriteAllText(path,Batch.Replace("2,3,","7,6,"));
            var fresh=ZeroInventoryBridge.ReadAppendAsync(path,true,true,true,default);
            File.AppendAllText(path,Batch);
            Assert.Equal(2,(await fresh)!.Items[0].Carried);
            using var grant=new CancellationTokenSource();
            var revoked=ZeroInventoryBridge.ReadAppendAsync(path,true,true,true,grant.Token);
            grant.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>revoked);
            var rotated=ZeroInventoryBridge.ReadAppendAsync(path,true,true,true,default);
            File.WriteAllText(path,Batch);
            Assert.Null(await rotated);
            Assert.Null(await ZeroInventoryBridge.ReadAppendAsync(path,true,true,true,default));
            var huge=ZeroInventoryBridge.ReadAppendAsync(path,true,true,true,default);
            File.AppendAllText(path,new string('x',65537));
            Assert.Null(await huge);
        }
        finally { File.Delete(path); }
    }
}
