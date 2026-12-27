using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace GameAgent.Session;

/// <summary>Quest need is the objective total. Craft need is for one craft. Neither is a shortage.</summary>
public sealed record ZeroItemNeed(string Kind, string TargetId, int Need);

/// <summary>Null means the field was not granted. Stash only counts unpacked items on unlocked pages.</summary>
public sealed record ZeroInventoryItem(string ItemId, int? Carried, int? Stash, IReadOnlyList<ZeroItemNeed>? Needs)
{
    public bool? IsQuestItem { get; init; }
    public bool? CanSell { get; init; }
}

/// <summary>CapturedAt is the host's observation time, not a signed game timestamp.</summary>
public sealed record ZeroInventorySnapshot(DateTimeOffset CapturedAt, int? StashPages,
    IReadOnlyList<ZeroInventoryItem> Items);

/// <summary>
/// One-shot local reader for the optional Xunji Inventory mod. Requires explicit in-game activation.
/// This file transport cannot authenticate the writer. Never use it for automatic item actions.
/// </summary>
public static class ZeroInventoryBridge
{
    private const string Game = "ZERO Sievert";
    private const string Marker = "XJINV/1|";
    private const int MaxBytes = 65_536;
    private const int MaxWaitMs = 1_600;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static async Task<ZeroInventorySnapshot?> ReadAsync(uint pid, string process, bool allowInventory,
        bool allowStash, bool allowTracked, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if ((!allowInventory && !allowStash) || pid == 0 ||
            !(string.Equals(process,Game,StringComparison.OrdinalIgnoreCase) ||
              string.Equals(process,Game+".exe",StringComparison.OrdinalIgnoreCase))) return null;
        try
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!Path.IsPathFullyQualified(appData) || Path.GetPathRoot(appData)?.Length != 3) return null;
            var game = Path.Combine(appData,"ZERO_Sievert");
            var logs = Path.Combine(game,"mod_logs");
            var path = Path.Combine(logs,"xunji.inventory.log");
            bool Local() => File.Exists(path) && !Link(game) && !Link(logs) && !Link(path);
            if (!Local() || StartOfOnlyGame(pid) is not { } start) return null;
            var sample = await ReadAppendAsync(path,allowInventory,allowStash,allowTracked,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (sample == null || !Local() || StartOfOnlyGame(pid) != start) return null;
            token.ThrowIfCancellationRequested();
            return sample;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception or
            InvalidOperationException or NotSupportedException or ArgumentException) { return null; }
    }

    private static bool Link(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
    internal static DateTime? StartOfOnlyGame(uint pid)
    {
        var processes = Process.GetProcessesByName(Game);
        try
        {
            if (processes.Length != 1 || processes[0].Id != pid || processes[0].HasExited) return null;
            var path = processes[0].MainModule?.FileName;
            return path != null && (path.EndsWith(@"\ZERO Sievert\VM\ZERO Sievert.exe",StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(@"\ZERO Sievert\ZERO Sievert.exe",StringComparison.OrdinalIgnoreCase))
                ? processes[0].StartTime.ToUniversalTime() : null;
        }
        finally { foreach(var p in processes) p.Dispose(); }
    }

    // Start at EOF on each user request. Never read a stored record, follow a rename, or retain a watcher.
    internal static async Task<ZeroInventorySnapshot?> ReadAppendAsync(string path, bool inventory, bool stash,
        bool tracked, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!inventory && !stash) return null;
        var file = new FileInfo(path);
        if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
        long offset = file.Length;
        var created = file.CreationTimeUtc;
        var watch = Stopwatch.StartNew();
        long observed = 0;
        while (watch.ElapsedMilliseconds < MaxWaitMs)
        {
            await Task.Delay(55,token).ConfigureAwait(false);
            file.Refresh();
            if (!file.Exists || file.CreationTimeUtc != created || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return null;
            long count = file.Length - offset;
            if (count < observed || count > MaxBytes || watch.ElapsedMilliseconds > MaxWaitMs) return null;
            if (count == observed) continue;
            observed = count;
            byte[] data = new byte[(int)count];
            using (var handle = File.OpenHandle(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete))
            {
                if (File.GetCreationTimeUtc(handle) != created ||
                    RandomAccess.Read(handle,data,offset) != count ||
                    RandomAccess.GetLength(handle) != offset + count) return null;
            }
            if (data[^1] != (byte)'\n') continue;
            var sample = Parse(Utf8.GetString(data),inventory,stash,tracked);
            token.ThrowIfCancellationRequested();
            if (sample != null && watch.ElapsedMilliseconds <= MaxWaitMs) return sample;
        }
        return null;
    }

    // All chunks must belong to a single, complete capture. The timestamp prefix is never returned.
    internal static ZeroInventorySnapshot? Parse(string appended, bool inventory, bool stash, bool tracked)
    {
        if ((!inventory && !stash) || appended.Length is 0 or > MaxBytes || appended[^1] != '\n') return null;
        string[] lines = appended[..^1].Split('\n');
        if (lines.Length is 0 or > 32) return null;
        int seq = 0, pages = 0, rows = 0;
        var payload = new StringBuilder();
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].TrimEnd('\r');
            int pos = line.IndexOf(Marker,StringComparison.Ordinal);
            if (pos is < 0 or > 100 || line.Length > 1700) return null;
            string[] parts = line[(pos+Marker.Length)..].Split('|',6);
            if(parts.Length != 6 || !Number(parts[0],out int batch) || !Number(parts[1],out int index) ||
                !Number(parts[2],out int chunks) || !Number(parts[3],out int size) || !Number(parts[4],out int n) ||
                batch < 1 || index != i || chunks != lines.Length || size is < 1 or > 64 || n is < 0 or > 1024 ||
                parts[5].Length is 0 or > 1500 || (i+1 < chunks && parts[5].Length != 1500)) return null;
            if (i == 0) { seq = batch; pages = size; rows = n; }
            else if (seq != batch || pages != size || rows != n) return null;
            payload.Append(parts[5]);
        }
        try
        {
            using var doc = JsonDocument.Parse(payload.ToString(),new(){MaxDepth=5, AllowDuplicateProperties=false});
            var array = doc.RootElement;
            if(array.ValueKind!=JsonValueKind.Array || array.GetArrayLength()!=rows) return null;
            var items = new List<ZeroInventoryItem>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in array.EnumerateArray())
            {
                if (row.ValueKind!=JsonValueKind.Array || row.GetArrayLength()!=6) return null;
                int? carried = inventory ? Count(row[1]) : null;
                int? stored = stash ? Count(row[2]) : null;
                if (carried.GetValueOrDefault() == 0 && stored.GetValueOrDefault() == 0)
                {
                    if (inventory && stash) return null;
                    continue; // Do not disclose IDs, needs or flags of items held only in the hidden inventory.
                }
                string id = Id(row[0]);
                if (!seen.Add(id)) return null;
                List<ZeroItemNeed>? needs = null;
                if (tracked)
                {
                    if (row[3].ValueKind!=JsonValueKind.Array || row[3].GetArrayLength()>128) return null;
                    needs = [];
                    foreach(var link in row[3].EnumerateArray())
                    {
                        if(link.ValueKind!=JsonValueKind.Array || link.GetArrayLength()!=3) return null;
                        string? kind = link[0].GetString();
                        if(kind is not ("quest" or "craft")) return null;
                        needs.Add(new(kind, Id(link[1]), Count(link[2],1)));
                    }
                }
                items.Add(new(id,carried,stored,needs?.AsReadOnly()) {
                    IsQuestItem=tracked ? Count(row[4],0,1)==1 : null, CanSell=Count(row[5],0,1)==1
                });
            }
            return new(DateTimeOffset.UtcNow,stash ? pages : null,items.AsReadOnly());
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException)
        { return null; }
    }

    private static bool Number(string text, out int n) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out n);

    internal static int Count(JsonElement el, int low=0, int high=1_000_000)
    {
        // JsonStringify may encode a GameMaker real as 2.0. Never round a non-integral value.
        if (!el.TryGetDecimal(out var n) || n < low || n > high || n!=decimal.Truncate(n)) throw new FormatException();
        return (int)n;
    }

    internal static string Id(JsonElement el)
    {
        var id=el.GetString();
        if (id is not {Length: >0 and <=128} || !char.IsAsciiLetterOrDigit(id[0]) ||
            id.Any(c=>!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-' or '.'))) throw new FormatException();
        return id;
    }
}
