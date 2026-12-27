using System.Windows;
using System.Text.Json;

namespace GameAgent.Desktop;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string? Option(string key)
        {
            int i = Array.IndexOf(e.Args, key);
            return i >= 0 && i + 1 < e.Args.Length ? Path.GetFullPath(e.Args[i + 1]) : null;
        }
        string? report = Option("--self-test");
        try
        {
            string data = report ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameAgentNext");
            Directory.CreateDirectory(data);
            string? models = Option("--models");
            var app = new MainWindow(data, models, report != null, e.Args.Contains("--offline"));
            MainWindow = app;
            if (report == null)
            {
                app.Show();
                if (Option("--ohwhale") is string root) app.OpenWhale(root, Option("--whale-python"));
                if (e.Args.Contains("--connections")) app.OpenConnections();
                else if (e.Args.Contains("--workbuddy")) await app.StartWorkBuddy();
                if (e.Args.Contains("--stage-demo"))
                {
                    app.OpenBoard(false);
                    app.OpenStage(app, new());
                }
                else if (e.Args.Contains("--task-demo") || e.Args.Contains("--tasks"))
                    app.OpenBoard(e.Args.Contains("--task-demo"));
                else if (e.Args.Contains("--game-center")) app.OpenCenter(GameAgent.Session.GameCenterStore.Zero);
                else if (!e.Args.Contains("--connections")) app.OpenLauncher();
                return;
            }
            await app.SelfTest(report, e.Args.Contains("--capture-test"), e.Args.Contains("--vision-test"), e.Args.Contains("--center-test"), e.Args.Contains("--zero-window"), Option("--inventory-test"));
            int soak = Array.IndexOf(e.Args, "--soak-seconds");
            if (soak >= 0 && int.TryParse(e.Args.ElementAtOrDefault(soak + 1), out var duration) && duration is > 0 and <= 86400)
                await app.Soak(report, duration);
            app.Close();
        }
        catch (Exception ex)
        {
            if (report != null) File.WriteAllText(Path.Combine(report, "failure.txt"), ex.ToString());
            else MessageBox.Show(ex.Message, "无法启动寻迹", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }
}

internal sealed record Preferences(string? Models = null, string[]? Keys = null, bool? Offline = null,
    bool GameKeyEnabled = true, bool Proactive = true, int Pace = 1, bool StateOn = true, int StatePort = 38745,
    bool DarkMode = false, bool PlayStats = true)
{
    public static Preferences Read(string path)
    {
        try
        {
            if (new FileInfo(path) is { Exists: true, Length: < 8192 })
                return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }
    public void Write(string path)
    {
        File.WriteAllText(path + ".new", JsonSerializer.Serialize(this));
        File.Move(path + ".new", path, true);
    }
}
