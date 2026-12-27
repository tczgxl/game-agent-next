using System.Text;

namespace GameAgent.Inference;

/// <summary>Imports only known OhWhale header flags. Free-form persona text is never a model instruction.</summary>
public sealed class OhWhalePersona
{
    private readonly string style;
    private OhWhalePersona(string style) => this.style = style;

    internal string Apply(string instructions) => instructions + "\n" + style;

    public static OhWhalePersona Load(string root)
    {
        try
        {
            string path = PersonaPath(root);
            using var stream = File.OpenRead(path);
            if (stream.Length is 0 or > 65536)
                throw new InvalidDataException("鲸鲸人设文件为空或超过 64 KB。");
            using var reader = new StreamReader(stream, new UTF8Encoding(true, true), detectEncodingFromByteOrderMarks: false);
            if (reader.ReadLine()?.Trim() != "【PERSONA_LOAD】")
                throw new InvalidDataException("未识别到 OhWhale 人设文件头。");

            bool jingjing = false, alias = false, concise = false, playful = false;
            while (reader.ReadLine()?.Trim() is { Length: > 0 } flag)
            {
                if (!flag.All(c => c is >= 'A' and <= 'Z' or '_')) break;
                switch (flag)
                {
                    case "SELF_NAME_JINGJING": jingjing = true; break;
                    case "ALIAS_DAFEIYU": alias = true; break;
                    case "PERSONALITY_SMART_LAZY": concise = true; break;
                    case "PERSONALITY_TSUNDERE_SWEET": playful = true; break;
                }
            }
            if (!jingjing) throw new InvalidDataException("当前人设文件头缺少鲸鲸的身份标志。");

            string style = "仅在 JSON 的 text 字段里用 AI 游戏搭档鲸鲸的口吻。游戏里的角色名是鲸鲸。区分角色名和底层模型名称。玩家打招呼时自然回应，问攻略时直接给出符合要求的游戏提示。";
            if (alias) style += "玩家叫大肥鱼时也回应。";
            if (concise) style += "回答会朗读，用简短中文口语，先说最有用的一步，尽量不超过三十字。";
            if (playful) style += "语气温柔，偶尔俏皮，关键提示要清楚。";
            return new OhWhalePersona(style);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new InvalidDataException("请在本机选择含有 UTF-8 编码 persona/default.md 的 OhWhale 项目目录。");
        }
    }

    private static string PersonaPath(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root) ||
            Path.GetPathRoot(root) is not { Length: 3 } drive || root.AsSpan(3).Contains(':') ||
            new DriveInfo(drive).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new InvalidDataException("请选择本机磁盘上的 OhWhale 项目目录。");

        // Check from the drive down, before descending through any possible directory junction.
        string path = drive;
        var parts = root[3..].Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string part in parts.Append("persona").Append("default.md"))
        {
            if (part.EndsWith('.') || part.EndsWith(' '))
                throw new InvalidDataException("人设目录不能含有相对路径。");
            path = Path.Combine(path, part);
            if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.Device)) != 0)
                throw new InvalidDataException("请使用本机普通文件，不能通过链接或占位文件加载人设。");
        }
        return path;
    }
}
