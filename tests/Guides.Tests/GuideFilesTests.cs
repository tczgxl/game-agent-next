using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using GameAgent.Guides;

namespace Guides.Tests;

public sealed class GuideFilesTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("guide-tests-");
    private string ArchivePath => Path.Combine(_directory.FullName, "demo.gamepack");
    private static readonly GuideEntry Entry = new("ladder", "树上的梯子", ["梯子在哪里"], "瞧瞧树枝。", "沿树干往上爬。",
        ["梯子"], ["TREE_X1"], [0.25, 0.5, 0.5, 0.5]);
    private static readonly GuidePack Pack = new("demo", "试验", "示例游戏", "星星", "1.2.3", [Entry]);

    [Fact]
    public void ExportsOnlyTextWithMetadataAndValidDigest()
    {
        GuideFiles.Write(Pack, ArchivePath);
        var result = GuideFiles.Read(ArchivePath);
        Assert.Equal(Pack.Author, result.Author);
        Assert.Equal(Pack.Version, result.Version);
        var entry = Assert.Single(result.Entries);
        Assert.Equal(Entry.Questions, entry.Questions);
        Assert.Equal(Entry.Answer, entry.Answer);
        Assert.Equal(Entry.RequiredFacts, entry.RequiredFacts);
        Assert.Equal(Entry.Region, entry.Region);
        Assert.Null(entry.Clue);
        Assert.Null(entry.Chapter);
        using var zip = ZipFile.OpenRead(ArchivePath);
        Assert.Equal(["guide.json", "manifest.json"], zip.Entries.Select(e => e.FullName).Order().ToArray());
        using var metadata = zip.GetEntry("manifest.json")!.Open();
        var manifest = JsonNode.Parse(metadata)!;
        Assert.Equal("CC-BY-SA-4.0", (string?)manifest["license"]);
        Assert.Equal(Pack.Author, (string?)manifest["author"]);
        Assert.Equal(1, (int?)manifest["formatVersion"]);
        using var stream = zip.GetEntry("guide.json")!.Open();
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream)),
            (string?)manifest["sha256"]);
    }

    [Fact]
    public void RoundTripsOptionalChapterAndClue()
    {
        var entry = Entry with { Chapter = "果园", Clue = "树干上有一排钉子。\n树梢传来风铃声。" };
        GuideFiles.Write(Pack with { Entries = [entry] }, ArchivePath);
        var result = Assert.Single(GuideFiles.Read(ArchivePath).Entries);
        Assert.Equal(entry.Chapter, result.Chapter);
        Assert.Equal(entry.Clue, result.Clue);
        using var repository = new GuideRepository();
        repository.Load(GuideFiles.Read(ArchivePath));
        Assert.Equal(entry.Id, Assert.Single(repository.Search("风铃声")).Entry.Id);
    }

    [Theory]
    [InlineData("manifest.json", "license", "CC-BY-4.0")]
    [InlineData("manifest.json", "author", "修改人")]
    [InlineData("manifest.json", "sha256", "00")]
    [InlineData("manifest.json", "version", "99")]
    [InlineData("manifest.json", "formatVersion", 2)]
    [InlineData("manifest.json", "run", "external.exe")]
    [InlineData("guide.json", "author", "换个作者")]
    public void RejectsTamperingOrUnsupportedManifest(string member, string key, object value)
    {
        GuideFiles.Write(Pack, ArchivePath);
        using (var zip = ZipFile.Open(ArchivePath, ZipArchiveMode.Update))
        {
            var entry = zip.GetEntry(member)!;
            JsonNode json;
            using (var stream = entry.Open()) json = JsonNode.Parse(stream)!;
            json[key] = JsonValue.Create(value);
            entry.Delete();
            Write(zip, member, json.ToJsonString());
        }
        Assert.Throws<InvalidDataException>(() => GuideFiles.Read(ArchivePath));
    }

    [Theory]
    [InlineData("../data.owsave")]
    [InlineData(@"..\guide.json")]
    [InlineData(@"C:\temp\run.exe")]
    [InlineData("script.ps1")]
    [InlineData("capture.png")]
    [InlineData("guide.json")]
    [InlineData("data.owsave")]
    public void RejectsAdditionalMembers(string path)
    {
        GuideFiles.Write(Pack, ArchivePath);
        using (var zip = ZipFile.Open(ArchivePath, ZipArchiveMode.Update)) Write(zip, path, "hello");
        Assert.Throws<InvalidDataException>(() => GuideFiles.Read(ArchivePath));
    }

    [Theory]
    [InlineData("../guide.json")]
    [InlineData("guide.json.exe")]
    [InlineData("folder/guide.json")]
    [InlineData("GUIDE.JSON")]
    public void RejectsRenamedMembersEvenWhenThereAreOnlyTwo(string name)
    {
        GuideFiles.Write(Pack, ArchivePath);
        using (var zip = ZipFile.Open(ArchivePath, ZipArchiveMode.Update))
        {
            var entry = zip.GetEntry("guide.json")!;
            using var contents = new MemoryStream();
            using (var input = entry.Open()) input.CopyTo(contents);
            entry.Delete();
            Write(zip, name, Encoding.UTF8.GetString(contents.ToArray()));
        }
        Assert.Throws<InvalidDataException>(() => GuideFiles.Read(ArchivePath));
    }

    [Fact]
    public void RejectsUnixSymlink()
    {
        GuideFiles.Write(Pack, ArchivePath);
        using (var zip = ZipFile.Open(ArchivePath, ZipArchiveMode.Update))
            zip.GetEntry("guide.json")!.ExternalAttributes = unchecked((int)0xA1FF0000);
        Assert.Throws<InvalidDataException>(() => GuideFiles.Read(ArchivePath));
    }

    [Theory]
    [InlineData(512 * 1024)]
    [InlineData(3 * 1024 * 1024)]
    public void BoundsMemberSizeAndInflationRatioBeforeParsing(int length)
    {
        GuideFiles.Write(Pack, ArchivePath);
        using (var zip = ZipFile.Open(ArchivePath, ZipArchiveMode.Update))
        {
            zip.GetEntry("guide.json")!.Delete();
            Write(zip, "guide.json", new string(' ', length));
        }
        var error = Assert.Throws<InvalidDataException>(() => GuideFiles.Read(ArchivePath));
        Assert.Contains("压缩比", error.Message);
    }

    [Fact]
    public void InvalidExportDoesNotReplaceAnExistingArchive()
    {
        GuideFiles.Write(Pack, ArchivePath);
        var original = File.ReadAllBytes(ArchivePath);
        foreach (var invalid in new[]
        {
            Pack with { Entries = [] },
            Pack with { Entries = [Entry, Entry with { Id = "LADDER" }] },
            Pack with { Id = "../folder" },
            Pack with { Name = "\0" },
            Pack with { Author = " " },
            Pack with { Entries = [Entry with { Questions = [] }] },
            Pack with { Entries = [Entry with { RequiredFacts = [" "] }] },
            Pack with { Entries = [Entry with { Answer = new string('a', 4001) }] },
            Pack with { Entries = [Entry with { Chapter = " " }] },
            Pack with { Entries = [Entry with { Chapter = new string('a', 81) }] },
            Pack with { Entries = [Entry with { Clue = new string('a', 501) }] },
            Pack with { Entries = [Entry with { Clue = "" }] },
            Pack with { Entries = [Entry with { Region = [double.NaN, 0, 0.1, 1] }] },
            Pack with { Entries = [Entry with { Region = [double.PositiveInfinity, 0, 0.1, 1] }] },
            Pack with { Entries = [Entry with { Region = [0, 0, 0, 1] }] },
            Pack with { Entries = [Entry with { Region = [-0.1, 0, 1, 1] }] },
            Pack with { Entries = [Entry with { Region = [0.5, 0, 0.7, 1] }] },
            Pack with { Entries = [Entry with { Region = [0, 1, 1] }] }
        })
        {
            Assert.Throws<InvalidDataException>(() => GuideFiles.Write(invalid, ArchivePath));
            Assert.Equal(original, File.ReadAllBytes(ArchivePath));
        }
    }

    [Theory]
    [InlineData(@"""script"":""hidden"",")]
    [InlineData(@"""screenshot"":""data"",")]
    [InlineData(@"""save"":""data.owsave"",")]
    [InlineData(@"""id"":""dup"",")]
    public void RejectsUnexpectedOrDuplicateJsonProperties(string field)
    {
        const string json = """
        {"id":"pack","name":"demo","game":"demo","author":"author","version":"1",
         "entries":[{"id":"item","title":"item","questions":["item"],"hint":"hint","answer":"answer","keywords":[]}]}
        """;
        string path = Path.Combine(_directory.FullName, "demo.json");
        File.WriteAllText(path, json, Encoding.UTF8);
        Assert.Equal("pack", GuideFiles.LoadJson(path).Id);
        File.WriteAllText(path, json.Insert(1, field));
        Assert.Throws<InvalidDataException>(() => GuideFiles.LoadJson(path));
    }

    private static void Write(ZipArchive archive, string name, string text)
    {
        using var stream = archive.CreateEntry(name, CompressionLevel.Optimal).Open();
        stream.Write(Encoding.UTF8.GetBytes(text));
    }

    public void Dispose() => _directory.Delete(recursive: true);
}
