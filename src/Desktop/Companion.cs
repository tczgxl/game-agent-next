using System.Windows;
using GameAgent.Inference;
using Microsoft.Win32;
using NAudio.Wave;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private OhWhalePersona? whale;
    private OhWhalePersona? Companion => WhaleEnabled.IsChecked == true ? whale : null;
    private string? whaleRoot, whalePython;
    private WhaleVoice? voice;
    private CancellationTokenSource? reading;
    private string voiceStatus = "";
    private bool listeningToSample, readingAck;
    private bool speakingNow;
    internal Func<byte[], CancellationToken, Task> PlayVoice { get; init; } = Play;

    internal void OpenWhale(string root, string? python)
    {
        try
        {
            var persona = OhWhalePersona.Load(root);
            ReleaseWhale();
            whale = persona;
            whaleRoot = root;
            // Browsing to a persona never grants permission to run code from that folder.
            whalePython = python != null && LocalDirectory(python) && File.Exists(python) &&
                string.Equals(Path.GetFileName(python), "python.exe", StringComparison.OrdinalIgnoreCase) ? python : null;
            WhaleEnabled.IsChecked = WhaleRead.IsChecked = true;
            ChangeCompanion(this, new());
        }
        catch (InvalidDataException e) { Note.Text = WhaleStatus.Text = e.Message; }
    }

    private void SelectWhale(object sender, RoutedEventArgs args)
    {
        var picker = new OpenFolderDialog { Title = "选择含 persona/default.md 的哦鲸鲸目录" };
        if (picker.ShowDialog(this) == true)
            OpenWhale(picker.FolderName, string.Equals(whaleRoot, picker.FolderName, StringComparison.OrdinalIgnoreCase)
                ? whalePython : null);
    }

    private void ChangeCompanion(object sender, RoutedEventArgs args)
    {
        if (model.Persona != Companion)
        {
            ForgetOpening();
            AutoImage.IsChecked = false;
            CancelAll();
            model.Persona = Companion;
            if (remote != null) remote.Client.Persona = Companion;
            Instructions();
        }
        if (Companion == null || WhaleRead.IsChecked != true || SystemVoice || !routing.Enabled(ModelChannel.Voice)) ReleaseWhale();
        else if (voice == null) _ = PrepareWhale();
        RefreshCompanion();
    }

    private async Task PrepareWhale()
    {
        if (whaleRoot == null || whalePython == null || voice != null || closing) return;
        var root = whaleRoot;
        var python = whalePython;
        var engine = voice = new WhaleVoice();
        voiceStatus = "鲸鲸音色加载中，暂用 Windows 中文语音";
        RefreshCompanion();
        try
        {
            await Task.Run(() => engine.StartAsync(root, python));
            if (voice != engine || closing) return;
            voiceStatus = "鲸鲸原音色  ·  GPT-SoVITS v2Pro";
        }
        catch (Exception)
        {
            if (voice != engine || closing) return;
            engine.Dispose();
            voice = null;
            voiceStatus = "原音色加载失败，暂用 Windows 中文语音";
        }
        RefreshCompanion();
    }

    private void ReleaseWhale()
    {
        Silence();
        var old = voice;
        voice = null;
        old?.Dispose();
        voiceStatus = "";
    }

    private void RefreshCompanion()
    {
        bool enabled = Companion != null;
        bool read = routing.Enabled(ModelChannel.Voice) && (enabled && WhaleRead.IsChecked == true || !enabled && SystemVoice);
        WhaleControls.Visibility = whale == null ? Visibility.Collapsed : Visibility.Visible;
        RefreshTools();
        WhaleMark.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        WhaleSound.Visibility = enabled || SystemVoice ? Visibility.Visible : Visibility.Collapsed;
        ThreadTitle.Text = enabled ? "鲸鲸陪玩" : "本轮问答";
        WhaleRead.IsEnabled = WhaleTest.IsEnabled = enabled && routing.Enabled(ModelChannel.Voice);
        WhalePreview.Visibility = enabled && routing.Enabled(ModelChannel.Voice) && QuestionTile.Visibility != Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;
        WhalePreview.Content = listeningToSample ? "停止试听" : "试听鲸鲸";
        WhaleTest.Content = listeningToSample ? "停止" : "试听";
        WhaleSound.Content = read ? "朗读开" : "朗读关";
        string mode = SystemVoice || voiceStatus.Length == 0 ? "Windows 中文语音" : voiceStatus;
        WhaleSound.ToolTip = read ? mode + "，点击静音" : "点击恢复朗读";
        WhaleNotice.Visibility = enabled && (read || listeningToSample) ? Visibility.Visible : Visibility.Collapsed;
        WhaleNotice.Text = mode;
        if (!listeningToSample && voice?.Ready != true) WhalePreview.Content = "试听系统语音";
        if (whale == null) return;
        WhaleStatus.Text = !enabled ? "已关闭，使用寻迹默认回答。" :
            (read ? mode : "只显示字幕") + "。在本机合成，按 Esc 打断。";
    }

    private void ToggleWhaleSound(object sender, RoutedEventArgs args)
    {
        if (Companion == null && SystemVoice)
        {
            if (!routing.Disabled.Remove(ModelChannel.Voice)) routing.Disabled.Add(ModelChannel.Voice);
            SaveRouting(); Silence(); RefreshCompanion();
            Note.Text = routing.Enabled(ModelChannel.Voice) ? "已开启系统朗读。" : "已静音。";
            return;
        }
        WhaleRead.IsChecked = !routing.Enabled(ModelChannel.Voice) || WhaleRead.IsChecked != true;
        if (routing.Disabled.Remove(ModelChannel.Voice)) SaveRouting();
        ChangeCompanion(sender, args);
        Note.Text = WhaleRead.IsChecked == true ? "已开启本机朗读。" : "已静音，仍会显示字幕。";
    }

    private void PreviewWhale(object sender, RoutedEventArgs args)
    {
        if (listeningToSample) { Silence(); return; }
        if (recording || recognizing || asking != null) { Note.Text = "请先结束当前提问。"; return; }
        ReadAnswer(WhaleVoice.Greeting, sample: true);
    }

    private void Silence()
    {
        speakingNow = false;
        talkingNotice = null;
        readingAck = false;
        if (reading == null) return;
        var old = reading;
        reading = null;
        listeningToSample = false;
        old.Cancel();
        if (!closing) RefreshCompanion();
    }

    private async Task<byte[]> Synthesize(string text, CancellationToken ct)
    {
        if (!SystemVoice && voice is { Ready: true } engine)
        {
            try { return await engine.RenderAsync(text, ct); }
            catch (Exception)
            {
                if (voice == engine && !closing && !engine.Ready)
                {
                    voice = null;
                    engine.Dispose();
                    voiceStatus = "暂用 Windows 中文语音";
                    if (ct.IsCancellationRequested && Companion != null && WhaleRead.IsChecked == true)
                        _ = PrepareWhale();
                }
                ct.ThrowIfCancellationRequested();
                WhaleNotice.Text = "这句改用 Windows 中文语音";
            }
        }
        return await WhaleVoice.WindowsVoiceAsync(text, ct);
    }

    private static async Task Play(byte[] data, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var audio = new WaveFileReader(new MemoryStream(data, writable: false));
        using var output = new WaveOutEvent { DesiredLatency = 100 };
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output.PlaybackStopped += (_, e) =>
        {
            if (e.Exception != null) stopped.TrySetException(e.Exception);
            else stopped.TrySetResult();
        };
        output.Init(audio);
        using var stop = ct.Register(() => { try { output.Stop(); } catch (Exception) { } });
        output.Play();
        await stopped.Task.WaitAsync(ct);
    }

    private async void ReadAnswer(string text, bool sample = false, GameAgent.Session.Notice? notice = null, bool acknowledgement = false)
    {
        if (testing || closing || !routing.Enabled(ModelChannel.Voice) || Companion == null && !SystemVoice || recording || recognizing ||
            !sample && (hidden || dismissed || Companion != null && WhaleRead.IsChecked != true || prompt != null ||
                game != null && !game.Focused && !IsActive)) return;
        Silence();
        using var operation = new CancellationTokenSource();
        reading = operation;
        talkingNotice = notice;
        readingAck = acknowledgement;
        listeningToSample = sample;
        RefreshCompanion();
        var ct = operation.Token;
        try
        {
            bool original = !SystemVoice && voice?.Ready == true;
            if (sample) Note.Text = original ? "正在用鲸鲸原音色合成试听…" : "正在试听 Windows 中文语音。";
            string[] parts = original && !sample ? WhaleVoice.Chunks(text) : [text];
            var playback = Task.CompletedTask;
            foreach (var part in parts)
            {
                var synthesis = Synthesize(part, ct);
                await Task.WhenAll(playback, synthesis);
                ct.ThrowIfCancellationRequested();
                if (reading != operation || closing || recording || recognizing) return;
                if (notice != null && (!board.Current(notice) || game != null && !game.Focused || stale)) return;
                speakingNow = true;
                playback = PlayVoice(await synthesis, ct);
            }
            await playback;
            if (sample) Note.Text = "试听结束。";
        }
        catch (Exception) when (ct.IsCancellationRequested || closing) { }
        catch (Exception) { Note.Text = "朗读失败，已保留字幕。请检查音频输出和中文语音。"; }
        finally
        {
            if (reading == operation)
            {
                speakingNow = false;
                reading = null;
                readingAck = false;
                listeningToSample = false;
                if (!closing) RefreshCompanion();
            }
        }
    }
}
