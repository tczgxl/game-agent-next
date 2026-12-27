using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GameAgent.Inference;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private sealed record ExternalRoute(ApiModel Client, string Label, bool Image, bool CanAttach)
    {
        public string Scope => Image ? "文字 + 单帧" : "仅文字";
    }

    // Per-turn models are restricted to the currently activated service. Never persist credentials.
    private ExternalRoute? remote;
    // This grant belongs to one explicit selection, never to the next game, image or provider.
    private GameWindow? sharedGame;
    private bool OfferGameImage => AllowRemoteImage && remote is { Image: false, CanAttach: true };
    private bool ShareFrame => AllowRemoteImage && (remote?.Image == true ||
        OfferGameImage && sharedGame != null && ReferenceEquals(sharedGame, game));
    private string ActiveScope => (ShareFrame ? "文字 + 单帧" : MemoryAllowed || StateAllowed ? "文字" : "仅文字") +
        (StateAllowed ? " + 状态" : "") + (MemoryAllowed ? " + 记忆" : "") + (AutoAllowed ? " · 主动看图" : "");
    private string localDraft = "";
    private bool isMagpie = true, loadedCatalog;
    private string filter = "";
    private CancellationTokenSource? connecting;
    private IReadOnlyList<MagpieModel> catalog = [];

    private void InitConnections()
    {
        GatewayModel.DisplayMemberPath = nameof(MagpieModel.Id);
        ResetConnector(true);
        ApiUrl.TextChanged += (_, _) =>
        {
            ShareImage.IsChecked = false;
            ApiSecret.Clear();
            ClearCatalog();
            SettingsChanged();
        };
        ApiSecret.PasswordChanged += (_, _) => { ShareImage.IsChecked = false; ClearCatalog(); SettingsChanged(); };
        CustomModel.TextChanged += (_, _) => { ShareImage.IsChecked = false; SettingsChanged(); };
        WireFormat.SelectionChanged += (_, _) => SettingsChanged();
        ShareImage.Click += (_, _) => SettingsChanged();
        GatewayModel.SelectionChanged += (_, _) =>
        {
            if (GatewayModel.SelectedItem is MagpieModel entry)
            {
                WireFormat.SelectedIndex = entry.PreferResponses ? 1 : 0;
                ShareImage.IsChecked = false;
            }
            SettingsChanged();
        };
        ConnectionButtons();
    }

    private void ClearCatalog()
    {
        catalog = [];
        GatewayModel.ItemsSource = null;
        loadedCatalog = false;
    }

    private void Highlight(Button button, bool active)
    {
        button.SetResourceReference(BackgroundProperty, active ? "Selected" : "Bg");
        button.SetResourceReference(ForegroundProperty, active ? "Ink" : "Subtle");
        button.SetResourceReference(BorderBrushProperty, active ? "Ink" : "Stroke");
    }

    private void ResetConnector(bool gateway)
    {
        isMagpie = gateway;
        ApiSecret.Clear();
        ShareImage.IsChecked = false;
        ClearCatalog();
        filter = "";
        ApiUrl.Text = gateway ? (forceOffline ? "http://127.0.0.1:3425/v1" : MagpieCatalog.DetectEndpoint()) : "https://api.openai.com/v1";
        WireFormat.SelectedIndex = gateway ? 0 : 1;
        KeyLabel.Text = gateway ? "网关密钥   /   可留空" : "API Key   /   仅限本次";
        Highlight(MagpieButton, gateway);
        Highlight(CustomButton, !gateway);
        CatalogActions.Visibility = GatewayModel.Visibility = gateway ? Visibility.Visible : Visibility.Collapsed;
        CustomModel.Visibility = gateway ? Visibility.Collapsed : Visibility.Visible;
        ConnectHint.Text = gateway
            ? "沿用 Magpie 已连接的账号，无需填写 WorkBuddy 或 Codex 密钥。提问时，网关会将请求转交给模型服务商。"
            : "填写供应商提供的地址和完整模型 ID。地址变更会清空密钥。只向你信任的服务发送内容。";
        SettingsChanged();
        if (forceOffline) ConnectorResult.Text = "离线启动，连接功能已锁定。";
    }

    private void ChooseConnector(object sender, RoutedEventArgs args)
    {
        if (forceOffline || connecting != null || isMagpie == (sender == MagpieButton)) return;
        ResetConnector(sender == MagpieButton);
        if (isMagpie) LoadCatalog(sender, args);
    }

    private void RefreshRoute()
    {
        SyncGameAccess();
        ModelBadge.Content = remote == null ? model.IsInstalled ? "本地视觉模型" : "配置本地模型" :
            remote.Label.Contains("workbuddy/auto", StringComparison.OrdinalIgnoreCase) ? "WorkBuddy" : ShortName(remote.Label);
        ModelBadge.ToolTip = remote == null ? "模型与语音" : $"外部服务  ·  {remote.Label}  ·  点击切换";
        RouteStatus.Text = remote == null ? "仅本机" : $"外部服务  ·  {ActiveScope}";
        if (FullDisplayActive || GameModelOverride == RoutingPolicy.Local)
        {
            ModelBadge.Content = "本机问答";
            ModelBadge.ToolTip = FullDisplayActive ? "全屏预览仅在本机处理" : "当前游戏单独指定使用本机";
            RouteStatus.Text = FullDisplayActive ? "全屏 · 仅本机" : "游戏配置 · 仅本机";
        }
        else if (HasRoutedModels)
        {
            ModelBadge.Content = "按通道选择";
            ModelBadge.ToolTip = "设置中按通道或游戏指定了模型，回答上方会显示实际使用的模型。";
        }
        PrivacyButton.ToolTip = remote == null ? "使用本机问答。查看外部模型设置" : $"{remote.Label}  ·  {ActiveScope}。点击管理外部服务";
        CurrentRoute.Text = remote == null ? "当前使用   /   本地问答" : $"已启用   /   {remote.Label}";
        CurrentScope.Text = remote == null ? "默认在本机解答。选择外部服务后，点击「本次启用」才会切换问答。" :
            $"{remote.Client.Endpoint.GetLeftPart(UriPartial.Authority)}    ·    {ActiveScope}    ·    退出后自动恢复本机";
        LocalButton.IsEnabled = remote != null || HasSecret();
        UpdateAttachment();
        UpdateGameShortcut();
        RefreshGuide();
    }

    private void UpdateAttachment()
    {
        AttachOnce.IsChecked = false;
        AttachOnce.Visibility = OfferGameImage && !ShareFrame && Idle.Visibility != Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool HasSecret()
    {
        using var secret = ApiSecret.SecurePassword;
        return secret.Length > 0;
    }

    private static string ShortName(string name) => name.Length > 34 ? name[..31] + "…" : name;

    private void SettingsChanged()
    {
        // Changing a destination or sharing scope revokes the previous authorization immediately.
        if (remote != null) Disconnect();
        bool imageAllowed = !isMagpie || GatewayModel.SelectedItem is MagpieModel { Images: not false };
        ShareImage.IsEnabled = imageAllowed;
        if (!imageAllowed) ShareImage.IsChecked = false;
        SharingScope.Text = ShareImage.IsChecked == true
            ? "每次发送问题或语音转写，有画面时附当前一帧。切换游戏后需重新授权。不会上传录音、攻略、存档或连续视频。"
            : "只发送问题文字，包括语音转写。不会附图、读取上一幕或分享本地攻略与存档。";
        LocalButton.IsEnabled = HasSecret();
        if (!forceOffline) ConnectorResult.Text = isMagpie && catalog.Count == 0
            ? "请刷新网关模型列表。" : "测试会发送一条短文字，可能消耗额度。不会发送画面。";
    }

    private void ConnectionButtons()
    {
        bool available = !forceOffline && connecting == null;
        ConnectorInputs.IsEnabled = ApplyCloud.IsEnabled = ProbeButton.IsEnabled = available;
        CancelConnect.Visibility = connecting == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void FilterModels(object sender, RoutedEventArgs args)
    {
        filter = sender == WorkBuddyButton ? "workbuddy/" : sender == CodexButton ? "codex/" : "";
        PopulateModels();
    }

    private void PopulateModels()
    {
        Highlight(WorkBuddyButton, filter == "workbuddy/");
        Highlight(CodexButton, filter == "codex/");
        Highlight(AllModelsButton, filter.Length == 0);
        var items = catalog.Where(m => m.Id.StartsWith(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
        GatewayModel.ItemsSource = items;
        GatewayModel.SelectedIndex = items.Length == 0 ? -1 : 0;
        ConnectorResult.Text = items.Length == 0 ? "没有可选模型。请检查 Magpie 中该来源的登录状态，再刷新。" :
            $"已列出 {items.Length} 个模型。测试仅发送短文字，可能消耗额度。";
    }

    private async void LoadCatalog(object sender, RoutedEventArgs args) => await ReadCatalog();

    // Only an explicit launch shortcut selects this route. Never open a window or send a question here.
    internal async Task StartWorkBuddy()
    {
        if (forceOffline || !isMagpie) return;
        Navigate(HomeTab, new());
        Note.Text = "正在核对本机 Magpie 的 WorkBuddy 模型…";
        await ReadCatalog();
        if (closing || !isMagpie || remote != null || !Home.IsVisible || game != null ||
            demo != null || tracking.Snapshot().Latest != null || asking != null || Query.Text.Length > 0) return;
        var pick = catalog.FirstOrDefault(x => x.Id == "workbuddy/auto");
        if (pick == null)
        {
            Note.Text = "网关未列出 workbuddy/auto，已保留本机问答。请在「云端与桥接」核对登录和地址。";
            return;
        }
        FilterModels(WorkBuddyButton, new());
        GatewayModel.SelectedItem = pick;
        ShareImage.IsChecked = false;
        UseCloud(this, new());
    }

    private async Task ReadCatalog()
    {
        if (!isMagpie || forceOffline || connecting != null) return;
        using var request = new CancellationTokenSource();
        connecting = request;
        ClearCatalog();
        loadedCatalog = true;
        ConnectionButtons();
        ConnectorResult.Text = "正在向本机 Magpie 查询模型列表…";
        try
        {
            var items = await MagpieCatalog.ListAsync(ApiUrl.Text.Trim(), ApiSecret.Password, request.Token);
            request.Token.ThrowIfCancellationRequested();
            catalog = items;
            PopulateModels();
        }
        catch (OperationCanceledException) { ConnectorResult.Text = "已取消查询。"; }
        catch (Exception error) { ConnectionError(error); }
        finally { connecting = null; ConnectionButtons(); }
    }

    private ExternalRoute CreateRoute()
    {
        if (forceOffline) throw new InvalidOperationException("离线模式下不能使用外部服务。");
        var item = GatewayModel.SelectedItem as MagpieModel;
        if (isMagpie && (item == null || !catalog.Contains(item)))
            throw new ArgumentException("请先刷新，再选择 Magpie 中的一个模型。");
        string id = isMagpie ? item!.Id : CustomModel.Text.Trim();
        if (id == RoutingPolicy.Local)
            throw new ArgumentException("local 是本机模式的保留名称，请改用其他模型 ID。");
        var client = new ApiModel(ApiUrl.Text.Trim(), id, ApiSecret.Password, WireFormat.SelectedIndex == 1);
        string label = isMagpie ? "Magpie · " + id : client.Endpoint.IdnHost + " · " + id;
        return new(client, label, ShareImage.IsChecked == true && ShareImage.IsEnabled, !isMagpie || item?.Images != false);
    }

    private void CancelConnectClick(object sender, RoutedEventArgs args) => connecting?.Cancel();

    private async void ProbeConnection(object sender, RoutedEventArgs args)
    {
        if (forceOffline || connecting != null) return;
        using var request = new CancellationTokenSource();
        connecting = request;
        ConnectionButtons();
        try
        {
            var target = CreateRoute();
            await using var client = target.Client;
            ConnectorResult.Text = "正在测试文字请求…";
            await client.CheckAsync(request.Token);
            request.Token.ThrowIfCancellationRequested();
            ConnectorResult.Text = "文字连接成功。图片能力需单独验证。";
        }
        catch (OperationCanceledException) { ConnectorResult.Text = "已取消测试。"; }
        catch (Exception error) { ConnectionError(error); }
        finally { connecting = null; ConnectionButtons(); }
    }

    private void ConnectionError(Exception ex) => ConnectorResult.Text =
        ex is ArgumentException or IOException or TimeoutException or InvalidDataException
            ? ex.Message : "无法完成连接，请核对配置和网关状态。";

    private void UseCloud(object sender, RoutedEventArgs args)
    {
        if (forceOffline || connecting != null) return;
        try
        {
            var target = CreateRoute();
            Disconnect();
            localDraft = Query.Text;
            Query.Clear();
            remote = target;
            target.Client.Persona = Companion;
            RefreshRoute();
            Instructions();
            ConnectorResult.Text = "已切换。更改选项后需重新启用。";
            ShowHome(sender, args);
            Note.Text = "";
            // Only manual changes should take focus. Auto-connecting at startup must
            // leave the idle game library eligible to open.
            if (!ReferenceEquals(sender, this)) Query.Focus();
        }
        catch (Exception error) { ConnectionError(error); }
    }

    private void Disconnect()
    {
        RevokeExtras();
        prompt?.Close();
        promptDraft = ""; dismissed = false;
        CancelAll();
        var prior = remote;
        routing = routing.LocalPreferences();
        sessionApiModels.Clear();
        sharedGame = null;
        remote = null;
        if (prior != null)
        {
            _ = prior.Client.DisposeAsync();
            Query.Text = localDraft;
            localDraft = "";
        }
        RefreshRoute();
        Instructions();
    }

    private void UseLocal(object sender, RoutedEventArgs args)
    {
        connecting?.Cancel();
        Disconnect();
        ApiSecret.Clear();
        ShareImage.IsChecked = false;
        SettingsChanged();
        ConnectorResult.Text = "已恢复本机问答，已清除本次密钥。";
    }
}
