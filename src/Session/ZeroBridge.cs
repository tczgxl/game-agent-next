using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Session.Tests")]

namespace GameAgent.Session;

/// <summary>
/// Optional, local ZERO Sievert Mod API 5 reader. Only appends observed AFTER
/// the caller grants access are eligible. This log does not authenticate a PID.
/// </summary>
public static class ZeroBridge
{
    private const string Game = "ZERO Sievert";
    private const string LogName = "xunji.state.log";
    private const string Marker = "XUNJI/1|";

    public static async Task<GameState?> ReadAsync(uint pid, string process, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (pid == 0 || !(string.Equals(process, Game, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(process, Game + ".exe", StringComparison.OrdinalIgnoreCase))) return null;

        try
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!Path.IsPathFullyQualified(appData) || Path.GetPathRoot(appData)?.Length != 3) return null;
            var gameDir = Path.Combine(appData, "ZERO_Sievert");
            var logDir = Path.Combine(gameDir, "mod_logs");
            var log = Path.Combine(logDir, LogName);
            if (!File.Exists(log) || IsLink(gameDir) || IsLink(logDir) || IsLink(log)) return null;

            var start = UniqueProcessStart(pid);
            if (start == null) return null;
            var value = await ReadAppendAsync(log, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (value == null || IsLink(gameDir) || IsLink(logDir) || IsLink(log)) return null;
            return UniqueProcessStart(pid) == start ? value : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception
                                      or InvalidOperationException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    private static bool IsLink(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    private static DateTime? UniqueProcessStart(uint pid)
    {
        var processes = Process.GetProcessesByName(Game);
        try
        {
            if (processes.Length != 1 || processes[0].Id != pid || processes[0].HasExited) return null;
            var path = processes[0].MainModule?.FileName;
            if (path == null || !(path.EndsWith(@"\ZERO Sievert\ZERO Sievert.exe", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(@"\ZERO Sievert\VM\ZERO Sievert.exe", StringComparison.OrdinalIgnoreCase))) return null;
            return processes[0].StartTime.ToUniversalTime();
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    // A one-shot read, never a watcher. Don't keep the file open while the game writes.
    // Rotation, short reads, incomplete lines or oversized bursts intentionally drop the sample.
    internal static async Task<GameState?> ReadAppendAsync(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var info = new FileInfo(path);
        long offset = info.Length;
        var created = info.CreationTimeUtc;
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 600)
        {
            await Task.Delay(60, token).ConfigureAwait(false);
            info.Refresh();
            if (!info.Exists || info.CreationTimeUtc != created || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return null;
            long count = info.Length - offset;
            if (count == 0) continue;
            if (count is < 0 or > 2048) return null;
            byte[] data = new byte[(int)count];
            using (var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (File.GetCreationTimeUtc(handle) != created ||
                    RandomAccess.Read(handle, data, offset) != data.Length ||
                    RandomAccess.GetLength(handle) != offset + count) return null;
            }
            token.ThrowIfCancellationRequested();
            if (watch.ElapsedMilliseconds > 650) return null;
            if (data[^1] != (byte)'\n') continue;
            return Parse(Encoding.UTF8.GetString(data));
        }
        return null;
    }

    // The game prepends a date. Never forward log text, arbitrary scene names or trailing fields.
    internal static GameState? Parse(string appended)
    {
        if (appended.Length is 0 or > 2048 || appended[^1] != '\n') return null;
        var line = appended.AsSpan(0, appended.Length - 1);
        line = line[(line.LastIndexOf('\n') + 1)..];
        if (line.Length > 192) return null;
        if (line.EndsWith("\r")) line = line[..^1];
        int start = line.IndexOf(Marker, StringComparison.Ordinal);
        if (start < 0 || start > 100) return null;
        var payload = line[(start + Marker.Length)..];
        int split = payload.IndexOf('|');
        if (split < 1) return null;
        string? scene = payload[..split] switch
        {
            "raid" => "主突袭地图",
            "hub" => "基地",
            "other" => "其他区域",
            _ => null
        };
        var hp = payload[(split + 1)..];
        if (scene == null || hp.Length is 0 or > 3 || hp.IndexOfAnyExceptInRange('0', '9') >= 0 ||
            !int.TryParse(hp, NumberStyles.None, CultureInfo.InvariantCulture, out int percent) || percent > 100)
            return null;
        return new GameState(scene, Health: percent);
    }
}
