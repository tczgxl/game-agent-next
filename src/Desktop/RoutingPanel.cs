using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using GameAgent.Inference;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private sealed record ModelOption(string Id, string Display);

    private void RefreshRouting(string tab = "输入")
    {
        if (tab == "快捷键") { ShowKeys(); return; }
        if (tab == "其他") { ShowOtherSettings(); return; }
        if (tab is "AI来源" or "来源") tab = "AI 来源";
        var stack = new StackPanel();
        var scroll = new ScrollViewer
        {
            Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        RoutingHost.Content = scroll;
        var nav = new WrapPanel { Margin = new(0, 0, 0, 16) };
        foreach (var name in new[] { "输入", "输出", "AI 来源", "快捷键", "其他" })
        {
            var button = RouteButton(name, () => RefreshRouting(name), name == tab ? "Primary" : "Ghost");
            button.MinWidth = 76;
            button.Margin = new(0, 0, 6, 0);
            nav.Children.Add(button);
        }
        stack.Children.Add(nav);
        if (tab == "AI 来源")
        {
            RouteSources(stack);
            return;
        }
        bool input = tab == "输入";
        var section = new StackPanel();
        var top = new DockPanel();
        var change = RouteButton("管理来源", () => RefreshRouting("AI 来源"));
        DockPanel.SetDock(change, Dock.Right); top.Children.Add(change);
        top.Children.Add(RouteText(input ? "输入通道" : "输出通道", "Heading"));
        section.Children.Add(top);
        string defaultName = remote == null ? "本机问答" : ShortName(remote.Label);
        section.Children.Add(RouteText("默认模型    " + defaultName +
            (string.IsNullOrEmpty(GameModelOverride) ? "" : "     /     当前游戏    " +
                (GameModelOverride == RoutingPolicy.Local ? "仅本机" : ShortName(GameModelOverride))), "Sub", 4));
        if (input)
        {
            RouteRow(section, ModelChannel.Image, "图像", "分析窗口或截图。关闭后仅保留本机预览和手动选框。");
            RouteRow(section, ModelChannel.Text, "文本", "处理输入框里的问题。命中本机指令时不调用外部模型。");
            RouteRow(section, ModelChannel.State, "游戏状态 API",
                stateApi == null ? "状态插件未连接。到「状态接口」启用读取，分享需单独授权。" :
                    "结合与当前帧匹配的游戏状态回答。对外分享需要单独授权。");
            RouteRow(section, ModelChannel.Speech, "语音",
                speech.IsInstalled ? "Vosk 本机听写。模型只接收转写文字，不上传录音。" : "请先安装 Vosk 本机听写。可为转写后的文字指定模型。");
        }
        else
        {
            RouteRow(section, ModelChannel.Voice, "语音", "在本机合成语音。鲸鲸模式需加载角色，亦可单独用系统语音。");
            RouteRow(section, ModelChannel.Dialog, "对话框", "控制游戏内回答字幕。主窗口保留文字与发送记录。");
            RouteRow(section, ModelChannel.Box, "框选提示", "圈选目标、箭头与定位。手动选框始终可用。");
            RouteRow(section, ModelChannel.Label, "标注", "在已确认的物品或按钮旁显示短留言。");
        }
        stack.Children.Add(RouteCard(section));
        var shortcuts = new WrapPanel { Margin = new(0, 16, 0, 11) };
        shortcuts.Children.Add(RouteButton(input ? "状态接口" : "标注样式", () => Navigate(PlayTab, new())));
        shortcuts.Children.Add(RouteButton("本地模型与语音", () => Navigate(ModelsTab, new())));
        if (!input && routing.Enabled(ModelChannel.Voice) && (SystemVoice || Companion != null))
            shortcuts.Children.Add(RouteButton("试听", () => PreviewWhale(this, new())));
        shortcuts.Children.Add(RouteButton("恢复默认", () =>
        {
            routing = new();
            ApplyRouting(null);
            RefreshRouting(tab);
        }, "Ghost"));
        stack.Children.Add(shortcuts);
        stack.Children.Add(RouteText("每次仅向一个模型提问。仅本机优先，其次按游戏、标注或框选、图像、状态、语音或文本、对话框的顺序选用已指定的模型。", "Sub"));
        stack.Children.Add(RouteText("通道开关和本机偏好自动保存。外部模型仅在本次连接中可选，切换外部目标会先请求确认。", "Sub", 3));
    }

    private void RouteSources(StackPanel host)
    {
        var headline = new StackPanel();
        headline.Children.Add(RouteText(remote == null ? "本机问答" : "已启用    " + ShortName(remote.Label), "Heading"));
        headline.Children.Add(RouteText(forceOffline ? "本次以离线模式启动，外部服务不可用。" :
            FullDisplayActive ? "全屏预览中，图像和问答仅在本机处理。" :
            remote == null ? "可离线查攻略或使用本机视觉模型。安装后也能直接进行文字问答。" :
            $"当前授权    {ActiveScope}。停止外部服务会清除临时密钥及通道中的外部模型。", "Sub", 6));
        if (remote != null)
        {
            if (!isMagpie && !forceOffline)
            {
                headline.Children.Add(RouteText("同一 API 地址和协议下的其他模型 ID，仅本次连接可用。请勿填写密钥。", "Sub", 12));
                var line = new DockPanel { Margin = new(0, 8, 0, 0) };
                var extra = new TextBox { MaxLength = 180, Margin = new(0, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(extra, "同一 API 的模型 ID");
                var add = RouteButton("添加本次模型", () =>
                {
                    if (remote == null || isMagpie || forceOffline) return;
                    string id = extra.Text.Trim();
                    if (!RoutingPolicy.ValidSessionModel(id, ApiSecret.Password))
                    {
                        Note.Text = "请填写有效的模型 ID，不能包含密钥、空格或保留名称。";
                        return;
                    }
                    if (id == remote.Client.ModelId || sessionApiModels.Contains(id))
                    {
                        Note.Text = "本次连接已包含该模型。";
                        return;
                    }
                    if (sessionApiModels.Count >= 16) { Note.Text = "本次连接最多可添加 16 个模型。"; return; }
                    sessionApiModels.Add(id);
                    extra.Clear();
                    Note.Text = $"已添加 {ShortName(id)}，可在输入或输出通道中选用。尚未验证其能力。";
                });
                DockPanel.SetDock(add, Dock.Right);
                line.Children.Add(add);
                line.Children.Add(extra);
                headline.Children.Add(line);
            }
            var local = RouteButton("切回本机", () =>
            {
                UseLocal(this, new());
                RefreshRouting("AI 来源");
            });
            local.HorizontalAlignment = HorizontalAlignment.Left;
            local.Margin = new(0, 14, 0, 0);
            headline.Children.Add(local);
        }
        host.Children.Add(RouteCard(headline));
        void Source(string name, string detail, string label, Action go, bool locked = false)
        {
            var line = new DockPanel();
            var btn = RouteButton(label, go);
            btn.IsEnabled = !locked;
            btn.MinWidth = 112;
            DockPanel.SetDock(btn, Dock.Right);
            line.Children.Add(btn);
            var copy = new StackPanel { Margin = new(0, 0, 18, 0) };
            copy.Children.Add(RouteText(name, "Heading"));
            copy.Children.Add(RouteText(detail, "Sub", 5));
            line.Children.Add(copy);
            var tile = RouteCard(line);
            tile.Margin = new(0, 14, 0, 0);
            host.Children.Add(tile);
        }
        Source("本地模型", "管理 Qwen3-VL、Vosk 及鲸鲸语音。", "管理本地组件", () => Navigate(ModelsTab, new()));
        Source("Magpie 中转", "连接本机网关并选择 WorkBuddy、Codex 等模型。网关服务可能转发到云端。", "配置中转",
            () => OpenRouteProvider(true), forceOffline);
        Source("自定义 API", "填写兼容接口、密钥和模型 ID，支持 Chat Completions 或 Responses。", "配置 API",
            () => OpenRouteProvider(false), forceOffline);
        host.Children.Add(RouteText("连接服务后，返回「输入」或「输出」按通道选择模型。全屏预览不会传到外部。", "Sub", 15));
    }

    private void OpenRouteProvider(bool gateway)
    {
        if (forceOffline || connecting != null) return;
        if (isMagpie != gateway)
        {
            if ((remote != null || HasSecret()) && MessageBox.Show(this,
                "切换来源会结束本次外部连接并清空临时密钥，继续吗？", "切换来源",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            ResetConnector(gateway);
        }
        Navigate(CloudTab, new());
    }

    private void RouteRow(StackPanel panel, ModelChannel channel, string title, string detail)
    {
        var line = new DockPanel { Margin = new(0, 17, 0, 0) };
        var active = new CheckBox
        {
            IsChecked = routing.Enabled(channel), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "启用" + title, Margin = new(0, 0, 14, 0)
        };
        AutomationProperties.SetName(active, "启用" + title);
        DockPanel.SetDock(active, Dock.Left);
        line.Children.Add(active);
        List<ModelOption> options = channel == ModelChannel.Voice
            ? [new("", "鲸鲸  ·  自动回退系统语音"), new(RoutingPolicy.SystemVoice, "Windows 中文语音")]
            : [new("", "继承默认"), new(RoutingPolicy.Local, "仅本机  ·  Qwen3-VL")];
        if (channel != ModelChannel.Voice && remote != null && !forceOffline)
        {
            bool visual = channel is ModelChannel.Image or ModelChannel.Box or ModelChannel.Label;
            var textOnly = catalog.Where(x => x.Images == false).Select(x => x.Id).ToHashSet();
            foreach (string id in GameModelChoices().Skip(2))
            {
                if (visual && (textOnly.Contains(id) || id == remote.Client.ModelId && !remote.CanAttach)) continue;
                options.Add(new(id, ShortName(id)));
            }
        }
        var selected = options.FindIndex(x => x.Id == routing.Choice(channel));
        var picker = new ComboBox
        {
            Width = 246, ItemsSource = options, DisplayMemberPath = nameof(ModelOption.Display),
            SelectedIndex = Math.Max(selected, 0), MaxDropDownHeight = 280, IsEnabled = active.IsChecked == true,
            Margin = new(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = selected < 0 ? "继承默认" : options[selected].Id.Length > 0 ? options[selected].Id : options[selected].Display
        };
        AutomationProperties.SetName(picker, title + "模型");
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is not ModelOption option) return;
            if (option.Id.Length == 0) routing.Models.Remove(channel);
            else routing.Models[channel] = option.Id;
            picker.ToolTip = option.Id.Length > 0 ? option.Id : option.Display;
            ApplyRouting(channel);
            if (channel == ModelChannel.Voice) RefreshRouting("输出");
        };
        active.Click += (_, _) =>
        {
            picker.IsEnabled = active.IsChecked == true;
            if (picker.IsEnabled) routing.Disabled.Remove(channel); else routing.Disabled.Add(channel);
            ApplyRouting(channel);
            if (channel == ModelChannel.Voice) RefreshRouting("输出");
        };
        DockPanel.SetDock(picker, Dock.Right); line.Children.Add(picker);
        var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        copy.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14 });
        copy.Children.Add(RouteText(detail, "Sub", 3));
        line.Children.Add(copy);
        var strip = new Border { Child = line, BorderThickness = new(0, 1, 0, 0), Margin = new(0, 15, 0, 0) };
        strip.SetResourceReference(Border.BorderBrushProperty, "Edge");
        panel.Children.Add(strip);
    }

    private void ApplyRouting(ModelChannel? channel)
    {
        CancelSpeech(); AbortQuestion(); ForgetOpening();
        bool resetsGrants = channel != ModelChannel.Voice;
        if (resetsGrants)
        {
            RevokeExtras();
            sharedGame = null;
            if (remote is { Image: true } old)
            {
                remote = old with { Image = false };
                ShareImage.IsChecked = false;
            }
            if (!routing.Enabled(ModelChannel.State)) CancelPoll();
            if (channel is ModelChannel.Box or ModelChannel.Label) { tracking.Clear(); SetNote(null); }
            RefreshRoute();
        }
        if (channel is null or ModelChannel.Voice)
        {
            if (Companion != null) WhaleRead.IsChecked = routing.Enabled(ModelChannel.Voice);
            ChangeCompanion(this, new());
        }
        RefreshCompanion();
        Note.Text = resetsGrants ? "通道设置已生效。请按需重新授权附图、状态和记忆。" : "已更新本机朗读方式。";
        SaveRouting();
    }

    private Border RouteCard(UIElement child) => new() { Style = (Style)FindResource("Tile"), Child = child };
    private TextBlock RouteText(string text, string style, double above = 0) => new()
    {
        Style = (Style)FindResource(style), Text = text, TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center, Margin = new(0, above, 0, 0)
    };

    private Button RouteButton(string title, Action go, string? style = null)
    {
        var button = new Button { Content = title, Margin = new(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        if (style != null) button.Style = (Style)FindResource(style);
        button.Click += (_, _) => go();
        return button;
    }
}
