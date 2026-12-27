using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using GameAgent.Inference;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private Window? prompt;
    private bool dismissed;
    private string promptDraft = "";

    // Only the explicit text shortcut opens a focusable window. The tracking surface remains passive.
    private void TogglePrompt(GameWindow selected)
    {
        if (!ReferenceEquals(game, selected) || !selected.Focused) return;
        if (prompt != null) { dismissed = true; prompt.Close(); return; }
        if (!routing.Enabled(ModelChannel.Text))
        {
            Note.Text = "文本输入已关闭，可在「设置 → 输入」重新开启。";
            Say(Note.Text, 3200);
            return;
        }
        dismissed = false;
        PauseChat();
        Silence();
        CancelSpeech();
        Unbind();
        hud.Clear();
        hidden = false;
        var input = new TextBox { Text = promptDraft, MaxLength = 256, FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(input, "输入问题或委托");
        var go = new Button { Content = "发送", IsDefault = true, Style = (Style)FindResource("Primary"), Margin = new(10, 0, 0, 0) };
        var line = new DockPanel();
        DockPanel.SetDock(go, Dock.Right); line.Children.Add(go); line.Children.Add(input);
        var body = new StackPanel();
        string route = FullDisplayActive || GameModelOverride == RoutingPolicy.Local ||
            routing.Choice(ModelChannel.Text) == RoutingPolicy.Local ? "仅本机" :
            remote == null ? string.IsNullOrEmpty(GameModelOverride) ? "本机" : "已指定外部模型，请先启用对应服务" :
            HasRoutedModels ? $"按通道选择  ·  默认 {ShortName(remote.Label)}  ·  切换外部模型需确认" :
            $"{ActiveScope}  ·  {ShortName(remote.Label)}";
        var header = new DockPanel { Margin = new(0, 0, 0, 10) };
        header.Children.Add(new WhaleSignal { Width = 36, Height = 36, Margin = new(0, 0, 10, 0) });
        var scope = new StackPanel();
        scope.Children.Add(new TextBlock { Text = $"{(Companion == null ? "寻迹" : "鲸鲸")}  ·  提问或委托", FontWeight = FontWeights.SemiBold });
        scope.Children.Add(new TextBlock { Text = route, TextWrapping = TextWrapping.Wrap, FontSize = 12,
            Foreground = (Brush)FindResource("Subtle") });
        header.Children.Add(scope);
        body.Children.Add(header);
        var last = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 24, FontSize = 16 };
        last.SetBinding(TextBlock.TextProperty, new Binding("Text") { Source = ReplyText });
        double availableWidth = 570, historyHeight = 120;
        if (Native.Bounds(selected.Handle, out var bounds))
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            availableWidth = Math.Clamp(bounds.Width / dpi.DpiScaleX - 24, 220, 570);
            historyHeight = Math.Clamp(bounds.Height / dpi.DpiScaleY - 208, 0, 120);
        }
        var answer = new ScrollViewer { Content = last, MaxHeight = historyHeight, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new(0,0,0,10) };
        answer.SetBinding(VisibilityProperty, new Binding("Visibility") { Source = QuestionTile });
        body.Children.Add(answer);
        body.Children.Add(line);
        body.Children.Add(new TextBlock
        {
            Text = $"{PromptKey}  收起并保留草稿      回车  发送      Esc  取消",
            FontSize = 12, Foreground = (Brush)FindResource("Subtle"),
            Margin = new(1, 9, 0, 0), TextWrapping = TextWrapping.Wrap
        });
        var panel = new Window
        {
            Title = "寻迹 · 文字提问",
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            Width = availableWidth,
            SizeToContent = SizeToContent.Height,
            Content = new Border
            {
                Style = (Style)FindResource("Tile"), Padding = new(16, 13, 16, 12),
                Background = MarkTheme.Night.Paper, BorderBrush = MarkTheme.Night.Ink, CornerRadius = new(18), Child = body
            }
        };
        prompt = panel;
        panel.SizeChanged += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(panel).Handle;
            if (hwnd == 0 || !Native.Bounds(selected.Handle, out var r) || selected.Minimized) return;
            var scale = VisualTreeHelper.GetDpi(panel);
            int w = Math.Min(r.Width, (int)Math.Ceiling(panel.Width * scale.DpiScaleX)), h = (int)Math.Ceiling(panel.ActualHeight * scale.DpiScaleY);
            Native.SetWindowPos(hwnd, -1, r.Left + (r.Width - w) / 2, Math.Max(r.Top, r.Bottom - h - 65), w, h, 0x10);
        };
        panel.ContentRendered += (_, _) => { if (panel.IsActive) { input.Focus(); input.CaretIndex = input.Text.Length; } };
        void Dismiss(bool cancel)
        {
            if (cancel) { input.Clear(); EscapeTasks(); CancelAll(); }
            dismissed = true;
            if (!closing && ReferenceEquals(selected, game) && panel.IsActive) RestoreGame(this, new());
            if (panel.IsVisible) panel.Close();
        }
        panel.PreviewKeyDown += (_, e) =>
        {
            bool toggle = preferences.GameKeyEnabled && e.Key == Key.Oem3 && Keyboard.Modifiers == ModifierKeys.None;
            if (!toggle && e.Key != Key.Escape) return;
            e.Handled = true;
            if (!e.IsRepeat) Dismiss(!toggle);
        };
        panel.Deactivated += (_, _) => Dispatcher.InvokeAsync(() =>
        {
            if (panel.IsVisible && prompt == panel && !panel.IsActive && !selected.Focused) panel.Close();
        });
        panel.Closing += (_, _) =>
        {
            if (prompt == panel) { promptDraft = input.Text; prompt = null; }
        };
        go.Click += async (_, _) =>
        {
            string text = input.Text.Trim();
            if (text.Length == 0 || !panel.IsActive || closing || !ReferenceEquals(selected, game) || !selected.Alive) return;
            var destination = remote;
            RestoreGame(this, new());
            for (int i = 0; i < 30 && (!selected.Focused || source == null); i++)
            {
                if (closing || prompt != panel || !ReferenceEquals(selected, game) || destination != remote) return;
                await Task.Delay(40);
            }
            if (closing || prompt != panel || !ReferenceEquals(selected, game) || destination != remote || !selected.Focused || source == null)
            {
                Note.Text = "未回到游戏，问题尚未发送。"; return;
            }
            input.Clear();
            panel.Close();
            await Ask(text, fromGame: selected);
        };
        panel.Show();
        panel.Activate();
    }
}
