using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace GameAgent.Guides;

public static class GuideFiles
{
    public const string License = "CC-BY-SA-4.0";
    private const int MaxGuideBytes = 2 * 1024 * 1024;
    private const int MaxManifestBytes = 8192;
    private const int MaxArchiveBytes = MaxGuideBytes + 64 * 1024;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.General)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        MaxDepth = 12,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private sealed record Manifest(
        int FormatVersion, string Id, string Name, string Game, string Author,
        string Version, string License, string Sha256);

    private static Manifest Describe(GuidePack pack, byte[] bytes) =>
        new(1, pack.Id, pack.Name, pack.Game, pack.Author, pack.Version,
            License, Convert.ToHexStringLower(SHA256.HashData(bytes)));

    public static GuidePack LoadJson(string path)
    {
        using var file = File.OpenRead(path);
        return ParseGuide(ReadBounded(file, file.Length, MaxGuideBytes));
    }

    public static GuidePack Read(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length > MaxArchiveBytes || file.ReadByte() != 'P' || file.ReadByte() != 'K')
            throw new InvalidDataException("攻略包过大或格式错误。");

        file.Position = 0;
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        // Exact paths only. Never extract members, open embedded databases or run scripts.
        if (zip.Entries.Count != 2)
            throw new InvalidDataException("攻略包只允许 manifest.json 和 guide.json。");

        var manifest = Parse<Manifest>(ReadMember(zip, "manifest.json", MaxManifestBytes));
        var bytes = ReadMember(zip, "guide.json", MaxGuideBytes);
        var guide = ParseGuide(bytes);
        if (manifest != Describe(guide, bytes))
            throw new InvalidDataException("攻略包版本、署名、许可或 SHA-256 校验不符。");
        return guide;
    }

    private static byte[] ReadMember(ZipArchive zip, string name, int max)
    {
        var entry = zip.GetEntry(name) ?? throw new InvalidDataException($"缺少 {name}。");
        int type = (entry.ExternalAttributes >> 16) & 0xF000;
        if ((type != 0 && type != 0x8000) ||
            (entry.ExternalAttributes & (int)(FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 ||
            entry.Length > max || entry.CompressedLength == 0 ||
            entry.CompressedLength > MaxArchiveBytes || entry.Length > 128 * entry.CompressedLength)
            throw new InvalidDataException($"{name} 不是常规文件，或超出了容量或压缩比上限。");

        using var stream = entry.Open();
        return ReadBounded(stream, entry.Length, max);
    }

    internal static byte[] ReadBounded(Stream stream, long length, int max)
    {
        if (length <= 0 || length > max)
            throw new InvalidDataException("文件为空或超出容量上限。");
        var bytes = new byte[(int)length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1)
            throw new InvalidDataException("文件实际大小与声明不符。");
        return bytes;
    }

    public static void Write(GuidePack pack, string path)
    {
        var bytes = SerializeValidated(pack);
        var manifest = JsonSerializer.SerializeToUtf8Bytes(Describe(pack, bytes), Json);
        string target = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(target), ".gamepack", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("导出文件必须使用 .gamepack 扩展名。", nameof(path));

        string temporary = Path.Combine(Path.GetDirectoryName(target)!, Path.GetRandomFileName());
        var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (file)
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
            {
                WriteMember(zip, "manifest.json", manifest);
                WriteMember(zip, "guide.json", bytes);
            }
            File.Move(temporary, target, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    private static void WriteMember(ZipArchive zip, string name, byte[] bytes)
    {
        using var stream = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
        stream.Write(bytes);
    }

    private static T Parse<T>(ReadOnlySpan<byte> data) where T : class
    {
        if (data.StartsWith("\uFEFF"u8)) data = data[3..];
        try
        {
            return JsonSerializer.Deserialize<T>(data, Json) ?? throw new InvalidDataException("缺少 JSON 内容。");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"攻略 JSON 格式错误（行 {e.LineNumber + 1}）。", e);
        }
    }

    private static GuidePack ParseGuide(byte[] bytes)
    {
        var pack = Parse<GuidePack>(bytes);
        Validate(pack);
        return pack;
    }

    internal static byte[] SerializeValidated(GuidePack pack)
    {
        Validate(pack);
        var result = JsonSerializer.SerializeToUtf8Bytes(pack, Json);
        if (result.Length > MaxGuideBytes)
            throw new InvalidDataException("攻略 JSON 不能超过 2 MiB。");
        return result;
    }

    private static void Validate(GuidePack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        CheckId(pack.Id);
        CheckText(pack.Name, 120);
        CheckText(pack.Game, 80);
        CheckText(pack.Author, 80);
        CheckId(pack.Version, 32);
        if (pack.Entries is not { Length: >= 1 and <= 1000 })
            throw new InvalidDataException("每个攻略包需要 1 至 1000 个条目。");

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in pack.Entries)
        {
            if (entry is null || !ids.Add(entry.Id))
                throw new InvalidDataException("条目为空或 ID 重复。");
            CheckId(entry.Id);
            CheckText(entry.Title, 120);
            if (entry.Chapter is not null) CheckText(entry.Chapter, 80);
            if (entry.Clue is not null) CheckText(entry.Clue, 500, multiline: true);
            CheckText(entry.Hint, 1000, multiline: true);
            CheckText(entry.Answer, 4000, multiline: true);
            if (entry.Questions is not { Length: >= 1 and <= 32 } ||
                entry.Keywords is not { Length: <= 48 } || entry.RequiredFacts is { Length: > 32 })
                throw new InvalidDataException("每个条目需要 1–32 个问法、至多 48 个关键词和 32 个前置事实。");
            foreach (var question in entry.Questions) CheckText(question, 200);
            foreach (var keyword in entry.Keywords) CheckText(keyword, 64);
            foreach (var fact in entry.RequiredFacts ?? []) CheckId(fact);
            if (entry.Region is { } r &&
                (r.Length != 4 || r.Any(x => !double.IsFinite(x) || x < 0 || x > 1) ||
                r[2] == 0 || r[3] == 0 || r[0] + r[2] > 1 || r[1] + r[3] > 1))
                throw new InvalidDataException("参考区域必须是画面内的 [左, 上, 宽, 高]，宽高需大于 0。");
        }
    }

    private static void CheckText(string value, int max, bool multiline = false)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > max ||
            value.Any(c => char.IsControl(c) && !(multiline && c is '\n' or '\r' or '\t')))
            throw new InvalidDataException($"文本不能为空、包含控制字符或超过 {max} 字符。");
    }

    internal static bool IsId(string? id, int max = 80) =>
        !string.IsNullOrEmpty(id) && id.Length <= max && char.IsAsciiLetterOrDigit(id[0]) &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    private static void CheckId(string value, int max = 80)
    {
        if (!IsId(value, max)) throw new InvalidDataException($"ID 或版本号不合法（上限 {max} 字符）。");
    }
}
