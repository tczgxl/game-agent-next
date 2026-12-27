namespace GameAgent.Session.Tests;

public sealed class GameProfileTests : IDisposable
{
    private readonly DirectoryInfo folder=Directory.CreateTempSubdirectory("xunji-profiles-");
    private PlayerMemory Open() => new(folder.FullName);

    [Fact]
    public void InheritEachFieldAndReuseExistingBookEncryption()
    {
        var m=Open();
        m.SetProfile(null,new("Brief","Observer","Suggest one step"));
        m.SetProfile("valley",new("Calm","","Private recommendation","local"));
        m.Save("valley","player","note",5);
        var other=Open();
        var actual=other.For("Valley").Profile.Resolve(other.Defaults);
        Assert.Equal("Observer",actual.Persona);
        Assert.Equal("Calm",actual.Style);
        Assert.Equal("Private recommendation",actual.Prompt);
        Assert.Equal("Brief",other.For("race").Profile.Resolve(other.Defaults).Style);
        Assert.Equal("",other.For("race").Profile.Model);
        Assert.DoesNotContain("Private recommendation",File.ReadAllText(Path.Combine(folder.FullName,"player-memory.dat")));
        m.Forget("valley");
        Assert.Equal(other.Defaults,other.For("valley").Profile.Resolve(other.Defaults));
    }

    [Fact]
    public void SessionsAccumulateAcrossFlushesButZeroLimitClearsActivity()
    {
        var p=Open();
        p.SetGoal("A","go north");
        p.SetGoal("A","",true);
        p.SetGoal("A","",true);
        p.SetProgress("A","At gate");
        p.AddPlayTime("A",80000,true);
        p.AddPlayTime("A",23000,false);
        p.AddPlayTime("A",0,true);
        p.AddPlayTime("B",6000,true);
        var a=Open().For("A").History;
        Assert.Equal(103000,a.Milliseconds); Assert.Equal(1,a.Sessions);
        Assert.Equal(1,a.CompletedGoals); Assert.NotNull(a.LastPlayed);
        Assert.Equal(6000,p.For("B").History.Milliseconds);
        p.Save("A","","",0); p.AddPlayTime("A",2000,true);
        Assert.Equal(new PlayHistory {Progress="At gate"},p.For("A").History);
        p.Remember("B","What next?","Turn right.");
        Assert.NotNull(p.For("B").Turns.Single().At);
    }

    [Fact]
    public void DontPersistInvalidPromptsOrAccidentalCredentials()
    {
        var p=Open();
        Assert.Throws<ArgumentException>(()=>p.SetProfile(null,new(Prompt:"Authorization: Bearer testvalue")));
        Assert.Throws<ArgumentException>(()=>p.SetProfile("A",new(Prompt:new string('a',901))));
        Assert.Throws<ArgumentException>(()=>p.SetProgress("A","api_key=do-not-record"));
        Assert.Empty(p.Games);
    }

    public void Dispose()=>folder.Delete(true);
}
