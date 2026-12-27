using System.Globalization;
using GameAgent.Vision;

namespace GameAgent.Session;

/// <summary>Keep the player's label separate from the full answer shown in the transcript.</summary>
public static class Callout
{
    private static readonly string[] verbs = ["留言", "贴条", "写上", "写下", "备注", "标注为", "标为", "note:"];
    private static readonly string[] controls = ["按钮", "按键", "选项", "菜单项", "复选框", "开关项", "点哪里", "点哪个", "点哪儿", "button"];
    private static readonly char[] breaks = ['。', '！', '？', '，', '；', '、', '\n', '!', '?', ','];
    private const string Open = "“‘「『\"'";
    private const string Close = "”’」』\"'";

    public static bool RequestsLabel(string query) =>
        verbs.Any(verb => query.Contains(verb, StringComparison.OrdinalIgnoreCase));

    /// <returns>Null for ordinary objects. Explicit labels take precedence over any model text.</returns>
    public static string? Message(string query, string answer)
    {
        bool requested = false;
        foreach (var verb in verbs)
        {
            int at = query.IndexOf(verb, StringComparison.OrdinalIgnoreCase);
            if (at < 0) continue;
            requested = true;
            string tail = query[(at + verb.Length)..].TrimStart(' ', '：', ':', '，', ',');
            int open = tail.AsSpan().IndexOfAny(Open);
            if (open >= 0)
            {
                int end = tail.IndexOf(Close[Open.IndexOf(tail[open])], open + 1);
                if (end > open + 1) return Compact(tail[(open + 1)..end]);
            }
            if (tail.Length > 0 && !tail.StartsWith('。') && !tail.StartsWith('？'))
                return Compact(tail.TrimEnd('。', '！', '？'));
        }
        if (!requested && !controls.Any(word => query.Contains(word, StringComparison.OrdinalIgnoreCase)
                || answer.Contains(word, StringComparison.OrdinalIgnoreCase))) return null;
        var phrase = answer.Split(breaks, 2)[0].Trim();
        return phrase.Length is > 0 and <= 14 ? Compact(phrase) : "看这里";
    }

    public static string Compact(string text)
    {
        text = string.Concat(text.Where(c => !char.IsControl(c) && c is not (>= '\u2028' and <= '\u202e')
            and not (>= '\u2066' and <= '\u2069'))).Trim();
        if (text.Length == 0) return "看这里";
        return Shorten(text, 14);
    }

    public static string Shorten(string text, int limit)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        if (text.Length <= limit) return text;
        var indices = StringInfo.ParseCombiningCharacters(text);
        return indices.Length <= limit ? text : text[..indices[limit - 1]] + "…";
    }
}

/// <summary>Sample the area around a moving mark without retaining its frame.</summary>
public sealed class MarkContrast
{
    private const int Columns = 32, Rows = 18;
    private readonly byte[] light = new byte[Columns * Rows];
    private long? last;

    public void Sample(Frame? frame)
    {
        if (frame == null || frame.Width <= 0 || frame.Height <= 0 ||
            (long)frame.Width * frame.Height * 4 != frame.Bgra.Length)
        {
            if (last != null) Array.Clear(light);
            last = null;
            return;
        }
        if (last is long time && frame.Timestamp - time is >= 0 and < 125) return;
        last = frame.Timestamp;
        var bgra = frame.Bgra;
        for (int y = 0; y < Rows; y++)
        {
            int row = (2 * y + 1) * frame.Height / (2 * Rows) * frame.Width;
            for (int x = 0; x < Columns; x++)
            {
                int i = 4 * (row + (2 * x + 1) * frame.Width / (2 * Columns));
                light[y * Columns + x] = (byte)((bgra[i] * 19 + bgra[i + 1] * 183 + bgra[i + 2] * 54) >> 8);
            }
        }
    }

    // Hysteresis avoids flicker around mid-grey and when crossing shadows.
    public bool Bright(Region area, bool previous)
    {
        if (last == null) return false;
        int left = Math.Clamp((int)(area.X * Columns) - 1, 0, Columns - 1);
        int right = Math.Clamp((int)((area.X + area.Width) * Columns) + 1, left, Columns - 1);
        int top = Math.Clamp((int)(area.Y * Rows) - 1, 0, Rows - 1);
        int bottom = Math.Clamp((int)((area.Y + area.Height) * Rows) + 1, top, Rows - 1);
        int sum = 0;
        for (int y = top; y <= bottom; y++)
            for (int x = left; x <= right; x++) sum += light[y * Columns + x];
        return sum >= (previous ? 110 : 158) * (right - left + 1) * (bottom - top + 1);
    }
}
