using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Diagnostics;
using Microsoft.Win32;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private static bool CanLaunchFile(string path)
    {
        if (!LaunchProfile.ValidPath(path) || !LocalDirectory(path) || !File.Exists(path)) return false;
        return !string.Equals(path, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
    }

    private string? PickRunningPath(Window owner)
    {
        var dialog = new Window
        {
            Owner = owner, Title = "从运行中添加", ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Width = 688, Height = 450,
            MinWidth = 420, MinHeight = 320
        };
        var list = new ListBox { DisplayMemberPath = "Label", BorderThickness = new(0), Margin = new(0, 10, 0, 14) };
        list.SetResourceReference(ListBox.BackgroundProperty, "Bg");
        list.SetResourceReference(ListBox.ForegroundProperty, "Ink");
        var body = new DockPanel { Margin = new(22) };
        var hint = new TextBlock
        {
            Text = "从运行中的窗口读取游戏路径，不采集画面。在下一步确认游戏名称和程序后才会保存。",
            Style = (Style)FindResource("Sub")
        };
        LauncherDock(body, hint, Dock.Top);
        var bar = new DockPanel { LastChildFill = false };
        string? result = null;
        var choose = LauncherAction("使用此程序", () =>
        {
            if (list.SelectedItem is not GameWindow chosen) return;
            if (chosen.Alive)
            {
                try
                {
                    using var proc = Process.GetProcessById((int)chosen.Pid);
                    if (proc.MainModule?.FileName is { } path && CanLaunchFile(path) && chosen.Alive)
                    {
                        result = path;
                        dialog.DialogResult = true;
                        return;
                    }
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException or NotSupportedException) { }
            }
            hint.Text = "窗口已关闭或无法读取程序路径。请刷新，或取消后使用「浏览」选择游戏文件。";
        }, "Primary");
        choose.IsEnabled = false;
        choose.IsDefault = true;
        list.SelectionChanged += (_, _) => choose.IsEnabled = list.SelectedItem is GameWindow;
        void Refresh() => list.ItemsSource = GameWindow.Visible();
        LauncherDock(bar, choose, Dock.Right, 8);
        var cancel = LauncherAction("取消", () => dialog.DialogResult = false, "Ghost");
        cancel.IsCancel = true;
        LauncherDock(bar, cancel, Dock.Right);
        LauncherDock(bar, LauncherAction("刷新", Refresh), Dock.Left);
        LauncherDock(body, bar, Dock.Bottom);
        body.Children.Add(list);
        dialog.Content = body;
        Refresh();
        return dialog.ShowDialog() == true ? result : null;
    }

    private void ConfigureLauncherPath(string gameName, string? selectedFile = null)
    {
        if (launchWait != null || closing || testing) return;
        var initial = LauncherEntry(gameName);
        var dialog = new Window
        {
            Owner = this, Title = initial == null ? "添加本地游戏" : "启动路径与窗口",
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Width = 560, MaxHeight = Math.Min(660, SystemParameters.WorkArea.Height),
            ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.Height
        };
        var pane = new StackPanel { Margin = new(24, 19, 24, 22) };
        dialog.Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = pane };

        void Label(string label)
        {
            var t = LauncherText(label, 13, true);
            t.Margin = new(0, 14, 0, 7); pane.Children.Add(t);
        }
        TextBlock Description(string label)
        {
            var t = new TextBlock { Text = label, Style = (Style)FindResource("Sub"), Margin = new(0, 5, 0, 0) };
            pane.Children.Add(t); return t;
        }
        pane.Children.Add(LauncherText(initial == null ? "关联游戏程序" : "启动与采集", 20, true));
        Description("只选择你信任的本地 .exe 文件。路径保存在当前用户的电脑中。");
        Label("游戏名称");
        string proposedName = selectedFile == null ? "" : Path.GetFileNameWithoutExtension(selectedFile);
        var name = new TextBox { Text = gameName.Length == 0 && ValidTitle(proposedName) ? proposedName : gameName, IsReadOnly = gameName != "", MaxLength = 48 };
        AutomationProperties.SetName(name, "游戏名称");
        pane.Children.Add(name);
        Label("启动路径");
        var path = new TextBox { Text = selectedFile ?? initial?.ExePath ?? "", MaxLength = 1024 };
        AutomationProperties.SetName(path, "启动路径");
        var line = new DockPanel();
        string autoName = proposedName;
        void Browse()
        {
            var pick = new OpenFileDialog
            {
                Title = "选择本地游戏程序", Filter = "游戏程序 (*.exe)|*.exe",
                CheckFileExists = true, Multiselect = false
            };
            if (pick.ShowDialog(dialog) != true) return;
            path.Text = pick.FileName;
            path.CaretIndex = path.Text.Length;
            if (!name.IsReadOnly && (string.IsNullOrWhiteSpace(name.Text) || name.Text == autoName))
            {
                string proposed = Path.GetFileNameWithoutExtension(path.Text);
                if (ValidTitle(proposed)) name.Text = autoName = proposed;
            }
        }
        LauncherDock(line, LauncherAction("浏览…", Browse), Dock.Right, 9);
        line.Children.Add(path); pane.Children.Add(line);
        Label("绑定进程   ·   可选");
        var target = new TextBox { Text = initial?.ProcessName ?? "", MaxLength = 164 };
        AutomationProperties.SetName(target, "绑定进程");
        pane.Children.Add(target);
        Description("留空将匹配所选程序。如果游戏经启动器打开，可填写游戏进程名，例如 Game-Win64.exe。指定其他进程时按同名窗口匹配。");
        var full = new CheckBox
        {
            Content = "未能绑定窗口时，自动切换至全屏预览",
            IsChecked = initial?.FullScreen ?? true, Margin = new(0, 16, 0, 0)
        };
        pane.Children.Add(full);
        Description("全屏可能包含其他应用和通知。此模式仅在本机分析，不会把画面传到外部模型。可随时停止。");
        var hint = Description("");
        hint.Visibility = Visibility.Collapsed;
        bool start = false;
        void Warn(string value)
        {
            hint.Visibility = Visibility.Visible;
            hint.Text = value;
            hint.FontWeight = FontWeights.SemiBold;
        }
        void Save(bool begin)
        {
            string title = name.Text.Trim();
            string executable = path.Text.Trim().Trim('"');
            string process = LaunchProfile.NormalizeProcess(target.Text);
            if (!ValidTitle(title)) { Warn("请填写 1 至 48 个字的游戏名称，避免特殊符号。"); name.Focus(); return; }
            if (!CanLaunchFile(executable))
            {
                Warn("请选择已安装的本地游戏 .exe，不要附加参数、启动链接或快捷方式。");
                path.Focus(); return;
            }
            if (!LaunchProfile.ValidProcess(process)) { Warn("请填写单个进程名称，或留空使用所选的程序。"); target.Focus(); return; }
            if (initial == null && LauncherEntry(title) != null)
            {
                Warn("已存在同名游戏。可以更换名称，或从本地列表编辑原有路径。"); name.Focus(); return;
            }
            if (!LauncherSave(title, new(title, executable, process, full.IsChecked == true)))
            {
                Warn("保存失败。请检查文件权限和游戏数量，本机最多保留 200 个路径。"); return;
            }
            gameName = title;
            start = begin;
            dialog.DialogResult = true;
        }
        var actions = new DockPanel { Margin = new(0, 20, 0, 0), LastChildFill = false };
        LauncherDock(actions, LauncherAction("保存并开始", () => Save(true), "Primary"), Dock.Right, 8);
        var save = LauncherAction("保存", () => Save(false));
        save.IsDefault = true;
        LauncherDock(actions, save, Dock.Right, 8);
        var cancel = LauncherAction("取消", () => dialog.DialogResult = false, "Ghost");
        cancel.IsCancel = true; LauncherDock(actions, cancel, Dock.Right);
        if (initial != null)
        {
            LauncherDock(actions, LauncherAction("移除路径", () =>
            {
                if (MessageBox.Show(dialog, "从本地游戏列表移除此路径？游戏文件、配置和记忆都会保留。",
                    "移除路径", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                if (!LauncherSave(initial.Name, null)) { Warn("移除失败，请检查文件权限。"); return; }
                dialog.DialogResult = true;
            }, "Ghost"), Dock.Left);
        }
        pane.Children.Add(actions);
        dialog.Loaded += (_, _) => { path.Focus(); path.CaretIndex = path.Text.Length; };
        if (dialog.ShowDialog() != true) return;
        popularGames = false;
        UpdateRecentGames();
        if (LauncherHost.IsVisible) RefreshLauncher();
        if (start) LaunchConfigured(gameName);
    }
}
