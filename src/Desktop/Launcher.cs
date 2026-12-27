using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private bool popularGames;
    private ImageSource? launcherBackdrop;

    private Button LauncherAction(string label, Action action, string? style = null)
    {
        var b = new Button { Content = label, Padding = new(13, 7, 13, 7) };
        if (style != null) b.Style = (Style)FindResource(style);
        b.Click += (_, _) => action();
        return b;
    }

    private static TextBlock LauncherText(string text, double size = 14, bool bold = false, bool subtle = false)
    {
        var t = new TextBlock
        {
            Text = text, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center
        };
        t.SetResourceReference(TextBlock.ForegroundProperty, subtle ? "Subtle" : "Ink");
        return t;
    }

    private static void LauncherDock(DockPanel p, FrameworkElement e, Dock side, int gap = 0)
    {
        DockPanel.SetDock(e, side);
        if (gap > 0) e.Margin = new(side == Dock.Right ? gap : 0, 0, side == Dock.Left ? gap : 0, 0);
        p.Children.Add(e);
    }

    private void PickRunningGame()
    {
        Navigate(HomeTab, new());
        if (Home.IsVisible) SelectWindow(this, new());
    }

    private Border LauncherHero(LaunchProfile? profile)
    {
        launcherBackdrop ??= FrameImages.Image(new Practice().Next(out _));
        var host = new Border { Height = 184, CornerRadius = new(16), Margin = new(0, 1, 0, 21),
            Background = new SolidColorBrush(Color.FromRgb(15, 28, 47)) };
        var layers = new Grid();
        host.Child = layers;
        layers.Children.Add(new Border
        {
            Width = 327, HorizontalAlignment = HorizontalAlignment.Right, CornerRadius = new(16),
            Background = new ImageBrush(launcherBackdrop) { Stretch = Stretch.Fill }
        });
        var fade = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 0) };
        fade.GradientStops.Add(new(Color.FromRgb(15, 28, 47), 0));
        fade.GradientStops.Add(new(Color.FromRgb(15, 28, 47), .07));
        fade.GradientStops.Add(new(Color.FromArgb(0, 15, 28, 47), .49));
        layers.Children.Add(new Border { Width = 327, HorizontalAlignment = HorizontalAlignment.Right, Background = fade });
        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        layers.Children.Add(new Border { Padding = new(26, 15, 220, 15), Child = body });
        bool waiting = launchWait != null;
        void Line(string value, int size, bool bold, int bottom, bool muted = false)
        {
            var t = LauncherText(value, size, bold);
            t.Foreground = muted ? new SolidColorBrush(Color.FromRgb(198, 213, 231)) : Brushes.White;
            t.Margin = new(0, 0, 0, bottom); t.HorizontalAlignment = HorizontalAlignment.Left;
            t.MaxWidth = 423; t.ToolTip = value;
            body.Children.Add(t);
        }
        Line(waiting ? "正在寻找游戏窗口" : profile == null ? "本地游戏" : "快速开始", 13, false, 5, true);
        Line(waiting ? pendingTitle : profile?.Name ?? "下一局，玩什么？", 26, true, 7);
        Line(waiting ? "等待窗口出现，最长 15 秒。取消不会退出游戏。" :
            profile != null ? $"自动绑定   /   {profile.Target}.exe" :
            "选择本地游戏程序，也可以直接连接运行中的窗口。", 13, false, 17, true);
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        var primary = LauncherAction(waiting ? "取消连接" : profile == null ? "添加本地游戏" : "开始游戏", () =>
        {
            if (waiting) launchWait?.Cancel();
            else if (profile == null) ConfigureLauncherPath("");
            else LaunchConfigured(profile.Name);
        }, "Primary");
        primary.Background = Brushes.White; primary.Foreground = new SolidColorBrush(Color.FromRgb(19, 30, 45));
        primary.Resources["Over"] = Brushes.Gainsboro;
        bar.Children.Add(primary);
        if (!waiting)
        {
            var other = profile == null ? LauncherAction("连接运行中的窗口", PickRunningGame) :
                LauncherAction("游戏配置", () => ConfigureGame(profile.Name));
            other.Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));
            other.Resources["Hover"] = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255));
            other.Foreground = Brushes.White; other.Margin = new(10, 0, 0, 0);
            bar.Children.Add(other);
        }
        body.Children.Add(bar);
        return host;
    }

    private FrameworkElement LauncherRow(string name, string detail, bool installed)
    {
        var panel = new DockPanel { Margin = new(3, 12, 0, 12) };
        var play = LauncherAction(installed ? "开始游戏" : "关联路径", () => LaunchConfigured(name));
        play.MinWidth = 90;
        AutomationProperties.SetName(play, name + " · " + play.Content);
        LauncherDock(panel, play, Dock.Right, 8);
        LauncherDock(panel, LauncherAction("游戏配置", () => ConfigureGame(name), "Ghost"), Dock.Right, 3);
        LauncherDock(panel, LauncherAction("新聊天", () => NewGameChat(name), "Ghost"), Dock.Right, 3);
        if (installed) LauncherDock(panel, LauncherAction("路径", () => ConfigureLauncherPath(name), "Ghost"), Dock.Right, 3);
        var letter = LauncherText(System.Globalization.StringInfo.GetNextTextElement(name), 17, true);
        letter.HorizontalAlignment = HorizontalAlignment.Center;
        var tile = new Border { Child = letter, Width = 41, Height = 41, CornerRadius = new(11) };
        tile.SetResourceReference(Border.BackgroundProperty, "Soft");
        LauncherDock(panel, tile, Dock.Left, 14);
        var title = LauncherText(name, 15, true);
        title.ToolTip = name;
        var secondary = LauncherText(detail, 12, false, true);
        secondary.Margin = new(0, 5, 0, 0); secondary.ToolTip = detail;
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 8, 0) };
        stack.Children.Add(title); stack.Children.Add(secondary); panel.Children.Add(stack);
        var row = new Border { Child = panel, BorderThickness = new(0, 0, 0, 1) };
        row.SetResourceReference(BorderBrushProperty, "Edge");
        return row;
    }

    private void RefreshLauncher()
    {
        var saved = ReadLauncher();
        var games = saved ?? [];
        bool waiting = launchWait != null;
        var body = new StackPanel();
        LauncherHost.Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = body
        };
        var top = new DockPanel { LastChildFill = false, Margin = new(0, 0, 0, 16), IsEnabled = !waiting };
        void Tab(string title, bool popular)
        {
            var tab = LauncherAction(title, () => { popularGames = popular; RefreshLauncher(); }, "Ghost");
            if (popularGames == popular)
            {
                tab.SetResourceReference(BackgroundProperty, "Selected");
                tab.FontWeight = FontWeights.SemiBold;
            }
            LauncherDock(top, tab, Dock.Left, 3);
        }
        Tab("本地游戏", false); Tab("热门游戏", true);
        LauncherDock(top, LauncherAction("＋ 添加游戏", () => ConfigureLauncherPath(""), "Primary"), Dock.Right, 8);
        LauncherDock(top, LauncherAction("从运行中添加", () =>
        {
            if (!testing && PickRunningPath(this) is string file) ConfigureLauncherPath("", file);
        }, "Ghost"), Dock.Right);
        LauncherDock(top, LauncherAction("选择游戏窗口", PickRunningGame, "Ghost"), Dock.Right);
        body.Children.Add(top);
        if (!popularGames || waiting) body.Children.Add(LauncherHero(games.FirstOrDefault()));
        if (saved == null) { Note.Text = "无法读取本机游戏列表。原文件已保留，暂时不能保存。"; return; }
        var list = new StackPanel { IsEnabled = !waiting };
        body.Children.Add(list);
        bool showCatalog = popularGames || games.Count == 0;
        var bar = new DockPanel { Margin = new(0, 0, 0, 5) };
        var search = new TextBox { Width = 163, MaxLength = 64, MinHeight = 32,
            ToolTip = "按游戏名或进程名查找", Padding = new(10, 5, 10, 5) };
        AutomationProperties.SetName(search, "搜索游戏");
        LauncherDock(bar, search, Dock.Right, 9);
        LauncherDock(bar, LauncherText("搜索", 13, false, true), Dock.Right);
        var heading = LauncherText(popularGames ? "热门游戏" : showCatalog ? "从热门游戏开始" : $"我的游戏  ·  {games.Count}", 17, true);
        bar.Children.Add(heading); list.Children.Add(bar);
        if (showCatalog)
        {
            var hint = LauncherText("精选清单，非实时榜单。关联已安装游戏的启动程序后，即可一键开始。", 13, false, true);
            hint.Margin = new(0, 0, 0, 10); list.Children.Add(hint);
        }
        var rows = new StackPanel(); list.Children.Add(rows);
        void Filter()
        {
            rows.Children.Clear();
            string term = search.Text.Trim();
            if (showCatalog)
            {
                foreach (var (id, category) in LauncherSuggestions)
                {
                    var item = games.FirstOrDefault(x => SameGameName(x.Name, id));
                    if (!($"{id} {category} {item?.Target}".Contains(term, StringComparison.OrdinalIgnoreCase))) continue;
                    rows.Children.Add(LauncherRow(id, category + (item == null ? "" : "   ·   已关联"), item != null));
                    if (!popularGames && rows.Children.Count >= 3) break;
                }
                if (!popularGames)
                {
                    var more = LauncherAction("浏览全部热门游戏  →", () => { popularGames = true; RefreshLauncher(); }, "Ghost");
                    more.HorizontalAlignment = HorizontalAlignment.Left; more.Margin = new(0, 9, 0, 0);
                    if (rows.Children.Count > 0) rows.Children.Add(more);
                }
            }
            else foreach (var item in games)
            {
                if (!(item.Name + " " + item.Target).Contains(term, StringComparison.OrdinalIgnoreCase)) continue;
                rows.Children.Add(LauncherRow(item.Name, item.Target + ".exe   ·   " +
                    (item.FullScreen ? "未绑定时全屏预览" : "仅绑定窗口"), true));
            }
            if (rows.Children.Count == 0)
            {
                var empty = LauncherText("没有匹配结果，试试添加本地游戏。", 14, false, true);
                empty.Margin = new(0, 28, 0, 24); rows.Children.Add(empty);
            }
        }
        search.TextChanged += (_, _) => Filter();
        Filter();
        if (waiting) Note.Text = "离开此页将取消连接。游戏会继续运行。";
        else if (Note.Text.Length == 0 || Note.Text.StartsWith("未连接窗口") || Note.Text.StartsWith("离开此页"))
            Note.Text = "优先绑定游戏窗口。未绑定时默认在本机预览整个显示器，可在路径设置中关闭。";
    }
}
