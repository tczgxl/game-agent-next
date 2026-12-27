using System.Collections.Frozen;
using System.Security;
using System.Text.Json;

namespace GameAgent.Guides;

public static class SaveReader
{
    private const int MaxBytes = 8 * 1024 * 1024;

    /// <summary>
    /// Reads only the caller-selected file. Unknown layouts and partial writes yield no facts.
    /// No paths, log text or other save data are retained.
    /// </summary>
    public static IReadOnlySet<string> ReadFacts(string path) => ReadProgress(path).ToFrozenSet(StringComparer.Ordinal);

    // Order is useful, but the raw save, numeric reveal order and read flags stay out of prompts.
    public static IReadOnlyList<string> ReadProgress(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var data = GuideFiles.ReadBounded(file, file.Length, MaxBytes).AsMemory();
            if (data.Span.StartsWith("\uFEFF"u8)) data = data[3..];
            using var save = JsonDocument.Parse(data, new JsonDocumentOptions
            {
                MaxDepth = 64,
                AllowDuplicateProperties = false
            });
            var root = save.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("shipLogFactSaves", out var records) ||
                records.ValueKind != JsonValueKind.Object)
                return [];

            var facts = new List<(string Id, int Order)>();
            foreach (var record in records.EnumerateObject())
            {
                var item = record.Value;
                if (GuideFiles.IsId(record.Name) &&
                    item.ValueKind == JsonValueKind.Object &&
                    item.TryGetProperty("revealOrder", out var order) &&
                    order.ValueKind == JsonValueKind.Number && order.TryGetInt32(out int number) && number >= 0 &&
                    item.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String &&
                    id.ValueEquals(record.Name))
                    facts.Add((record.Name,number));
            }
            return facts.OrderByDescending(f => f.Order).ThenBy(f => f.Id, StringComparer.Ordinal).Select(f => f.Id).ToArray();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or SecurityException or JsonException or InvalidOperationException)
        {
            return [];
        }
    }
}
