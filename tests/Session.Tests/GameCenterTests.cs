using GameAgent.Session;

namespace GameAgent.Tests;

public class GameCenterTests : IDisposable
{
    private readonly string folder=Path.Combine(Path.GetTempPath(),"center-"+Guid.NewGuid().ToString("N"));
    public void Dispose(){if(Directory.Exists(folder)) Directory.Delete(folder,true);}

    [Theory]
    [InlineData("ZERO Sievert")]
    [InlineData("ZERO Sievert.exe")]
    [InlineData("零西沃特")]
    [InlineData("零希沃特")]
    public void SameGameDifferentLaunchers(string alias)
    {
        new GameCenterStore(folder).Save(alias,GamePolicy.Defaults(alias) with {Port=41111,Feed=GameFeed.ZeroLog});
        var loaded=new GameCenterStore(folder);
        Assert.Equal(41111,loaded.For("ZERO Sievert").Port);
        Assert.False(loaded.For("零希沃特").External);
        Assert.Equal(GameFeed.Inherit,loaded.For("ZERO Sievert 2 Demo").Feed);
        Assert.True(loaded.For("星际拓荒").External);
        Assert.Single(loaded.Games);
    }
    [Fact]
    public void RequiresAllGrants()
    {
        var p=new GamePolicy(Feed:GameFeed.ZeroLog);
        Assert.True(p.AllowsFeed("ZERO Sievert",false,true,true));
        Assert.False(p.AllowsFeed("ZERO Sievert",true,true,true));
        Assert.False(p.AllowsFeed("ZERO Sievert",false,false,true));
        Assert.False(p.AllowsFeed("ZERO Sievert",false,true,false));
        Assert.False(p.AllowsFeed("ZERO Sievert 2 Demo",false,true,true));
        Assert.False((p with{ ReadState=false }).AllowsFeed("ZERO Sievert",false,true,true));
        Assert.False((p with{ Feed=GameFeed.Disabled }).AllowsFeed("ZERO Sievert",false,true,true));
    }
    [Fact]
    public void RejectBadSettingsAndPreservePrevious()
    {
        var store=new GameCenterStore(folder);
        var p=new GamePolicy(Feed:GameFeed.Loopback,Port:45001);
        store.Save("A",p);
        Assert.Throws<ArgumentException>(()=>store.Save("A",p with{ Port=80 }));
        Assert.Throws<ArgumentException>(()=>store.Save("A",p with{ Feed=GameFeed.ZeroLog }));
        Assert.Equal(p,new GameCenterStore(folder).For("A"));
        var path=Path.Combine(folder,"game-center.v1.json");
        File.WriteAllText(path,"{}");
        var corrupt=new GameCenterStore(folder);
        Assert.False(corrupt.Readable);
        Assert.False(corrupt.For("A").External);
        Assert.Throws<InvalidDataException>(()=>corrupt.Save("A",p));
        Assert.Equal("{}",File.ReadAllText(path));
        File.WriteAllText(path,"""{"Version":1,"Games":[{"Name":"ZERO Sievert","Policy":{}}]}""");
        Assert.False(new GameCenterStore(folder).For("零希沃特").External);
    }
}
