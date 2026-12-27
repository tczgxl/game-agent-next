using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameAgent.Desktop;

internal sealed record LaunchProfile(string Name, string ExePath, string ProcessName, bool FullScreen = true)
{
    internal string Target => ProcessName.Length == 0 ? Path.GetFileNameWithoutExtension(ExePath) : ProcessName;
    internal bool CustomTarget => !Target.Equals(Path.GetFileNameWithoutExtension(ExePath), StringComparison.OrdinalIgnoreCase);

    // A library entry is always one local executable, never a command line or shell URL.
    internal static bool ValidPath(string? path) =>
        path is { Length: > 6 and <= 1024 } && path == path.Trim() &&
        char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\' &&
        path.AsSpan(2).IndexOfAny(":\"<>|?*/") < 0 && !path.Any(char.IsControl) &&
        path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
        Path.GetFileNameWithoutExtension(path).Trim().Length > 0 &&
        !path.Split('\\').Any(p => p.EndsWith('.') || p.EndsWith(' '));

    internal static string NormalizeProcess(string value)
    {
        string text = value.Trim();
        return text.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? text[..^4] : text;
    }

    internal static bool ValidProcess(string? process) =>
        process != null && (process == "" || Regex.IsMatch(process, @"\A[\p{L}\p{M}\p{Nd}_+()（）.!&' \-]{1,160}\z")
            && process.Trim('.', ' ').Length > 0 && process == process.Trim());

    internal bool Matches(GameWindow candidate, int? launchedId, string? candidatePath)
    {
        if (!Target.Equals(candidate.AppName, StringComparison.OrdinalIgnoreCase)) return false;
        // A launcher and its child game may have different names. Only an explicit
        // target override permits matching by process name alone.
        return CustomTarget || launchedId == candidate.Pid ||
            ExePath.Equals(candidatePath, StringComparison.OrdinalIgnoreCase);
    }

    internal GameWindow? FindWindow(int? launchedId = null) => FindWindow(GameWindow.Visible(), launchedId);

    internal GameWindow? FindWindow(IEnumerable<GameWindow> windows, int? launchedId)
    {
        foreach (var window in windows)
        {
            if (!Target.Equals(window.AppName, StringComparison.OrdinalIgnoreCase)) continue;
            if (Matches(window, launchedId, null)) return window;
            try
            {
                using var proc = Process.GetProcessById((int)window.Pid);
                if (Matches(window, launchedId, proc.MainModule?.FileName)) return window;
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException or NotSupportedException) { }
        }
        return null;
    }

    internal Process Start()
    {
        // No shell, no elevation verb, no arguments or user-supplied URLs.
        if (!ValidPath(ExePath)) throw new ArgumentException("无效的本机游戏程序路径。");
        return Process.Start(new ProcessStartInfo
        {
            FileName = ExePath, UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(ExePath)!
        }) ?? throw new InvalidOperationException();
    }
}

public partial class MainWindow
{
    // A curated offline discovery list. Nothing from this list is executable.
    private static readonly (string Name, string Category)[] LauncherSuggestions =
    [
        ("零希沃特", "生存撤离 · 内置游戏包"), ("星露谷物语", "种田与经营"), ("艾尔登法环", "开放世界"), ("空洞骑士", "动作探索"),
        ("泰拉瑞亚", "沙盒建造"), ("黑神话：悟空", "动作冒险"), ("星际拓荒", "太空解谜"),
        ("赛博朋克 2077", "角色扮演"), ("哈迪斯", "动作闯关"), ("双人成行", "双人合作"),
        ("博德之门 3", "角色扮演"), ("极限竞速：地平线 5", "开放世界竞速"), ("文明 VI", "策略")
    ];

    private string LauncherFile => Path.Combine(dataRoot, "launcher.json");

    private static bool LauncherValid(LaunchProfile? p) =>
        p != null && !string.IsNullOrWhiteSpace(p.Name) && p.Name == p.Name.Trim() && ValidTitle(p.Name) &&
        LaunchProfile.ValidPath(p.ExePath) && LaunchProfile.ValidProcess(p.ProcessName);

