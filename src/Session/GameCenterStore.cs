using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameAgent.Session;

public enum GameFeed { Inherit, Disabled, Loopback, ZeroLog }

// A setting is an upper bound. Live grants and the global channel switches still apply.
public sealed record GamePolicy(
    bool GuideSkill = true, bool CatalogSkill = true, bool KeepSkill = true, bool Hints = false,
    bool Guides = true, bool Catalog = true, bool UseVision = true, bool ReadState = true,
    bool External = true, bool ShareImage = true, bool ShareState = true, bool ShareMemory = true,
    GameFeed Feed = GameFeed.Inherit, int Port = GameStateApi.DefaultPort,
    string GuideId = "", string GuideVersion = "", bool Vanilla = true)
{
    public bool AllowsFeed(string game, bool offline, bool globalOn, bool channelOn) =>
        !offline && globalOn && channelOn && ReadState && Feed != GameFeed.Disabled &&
        (Feed != GameFeed.ZeroLog || GameCenterStore.IsZero(game));
    private static readonly GamePolicy Standard=new();
    private static readonly GamePolicy Local=new(ReadState:false, External:false, ShareImage:false,
        ShareState:false, ShareMemory:false, Feed:GameFeed.Disabled);
    public static GamePolicy Defaults(string game) => GameCenterStore.IsZero(game) ? Local : Standard;
    public static readonly GamePolicy Blocked = new(false,false,false,false,false,false,false,false,
        false,false,false,false,GameFeed.Disabled);
}

public sealed class GameCenterStore
{
    public const string Zero = "零希沃特";
    private const string ZeroId = "steam:1782120";
    public static bool IsZero(string name) => Key(name) == ZeroId;
    public static string Key(string name)
    {
        var n = name.Trim();
        return n.ToUpperInvariant() switch
        {
            "ZERO SIEVERT" or "ZERO SIEVERT.EXE" or "ZEROSIEVERT" or "零希沃特" or "零西沃特" or "STEAM:1782120" => ZeroId,
            "OUTER WILDS" or "OUTERWILDS" or "星际拓荒" => "steam:753640",
            _ => "title:" + n.ToUpperInvariant()
        };
    }
    public static string Display(string name) => Key(name) switch
    {
        ZeroId => Zero, "steam:753640" => "星际拓荒", _ => name.Trim()
    };
    private sealed record Entry(string Name, GamePolicy Policy);
    private sealed record FileData(int Version, Entry[] Games);
    private readonly Dictionary<string,Entry> entries = new();
    private readonly string file;
    public bool Readable { get; } = true;
    public IEnumerable<string> Games => entries.Values.Select(g => g.Name);
    private static readonly JsonSerializerOptions Json = new() {
        MaxDepth=6, AllowDuplicateProperties=false, UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow
    };
    private static bool Valid(Entry? e) => e is { Name.Length: > 0 and <= 96, Policy: { } p } &&
        !string.IsNullOrWhiteSpace(e.Name) && !e.Name.Any(char.IsControl) &&
        Enum.IsDefined(p.Feed) && p.Port is >=1024 and <=65535 &&
        (p.Feed != GameFeed.ZeroLog || IsZero(e.Name)) &&
        p.GuideId is { Length: <= 160 } && p.GuideVersion is { Length: <= 96 } &&
        (p.GuideId.Length == 0) == (p.GuideVersion.Length == 0);
    public GameCenterStore(string folder)
    {
        file = Path.Combine(folder, "game-center.v1.json");
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists) return;
            if (info.Length is < 2 or > 1_000_000) throw new InvalidDataException();
            var bytes=File.ReadAllBytes(file);
            // Positional defaults are for a newly created game only. A truncated record must
            // never restore an external grant, even if the JSON is syntactically valid.
            using var raw = JsonDocument.Parse(bytes,new() {MaxDepth=6,AllowDuplicateProperties=false});
            if (!raw.RootElement.TryGetProperty("Games",out var rows) || rows.ValueKind!=JsonValueKind.Array)
                throw new InvalidDataException();
            var properties=typeof(GamePolicy).GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
            foreach(var item in rows.EnumerateArray())
                if(!item.TryGetProperty("Policy",out var settings) || settings.ValueKind!=JsonValueKind.Object ||
                    properties.Any(p=>!settings.TryGetProperty(p.Name,out _))) throw new InvalidDataException();
            var doc = JsonSerializer.Deserialize<FileData>(bytes, Json);
            if (doc is not { Version:1, Games.Length:<=500 }) throw new InvalidDataException();
            foreach (var entry in doc.Games)
                if (!Valid(entry) || !entries.TryAdd(Key(entry.Name),entry)) throw new InvalidDataException();
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            entries.Clear();
            Readable=false;
        }
    }
    public GamePolicy For(string name) => !Readable ? GamePolicy.Blocked :
        entries.TryGetValue(Key(name), out var row) ? row.Policy : GamePolicy.Defaults(name);
    public void Save(string name, GamePolicy policy)
    {
        if (!Readable) throw new InvalidDataException("配置文件损坏或无法读取。已暂停使用，未覆盖原文件。");
        var row = new Entry(Display(name),policy);
        string key=Key(name);
        if (!Valid(row)) throw new ArgumentException("请核对游戏名称、知识库与端口设置。");
        var next = new Dictionary<string,Entry>(entries) { [key] = row };
        if (next.Count > 500) throw new InvalidDataException("游戏配置已达上限。");
        var data = JsonSerializer.SerializeToUtf8Bytes(new FileData(1,[..next.Values]),Json);
        if (data.Length > 1_000_000) throw new InvalidDataException("游戏配置文件过大。");
        var tmp = file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(tmp,data);
            File.Move(tmp,file,true);
            entries[key]=row;
        }
        finally
        {
            try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
