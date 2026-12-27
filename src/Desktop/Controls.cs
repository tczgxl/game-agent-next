using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;
using GameAgent.Inference;
using GameAgent.Session;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private static readonly string[] defaults = ["Alt+Space", "Ctrl+Alt+Q", "Ctrl+Alt+R", "Ctrl+Alt+H", "Esc", "Ctrl+Alt+S"];
    private static readonly string[] actions = ["按住说话，松开提问", "打开文字输入", "框选目标", "隐藏或显示浮层", "取消并清除标记", "定格游戏画面并返回寻迹"];
    private string[] keys = defaults;
    private readonly TextBox[] fields = new TextBox[defaults.Length];
    private bool bound, recording, recognizing, escapeDown;
    private const int GameKeyId = 2150, TildeKey = 0xC0;
    private readonly HoldToTalk gesture = new();
    private bool gameKeyBound, gameKeyConflict, tildeVoice, showKeyTip;
    private long voiceStart;
    private int voiceRound;
    private bool UseGameKey => preferences.GameKeyEnabled && !gameKeyConflict;
    private string SpeakKey => UseGameKey ? "～" : keys[0];
    private string PromptKey => UseGameKey ? "～" : keys[1];
    private string KeySummary => UseGameKey
        ? "轻按 ～ 打字，按住说话，松开发送。Esc 取消。"
        : $"{keys[0]}  说话      {keys[1]}  提问      {keys[5]}  定格      {keys[2]}  框选      Esc  清除";
    private static KeyGesture? ParseKey(string key)
    {
        try
        {
            if (key == "Esc") return new KeyGesture(Key.Escape);
            var result = (KeyGesture?)new KeyGestureConverter().ConvertFromInvariantString(key);
            return result != null && (result.Modifiers & (ModifierKeys.Alt | ModifierKeys.Control)) != 0 &&
                result.Key != Key.None && result.Key != Key.Escape ? result : null;
        }
        catch { return null; }
    }

    private void InitKeys()
    {
        EnableGameKey.IsChecked = preferences.GameKeyEnabled;
        if (preferences.Keys is { Length: 5 or 6 } saved && saved.All(k => ParseKey(k) != null) &&
            !saved.Where((_, i) => i != 4).Contains("Esc") && saved.Distinct().Count() == saved.Length)
            keys = saved.Length == 6 ? saved : [.. saved, new[] { defaults[5], "Ctrl+Alt+F", "Ctrl+Alt+D", "Ctrl+Alt+T", "Ctrl+Alt+P", "Ctrl+Alt+Y" }.First(k => !saved.Contains(k))];
        for (int i = 0; i < keys.Length; i++)
        {
            var field = new TextBox { IsReadOnly = true, Text = keys[i], Width = 186, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 7, 0, 7) };
            field.PreviewKeyDown += SetKey;
            fields[i] = field;
            var text = new TextBlock { Text = actions[i], VerticalAlignment = VerticalAlignment.Center };
            Bindings.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(field, i); Grid.SetRow(text, i); Bindings.Children.Add(text); Bindings.Children.Add(field);
        }
        SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(Hotkey);
    }

    private void SetKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab || key == Key.Escape) return;
        e.Handled = true;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift) return;
        var mods = Keyboard.Modifiers;
        if ((mods & (ModifierKeys.Alt | ModifierKeys.Control)) == 0 || mods.HasFlag(ModifierKeys.Windows))
        { Note.Text = "请按住 Ctrl 或 Alt 并加一个字母、数字或空格。"; return; }
        try
        {
            ((TextBox)sender).Text = new KeyGestureConverter().ConvertToInvariantString(new KeyGesture(key, mods))!;
        }
        catch (ArgumentException) { Note.Text = "这个组合不可用。"; }
    }
    private void ResetKeys(object s, RoutedEventArgs e)
    {
        EnableGameKey.IsChecked = true;
        for (int i = 0; i < fields.Length; i++) fields[i].Text = defaults[i]; ApplyKeys(s, e);
    }
    private void ApplyKeys(object s, RoutedEventArgs e)
    {
        var next = fields.Select(x => x.Text).ToArray();
        if (next.Distinct().Count() != fields.Length || next.Any(k => ParseKey(k) == null)) { Note.Text = "快捷键不可重复或留空。"; return; }
        Unbind(); keys = next; preferences = preferences with { Keys = next, GameKeyEnabled = EnableGameKey.IsChecked == true };
        showKeyTip = true; RefreshModels(); Store();
    }
    private void Store()
    {
        try { preferences.Write(settingsPath); Note.Text = "设置已保存。"; }
        catch (Exception ex) { Note.Text = "本次设置已生效，但无法保存。" + ex.Message; }
    }
    private void Unbind()
    {
        ReleaseGameKey();
        if (!bound) return;
        for (int i = 0; i < keys.Length; i++) Native.UnregisterHotKey(new WindowInteropHelper(this).Handle, 2130 + i);
        bound = false;
    }
    private void ReleaseGameKey()
    {
        if (gameKeyBound) Native.UnregisterHotKey(new WindowInteropHelper(this).Handle, GameKeyId);
        gameKeyBound = gameKeyConflict = false;
        gesture.Reset();
        if (tildeVoice && (recording || recognizing)) CancelSpeech();
    }
    private bool Playing => !hidden && !hud.Selecting && game?.Focused == true;

    private void PollGameKey(long now, bool esc)
    {
        if (!Playing) { ReleaseGameKey(); return; }
        if (preferences.GameKeyEnabled && !gameKeyBound && !gameKeyConflict)
        {
            gameKeyBound = Native.RegisterHotKey(new WindowInteropHelper(this).Handle, GameKeyId, 0x4000, TildeKey);
            gameKeyConflict = !gameKeyBound;
            if (gameKeyConflict) Note.Text = $"～ 键已被占用。{KeySummary}";
        }
        if (showKeyTip && !esc && !recording && !recognizing && asking == null)
        {
            showKeyTip = false;
            if (caption.Length == 0 || now >= captionUntil)
                Say((gameKeyConflict ? "～ 已被占用   ·   " : "") + KeySummary, 4600);
        }
        if (!gameKeyBound || esc) return;
        if (Down(18) || Down(0x5B) || Down(0x5C))
        {
            gesture.Reset();
            if (tildeVoice && (recording || recognizing)) CancelSpeech();
            return;
        }
        switch (gesture.Step(now, Down(TildeKey)))
        {
            case TalkAction.Text: TogglePrompt(game!); break;
            case TalkAction.Begin: BeginSpeech(true); break;
            case TalkAction.Send: if (recording && tildeVoice) EndSpeech(); break;
        }
    }
    private void PollKeys(long now)
    {
        bool focus = game?.Focused == true || IsActive && Home.IsVisible && IsEnabled;
        if (!focus)
        {
            Unbind();
            if (recording || recognizing) CancelSpeech();
            escapeDown = false; return;
        }
        if (!bound)
        {
            var conflicts = new List<string>();
            for (int i = 0; i < keys.Length; i++)
            {
                var k = ParseKey(keys[i])!;
                if (k.Key == Key.Escape) continue;
                if (!Native.RegisterHotKey(new WindowInteropHelper(this).Handle, 2130 + i, (uint)k.Modifiers | 0x4000,
                    (uint)KeyInterop.VirtualKeyFromKey(k.Key))) conflicts.Add(keys[i]);
            }
            bound = true;
            if (conflicts.Count > 0) Note.Text = "请到快捷键页更换被占用的组合键  " + string.Join("，", conflicts);
        }
        bool esc = Down(27);
        if (esc && !escapeDown) { prompt?.Close(); promptDraft = ""; EscapeTasks(); CancelAll(); }
        escapeDown = esc;
        PollGameKey(now, esc);
        if (recording)
        {
            if (now - voiceStart >= 30000 && tildeVoice)
            {
                CancelSpeech(); Say("录音超过 30 秒，已取消。请松开后重试。");
            }
            else if (!tildeVoice && (now - voiceStart >= 30000 || !Held(ParseKey(keys[0])!))) EndSpeech();
        }
    }
    private static bool Down(int key) => (Native.GetAsyncKeyState(key) & 0x8000) != 0;
    private static bool Held(KeyGesture k) => Down(KeyInterop.VirtualKeyFromKey(k.Key)) &&
        (!k.Modifiers.HasFlag(ModifierKeys.Alt) || Down(18)) &&
        (!k.Modifiers.HasFlag(ModifierKeys.Control) || Down(17)) &&
        (!k.Modifiers.HasFlag(ModifierKeys.Shift) || Down(16));
    private nint Hotkey(nint hwnd, int msg, nint wp, nint lp, ref bool handled)
    {
        if (msg == 0x0312 && wp == GameKeyId)
        {
            handled = true;
            if (gameKeyBound && Playing && !Down(27) && !recording && !recognizing && installing == null)
            {
                PauseChat();
                Silence();
                gesture.Press(Environment.TickCount64);
            }
            return 0;
        }
        if (msg != 0x0312 || !bound || wp < 2130 || wp >= 2130 + keys.Length || game == null || (!game.Focused && !IsActive)) return 0;
        handled = true;
        switch ((int)wp - 2130)
        {
            case 0: BeginSpeech(); break;
            case 4: CancelAll(); break;
            case 5: FreezeFrame(this, new()); break;
            case 1:
                if (game.Focused) { TogglePrompt(game); break; }
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Navigate(HomeTab, new()); Activate(); Query.Focus(); break;
            case 2:
                if (!game.Focused) { Note.Text = "在下方预览中直接拖动框选目标。"; break; }
                if (tracking.Snapshot().Latest == null) break;
                prompt?.Close(); CancelAll(); hud.BeginSelection(); hud.Follow(game); break;
            case 3:
                hidden = !hidden;
                if (hidden) { prompt?.Close(); PauseChat(); Silence(); CancelSpeech(); hud.Clear(); }
                Note.Text = hidden ? "已隐藏浮层并暂停语音。" : "已显示浮层。"; break;
        }
        return 0;
    }
    private LocalSpeech NewSpeech(string path)
    {
        var local = new LocalSpeech(path);
        local.Partial += text =>
        {
            int epoch = Volatile.Read(ref voiceRound);
            Dispatcher.InvokeAsync(() =>
            {
                if (!closing && recording && speech == local && epoch == voiceRound && !string.IsNullOrWhiteSpace(text))
                {
                    Say(remote == null || FullDisplayActive || GameModelOverride == RoutingPolicy.Local ||
                        routing.Choice(ModelChannel.Speech) == RoutingPolicy.Local ? text :
                        HasRoutedModels ? $"按通道选择   ·   {text}" :
                        $"{ActiveScope} → {ShortName(remote.Label)}    {text}", 31000);
                    Note.Text = caption;
                }
            });
        };
        return local;
    }
    private void BeginSpeech(bool fromTilde = false)
    {
        if (hidden || recording || recognizing || installing != null ||
            !(fromTilde ? Down(TildeKey) && Playing : Held(ParseKey(keys[0])!))) return;
        if (!fromTilde) gesture.Reset();
        prompt?.Close(); dismissed = false; Silence();
        if (!routing.Enabled(ModelChannel.Speech)) { Say("语音输入已关闭，请在设置中开启。", 3200); Note.Text = caption; return; }
        if (!speech.IsInstalled) { Say("请先安装离线语音模型。", 3200); Note.Text = caption; return; }
        try
        {
            AbortQuestion(); speech.Begin(); recording = true; tildeVoice = fromTilde; voiceStart = Environment.TickCount64;
            Say(remote == null || FullDisplayActive || GameModelOverride == RoutingPolicy.Local ||
                routing.Choice(ModelChannel.Speech) == RoutingPolicy.Local ? "本机提问，松开发送，Esc 取消" :
                HasRoutedModels ? $"按通道选择，默认 {ShortName(remote.Label)}，Esc 取消" :
                $"松开发给 {ShortName(remote.Label)}（{ActiveScope}），Esc 取消", 31000); Note.Text = caption;
        }
        catch (Exception ex) { Note.Text = "无法录音。" + ex.Message; Say("请检查麦克风权限。"); }
    }
    private async void EndSpeech()
    {
        int round = ++voiceRound;
        recording = false; recognizing = true;
        Say("正在离线识别…"); Note.Text = caption;
        try
        {
            var text = await speech.EndAsync();
            if (closing || round != voiceRound) return;
            if (tildeVoice && !Playing) { CancelSpeech(); return; }
            if (text.Length == 0) { Say("没有听清，请再试一次。"); Note.Text = caption; return; }
            recognizing = false;
            await Ask(text, fromGame: tildeVoice ? game : null, voiceInput: true);
        }
        catch (Exception ex) { if (!closing && round == voiceRound) { Say("无法识别语音。"); Note.Text = ex.Message; } }
        finally { if (round == voiceRound) recognizing = false; }
    }
    private void CancelSpeech()
    {
        gesture.Reset();
        tildeVoice = false;
        bool busy = recording || recognizing;
        voiceRound++; recognizing = false;
        if (!busy) return;
        recording = false;
        try { speech.Cancel(); } catch (Exception ex) { Note.Text = ex.Message; }
        caption = "";
    }

    private void RefreshModels()
    {
        bool busy = installing != null;
        OfflineOnly.IsEnabled = !forceOffline && !busy;
        FolderText.Text = modelRoot;
        string free = "";
        if (Path.GetPathRoot(modelRoot) is { Length: 3 } drive)
            try { free = $"   ·   磁盘可用 {new DriveInfo(drive).AvailableFreeSpace / 1073741824.0:F1} GB"; } catch (IOException) { }
        Hardware.Text = "Windows x64   ·   " + GraphicsCard() + free;
        RefreshRoute();
        VisionState.Text = (model.IsInstalled ? "已安装，预热时校验文件" : "未安装") + "    /    约 3 GB，含图像编码器与本地推理引擎";
        SpeechState.Text = (speech.IsInstalled ? "已安装" : "未安装") + "    /    约 44 MB。游戏中按住 " + SpeakKey + " 说话。";
        VoiceTip.Text = speech.IsInstalled ? game != null ? "游戏中按住 " + SpeakKey + " 说话" : "连接窗口后可说话" : "语音未安装";
        InstallVision.Content = model.IsInstalled ? "校验与修复" : "安装视觉模型";
        InstallSpeech.Content = speech.IsInstalled ? "校验与修复" : "安装语音模型";
        FolderButton.IsEnabled = InstallSpeech.IsEnabled = InstallVision.IsEnabled = !busy;
        WarmButton.IsEnabled = UnloadButton.IsEnabled = model.IsInstalled && !busy;
        CancelModel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (QuestionTile.Visibility != Visibility.Visible) Instructions();
    }
    private void SetOffline(object sender, RoutedEventArgs e)
    {
        bool deny = forceOffline || OfflineOnly.IsChecked == true;
        model.AllowDownloads = speech.AllowDownloads = !deny;
        preferences = preferences with { Offline = deny }; Store();
        InstallState.Text = deny ? "安装器已禁止联网，仍可校验和解压本地文件。" : "仅点击安装或修复时允许下载。";
    }

    private static string GraphicsCard()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (key != null)
                foreach (var name in key.GetSubKeyNames().Where(n => int.TryParse(n, out _)))
                {
                    using var card = key.OpenSubKey(name);
                    if (card?.GetValue("DriverDesc") is string desc && desc.Contains("NVIDIA"))
                    {
                        var vram = card.GetValue("HardwareInformation.qwMemorySize");
                        return desc + (vram is long size ? $"  {size / 1073741824.0:F0} GB" : "");
                    }
                }
        }
        catch (Exception) { }
        return "启动模型时检测 GPU";
    }

    private async void ChangeFolder(object s, RoutedEventArgs e)
    {
        var choose = new OpenFolderDialog { Title = "选择已下载的完整模型目录" };
        if (choose.ShowDialog(this) != true) return;
        if (!LocalDirectory(choose.FolderName)) { Note.Text = "请选择本机固定或可移动磁盘上的文件夹。"; return; }
        await ResetEngine(choose.FolderName);
        preferences = preferences with { Models = modelRoot }; Store();
    }
    private async void ReleaseModel(object s, RoutedEventArgs e) => await ResetEngine(modelRoot);
    private async Task ResetEngine(string path)
    {
        CancelAll(); var old = model; var voice = speech; modelRoot = path;
        model = new(path) { Persona = Companion }; speech = NewSpeech(path);
        model.AllowDownloads = speech.AllowDownloads = !forceOffline && OfflineOnly.IsChecked != true;
        try
        {
            try { await old.DisposeAsync(); } finally { voice.Dispose(); }
            InstallState.Text = "已释放旧引擎，下一次看图提问时将重新加载。";
        }
        catch (Exception err) { InstallState.Text = "释放旧引擎时发生错误。" + err.Message; }
        RefreshModels();
    }
    private void CancelInstall(object s, RoutedEventArgs e) => installing?.Cancel();
    private async void WarmUp(object s, RoutedEventArgs e) => await Prepare(true, false);
    private async void InstallModel(object s, RoutedEventArgs e) => await Prepare(false, s == InstallSpeech);
    private async Task Prepare(bool warm, bool voice)
    {
        CancelAll(); using var job = new CancellationTokenSource();
        installing = job; RefreshModels();
        var progress = new Progress<string>(msg => { if (installing == job) InstallState.Text = msg; });
        InstallState.Text = warm ? "正在校验并加载模型…" : "正在检查本地文件…";
        try
        {
            if (warm) await model.StartAsync(job.Token);
            else if (voice) await speech.InstallAsync(progress, job.Token);
            else await model.InstallAsync(progress, job.Token);
            InstallState.Text = warm ? "预热完成，可以返回游戏提问。" : "文件校验完成，已可离线使用。";
        }
        catch (OperationCanceledException) { InstallState.Text = job.IsCancellationRequested ? "已取消。" : "加载超时，请检查系统资源。"; }
        catch (Exception ex) { InstallState.Text = ex.Message; }
        finally { installing = null; if (!closing) RefreshModels(); }
    }
}