    private List<LaunchProfile>? ReadLauncher()
    {
        try
        {
            var file = new FileInfo(LauncherFile);
            if (!file.Exists) return [];
            if (file.Length is <= 0 or > 2_000_000) return null;
            var saved = JsonSerializer.Deserialize<List<LaunchProfile>>(File.ReadAllBytes(file.FullName));
            return saved is { Count: <= 200 } && saved.All(LauncherValid) ? saved : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    private static bool SameGameName(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private IReadOnlyList<string> LauncherGames() => (ReadLauncher() ?? []).Select(x => x.Name).ToArray();
    private LaunchProfile? LauncherEntry(string name) => ReadLauncher()?.FirstOrDefault(x => SameGameName(x.Name, name));
    private string LauncherPath(string gameName) => LauncherEntry(gameName)?.ExePath ?? "";

    private bool LauncherSave(string name, LaunchProfile? item)
    {
        string temp = LauncherFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            if (ReadLauncher() is not { } list) return false;
            list.RemoveAll(x => SameGameName(x.Name, name));
            if (item != null)
            {
                if (!LauncherValid(item) || list.Count >= 200) return false;
                list.Insert(0, item);
            }
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(list));
            File.Move(temp, LauncherFile, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    internal static void LauncherChecks()
    {
        var p = new LaunchProfile("山谷漫游", @"D:\Play\Sky Game.exe", "");
        var same = new GameWindow(0, 55, "窗口") { AppName = "Sky Game" };
        string[] invalid = [@"\\server\share\a.exe", "https://example.com/play.exe", @"D:\Game\run.cmd",
            @"D:\Game\a.exe -arg", "steam://run/99", @"..\game.exe", @"C:\Game\app.exe:fake.exe", @"C:\Game\..\a.exe"];
        if (!LauncherValid(p) || invalid.Any(LaunchProfile.ValidPath) || !LauncherSuggestions.All(x => ValidTitle(x.Name)) ||
            !LaunchProfile.ValidPath(@"C:\Program Files\Game\游戏.EXE") || LaunchProfile.ValidProcess("foo*") ||
            !p.Matches(same, null, @"d:\play\SKY GAME.EXE") || !p.Matches(same, 55, null) ||
            p.Matches(same, null, @"D:\Elsewhere\Sky Game.exe") || p.Matches(same with { AppName = "Sky" }, 55, null) ||
            !(p with { ProcessName = LaunchProfile.NormalizeProcess("Sky-Win64.exe") }).Matches(same with { AppName = "Sky-Win64" }, null, null) ||
            JsonSerializer.Deserialize<LaunchProfile>(JsonSerializer.Serialize(p)) != p)
            throw new InvalidOperationException("本机路径或游戏绑定自检失败。");
    }

    private void LauncherCaptureCheck(GameWindow fixture, Action<string> log)
    {
        if (!testing || fixture.Pid != Environment.ProcessId || !fixture.Alive ||
            GameWindow.Inspect(fixture.Handle) is not { } window || window.Pid != fixture.Pid || window.Title != fixture.Title)
            throw new InvalidOperationException("自绘测试窗口未通过身份校验。");
        var profile = new LaunchProfile("山谷漫游", Environment.ProcessPath!, "", false);
        if (profile.FindWindow([window], null) != window || profile.FindWindow([window], Environment.ProcessId) != window ||
            (profile with { ExePath = Path.Combine(@"C:\LauncherTest", Path.GetFileName(profile.ExePath)) }).FindWindow([window], null) != null ||
            !LauncherBind(profile, window, false) || game?.Handle != fixture.Handle ||
            FullDisplayActive || CurrentGameId != profile.Name)
            throw new InvalidOperationException("自动绑定自绘游戏窗口失败。");
        log("Launcher verified fixture title, executable, PID, wrong-path rejection, window capture and game profile");
    }
}
