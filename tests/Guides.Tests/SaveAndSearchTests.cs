using System.Text;
using GameAgent.Guides;

namespace Guides.Tests;

public sealed class SaveAndSearchTests
{
    [Fact]
    public void ReadsOnlyRevealedFactsWithoutChangingTheSave()
    {
        string path = Path.GetTempFileName();
        try
        {
            const string save = """
            {"shipLogFactSaves":{
                "S_SUNSTATION_X1":{"id":"S_SUNSTATION_X1","revealOrder":0,"read":false},
                "CT_CHERT_X1":{"id":"CT_CHERT_X1","revealOrder":121,"read":true},
                "LOCKED":{"id":"LOCKED","revealOrder":-1},
                "MISSING":{"id":"MISSING"},
                "MISMATCH":{"id":"WRONG","revealOrder":4},
                "BAD VALUE":{"id":"BAD VALUE","revealOrder":2}
            },"name":"personal","otherFacts":["ignore"]}
            """;
            File.WriteAllText(path, save, Encoding.UTF8);
            byte[] original = File.ReadAllBytes(path);
            using var open = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var facts = SaveReader.ReadFacts(path);
            Assert.True(facts.SetEquals(["S_SUNSTATION_X1", "CT_CHERT_X1"]));
            Assert.Equal(["CT_CHERT_X1","S_SUNSTATION_X1"],SaveReader.ReadProgress(path));
            Assert.Equal(original, File.ReadAllBytes(path));
        }
        finally { File.Delete(path); }
        Assert.Empty(SaveReader.ReadFacts(path));
    }

    [Theory]
    [InlineData("not a save")]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"shipLogFactSaves":[1,2]}""")]
    [InlineData("""{"shipLogFactSaves":{"A":{"id":"A","revealOrder":1}},"duplicate":1,"duplicate":2}""")]
    [InlineData("""{"shipLogFactSaves":{"A":{"id":"A","revealOrder":1}}""")]
    public void UnknownOrBrokenFormatsAreIgnored(string data)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, data);
            Assert.Empty(SaveReader.ReadFacts(path));
        }
        finally { File.Delete(path); }
    }

    private static GuidePack Demo()
    {
        var original = new GuideEntry("A", "演示", ["星空入口"], "提示", "答案", ["入口"]);
        return new GuidePack("test", "Test", "Game", "Tester", "1",
            [original, original with { Id = "B", RequiredFacts = ["F1", "F2"] }]);
    }

    [Fact]
    public void FiltersByAllRequiredFactsOnlyWhenSaveIsAvailable()
    {
        using var repository = new GuideRepository();
        repository.Load(Demo());
        Assert.Equal(2, repository.Search("星空入口").Count);
        Assert.Equal(2, repository.Search("星空入口", new HashSet<string>()).Count);
        Assert.Equal(2, repository.Search("星空入口", new HashSet<string> { "F1", "F2" }).Count);
        Assert.Equal("A", Assert.Single(repository.Search("星空入口", new HashSet<string> { "F1" })).Entry.Id);
        Assert.Equal("A", Assert.Single(repository.Search("星空入口", limit: 1)).Entry.Id);
        Assert.Empty(repository.Search("星空入口", limit: 0));
        Assert.Empty(repository.Search(new string('a', 257)));
    }

    [Fact]
    public void LoadingNewPackReplacesOldIndexAndRejectsInvalidReplacement()
    {
        using var repository = new GuideRepository();
        var original = Demo();
        repository.Load(original);
        original.Entries[0].Questions[0] = "修改";
        var hit = repository.Search("星空入口")[0];
        Assert.Equal("星空入口", hit.Entry.Questions[0]);
        hit.Entry.Questions[0] = "修改";
        Assert.Throws<InvalidDataException>(() => repository.Load(original with { Entries = [] }));
        Assert.Equal("星空入口", repository.Search("星空入口")[0].Entry.Questions[0]);
        repository.Load(original with { Entries = [original.Entries[0] with { Keywords = [] }] });
        Assert.Empty(repository.Search("星空入口"));
        Assert.Equal(1, Assert.Single(repository.Search("修改")).Score);
    }
}
