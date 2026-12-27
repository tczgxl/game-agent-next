using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using System.Runtime.InteropServices;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private string? looseGame;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    private void ApplyAppearance()
    {
        bool dark = preferences.DarkMode;
        var resources = Application.Current.Resources;
        foreach (var (key, light, night) in new (string,string,string)[] {
            ("Bg", "#FFFFFF", "#1E1E1E"),
            ("Panel", "#FAFAFA", "#242424"),
            ("Side", "#F7F7F7", "#181818"),
            ("Soft", "#F3F3F3", "#2B2B2B"),
            ("Hover", "#EEEEEE", "#353535"),
            ("Selected", "#E9E9E9", "#333333"),
            ("Ink", "#1C1C1C", "#F6F6F6"),
            ("Mint", "#202020", "#F2F2F2"),
            ("Subtle", "#646464", "#B5B5B5"),
            ("Edge", "#E6E6E6", "#373737"),
            ("Stroke", "#D6D6D6", "#494949"),
            ("Muted", "#777777", "#ABABAB"),
            ("ThumbFill", "#BBBBBB", "#666666"),
            ("Over", "#383838", "#E4E4E4"),
            ("OverlayFill", "#25191919", "#39FFFFFF"),
        })
        {
            var ink = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? night : light));
            ink.Freeze();
            resources[key] = ink;
        }
        Moon.Visibility = dark ? Visibility.Collapsed : Visibility.Visible;
        Sun.Visibility = dark ? Visibility.Visible : Visibility.Collapsed;
        ThemeButton.ToolTip = dark ? "切换为浅色" : "切换为深色";
        if (new WindowInteropHelper(this).Handle != 0) SyncTitleBar();
        else SourceInitialized += (_, _) => SyncTitleBar();
    }

    private void SyncTitleBar()
    {
        int dark = preferences.DarkMode ? 1 : 0;
        DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, sizeof(int));
    }

    private void SwitchTheme(object sender, RoutedEventArgs e)
    {
        preferences = preferences with { DarkMode = !preferences.DarkMode };
        ApplyAppearance();
        if (!testing)
        {
            try { preferences.Write(settingsPath); }
            catch (Exception e1) when (e1 is IOException or UnauthorizedAccessException)
            { Note.Text = "主题已切换，未能保存外观设置。"; }
        }
    }

    private void ToggleSidebar(object s, RoutedEventArgs e)
    {
        bool collapse = SideRail.Visibility == Visibility.Visible;
        SideRail.Visibility = collapse ? Visibility.Collapsed : Visibility.Visible;
        ExpandRail.Visibility = collapse ? Visibility.Visible : Visibility.Collapsed;
        (collapse ? ExpandRail : (FrameworkElement)SideRail).MoveFocus(new(FocusNavigationDirection.First));
    }

    private void NewChat(object s, RoutedEventArgs e)
    {
        if (!Home.IsVisible) ShowHome(s, e);
        if (!Home.IsVisible) return;
        ClearAnswer(s, e);
        promptDraft = "";
        Note.Text = "";
        Query.Focus();
    }

    private void ShellKeys(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || e.IsRepeat) return;
        if (e.Key == Key.B) ToggleSidebar(sender, new());
        else if (e.Key == Key.N) NewChat(sender, new());
        else return;
        e.Handled = true;
    }

    private void AddScreenshot(object sender, RoutedEventArgs e)
    {
        string draft = Query.Text;
        OpenImage(sender, e);
        if (Query.Text.Length == 0 && draft.Length > 0) Query.Text = draft;
        Query.CaretIndex = Query.Text.Length;
        Query.Focus();
    }

    private void UpdateScopeName()
    {
        ScopeName.Text = CurrentGameId == "通用问答" ? "通用模式" : CurrentGameId;
        IdleTitle.Text = CurrentGameId == "通用问答" ? "今天想玩什么？" : "想聊聊这款游戏吗？";
        ComposerHint.Text = game != null || Idle.Visibility != Visibility.Visible
            ? "说说你想了解的地方…" : "提个问题，或者告诉我需要留意什么…";
    }

    // Free-form chat and screenshots can share a game notebook without a running executable.
    // A connected game uses the existing session-only alias and never inherits a loose selection.
    private void PickGameScope(object s, RoutedEventArgs e)
    {
        if (FullDisplayActive) { Note.Text = "请停止全屏预览后再切换游戏。"; return; }
        if (game != null) { ShowMemory(s,e); if (MemoryPanel.IsVisible) GameAlias.Focus(); return; }
        if (demo != null) { Note.Text = "先停止跟踪练习，再切换游戏。"; return; }
        var name = new TextBox { MaxLength=48, Margin=new(0,14,0,8), Text=ValidTitle(CurrentGameId) ? CurrentGameId : "" };
        System.Windows.Automation.AutomationProperties.SetName(name,"游戏名称");
        var choices = new ListBox { MaxHeight=175, BorderThickness=new(0), Background=Brushes.Transparent,
            ItemsSource=memories.Games.Concat(gameCenter.Games).Append(GameAgent.Session.GameCenterStore.Zero).DistinctBy(GameAgent.Session.GameCenterStore.Key).Where(x => x is not ("跟踪练习" or "通用问答" or "未识别窗口"))
                .OrderBy(x => x).ToArray(), Margin=new(0,0,0,8) };
        choices.SelectionChanged += (_,_) => { if (choices.SelectedItem is string id) name.Text = id; };
        var help = new TextBlock { Style=(Style)FindResource("Sub"),
            Text = "输入游戏名称，分别管理对话、笔记和目标。切换后清空对话界面、静态画面并重置分享。游戏名不会自动附在外部提问里。" +
                (active == null ? "" : "当前攻略也会停用。") };
        var area = new StackPanel { Margin=new(23) };
        var buttons = new DockPanel { LastChildFill=false, Margin=new(0,5,0,0) };
        var reset = new Button { Content="回到通用", Style=(Style)FindResource("Ghost") };
        var ok = new Button { Content="使用此游戏", Style=(Style)FindResource("Primary"), IsDefault=true };
        var cancel = new Button { Content="取消", IsCancel=true, Margin=new(0,0,9,0) };
        DockPanel.SetDock(ok,Dock.Right); DockPanel.SetDock(cancel,Dock.Right);
        buttons.Children.Add(ok); buttons.Children.Add(cancel); buttons.Children.Add(reset);
        area.Children.Add(help); area.Children.Add(name); area.Children.Add(choices); area.Children.Add(buttons);
        var dialog = new Window { Title="切换游戏", Owner=this, WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=454, SizeToContent=SizeToContent.Height, ResizeMode=ResizeMode.NoResize, ShowInTaskbar=false, Content=area };
        string? selection = null;
        ok.Click += (_, _) =>
        {
            if (!ValidTitle(name.Text.Trim())) { help.Text="请用 1 至 48 个字的游戏名称，或点「回到通用」。"; name.Focus(); return; }
            selection = name.Text.Trim();
            dialog.DialogResult = true;
        };
        reset.Click += (_,_) => dialog.DialogResult = true;
        dialog.Loaded += (_,_) => { name.Focus(); name.SelectAll(); };
        if (dialog.ShowDialog() == true) UseScope(selection);
    }

    private static bool ValidTitle(string text) => text.Length is > 0 and <= 48 &&
        text is not ("通用问答" or "未识别窗口" or "跟踪练习") &&
        Regex.IsMatch(text, @"\A[\p{L}\p{M}\p{Nd} _.'’·:()（）&！!+：-]+\z");

    private void UseScope(string? value)
    {
        if (game != null || FullDisplayActive || demo != null || value != null && !ValidTitle(value)) return;
        if (stillOwner != null && stillOwner != (value ?? "通用问答")) Stop();
        if (active == null && string.Equals(looseGame,value,StringComparison.OrdinalIgnoreCase)) return;
        EndBoard(); RevokeExtras(); CancelAll(); Query.Clear(); promptDraft = localDraft = "";
        looseGame = value;
        if (active != null) PackPicker.SelectedIndex = 0;
        BindBoard(); RefreshRoute(); Instructions(); UpdateRecentGames();
        Note.Text = "";
    }
}
