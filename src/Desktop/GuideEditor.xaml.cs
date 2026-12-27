using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using GameAgent.Guides;
using Microsoft.Win32;

namespace GameAgent.Desktop;

public partial class GuideEditor : Window
{
    private readonly List<GuideEntry> _cards = [];
    private readonly BitmapSource? _snapshot;
    private int _current = -1;
    private bool _updating, _dirty;
    private double[]? _region;
    private Point? _start;

    public string? ExportedPath { get; private set; }

    public GuideEditor(GuidePack? existing, Frame? snapshot)
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 32);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 32);
        PackName.Text = existing?.Name ?? "";
        GameName.Text = existing?.Game ?? "";
        PackAuthor.Text = existing?.Author ?? "";
        PackId.Text = existing?.Id ?? NewId("pack");
        PackVersion.Text = existing?.Version ?? "1.0.0";
        _snapshot = snapshot is null ? null : FrameImages.Image(snapshot);
        SnapshotButton.IsEnabled = _snapshot is not null;
        SetPreview(_snapshot);
        foreach (var entry in existing?.Entries ?? []) Append(entry);
        if (_cards.Count == 0) Append(Blank());
        CardList.SelectedIndex = 0;
        StateLabel.Text = existing is null ? "新建攻略包" : "正在编辑副本";
        AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler(FieldChanged));
    }

    private static string NewId(string prefix) => $"{prefix}-{Guid.NewGuid().ToString("N")[..12]}";
    private static GuideEntry Blank() => new(NewId("card"), "", [], "", "", []);

    private void Append(GuideEntry entry)
    {
        _cards.Add(entry);
        CardList.Items.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxHeight = 64
        });
        LabelCard(_cards.Count - 1, entry.Title);
    }

    private void LabelCard(int index, string title)
    {
        var label = (TextBlock)CardList.Items[index];
        label.Text = string.IsNullOrWhiteSpace(title) ? "未命名卡片" : title;
        label.ToolTip = label.Text;
    }

    private void FieldChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating) return;
        TestResult.Text = "";
        if (e.OriginalSource == TestQuery) return;
        if (e.OriginalSource == CardTitle && _current >= 0) LabelCard(_current, CardTitle.Text);
        Dirty();
    }

    private void Dirty()
    {
        _dirty = true;
        StateLabel.Text = "有改动尚未导出";
        TestResult.Text = "";
    }

    private static string[] LinesOf(TextBox box) =>
        box.Text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static string? Optional(TextBox box) => string.IsNullOrWhiteSpace(box.Text) ? null : box.Text.Trim();

    private void SaveCurrent()
    {
        if (_current < 0) return;
        var facts = LinesOf(CardFacts);
        _cards[_current] = new GuideEntry(CardId.Text.Trim(), CardTitle.Text.Trim(), LinesOf(CardQuestions),
            CardHint.Text.Trim(), CardAnswer.Text.Trim(), LinesOf(CardKeywords), facts.Length > 0 ? facts : null,
            _region, Optional(CardChapter), Optional(CardClue));
    }

    private void SelectCard(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || CardList.SelectedIndex < 0) return;
        SaveCurrent();
        _current = CardList.SelectedIndex;
        var entry = _cards[_current];
        _updating = true;
        CardId.Text = entry.Id;
        CardTitle.Text = entry.Title;
        CardChapter.Text = entry.Chapter ?? "";
        CardClue.Text = entry.Clue ?? "";
        CardQuestions.Text = string.Join(Environment.NewLine, entry.Questions);
        CardKeywords.Text = string.Join(Environment.NewLine, entry.Keywords);
        CardHint.Text = entry.Hint;
        CardAnswer.Text = entry.Answer;
        CardFacts.Text = string.Join(Environment.NewLine, entry.RequiredFacts ?? []);
        _region = entry.Region;
        Draw(_region);
        CardCount.Text = $"卡片  {_current + 1} / {_cards.Count}";
        FormScroll.ScrollToTop();
        CardList.ScrollIntoView(CardList.SelectedItem);
        _updating = false;
    }

    private void NewCard(object sender, RoutedEventArgs e)
    {
        if (_cards.Count >= 1000)
        {
            Notify("每个攻略包最多 1000 张卡片。");
            return;
        }
        Append(Blank());
        CardList.SelectedIndex = _cards.Count - 1;
        CardTitle.Focus();
        Dirty();
    }

    private void DeleteCard(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "删除当前卡片？这只会修改编辑器里的副本。", "删除卡片",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        int next = _current;
        _updating = true;
        _cards.RemoveAt(_current);
        CardList.Items.RemoveAt(_current);
        if (_cards.Count == 0) Append(Blank());
        CardList.SelectedIndex = -1;
        _current = -1;
        _updating = false;
        CardList.SelectedIndex = Math.Min(next, _cards.Count - 1);
        Dirty();
    }

    private GuidePack Draft(bool trial)
    {
        SaveCurrent();
        for (int i = 0; i < _cards.Count; i++)
        {
            var card = _cards[i];
            string? issue = card switch
            {
                { Title.Length: 0 } => "请填写标题。",
                { Clue.Length: > 500 } => "观察线索最多 500 字。",
                { Questions.Length: 0 } => "至少填写一种常见问法。",
                { Questions.Length: > 32 } => "请把问法精简到 32 条以内。",
                _ when card.Questions.Any(q => q.Length > 200) => "每个问法最多 200 字。",
                { Hint.Length: 0 or > 1000 } => "提示需要 1–1000 字。",
                { Answer.Length: 0 or > 4000 } => "完整解法需要 1–4000 字。",
                _ when card.Keywords.Length > 48 || card.Keywords.Any(k => k.Length > 64) =>
                    "最多填写 48 个关键词，每个不超过 64 字。",
                _ => null
            };
            if (issue is null) continue;
            CardList.SelectedIndex = i;
            throw new InvalidDataException($"第 {i + 1} 张卡片，{issue}");
        }
        if (trial) return new("test", "试问", "本地", "作者", "1", [.. _cards]);
        if (new[] { PackName, GameName, PackAuthor, PackVersion, PackId }.Any(box => string.IsNullOrWhiteSpace(box.Text)))
            throw new InvalidDataException("请填齐上方的攻略包名称、游戏、作者署名、版本和包 ID。");
        return new(PackId.Text.Trim(), PackName.Text.Trim(), GameName.Text.Trim(), PackAuthor.Text.Trim(),
            PackVersion.Text.Trim(), [.. _cards]);
    }

    private void TryQuestion(object sender, RoutedEventArgs e) => Query();

    private void QueryKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        Query();
    }

    private void Query()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(TestQuery.Text))
            {
                TestResult.Text = "先写下想试问的问题。";
                TestQuery.Focus();
                return;
            }
            using var repository = new GuideRepository();
            repository.Load(Draft(trial: true));
            var hit = repository.Search(TestQuery.Text, limit: 1).FirstOrDefault();
            TestResult.Text = hit is null
                ? "未匹配到卡片。可以补充更具体的问法或关键词。"
                : $"首条 · {hit.Entry.Title}\n相关度 {hit.Score:P0}  {(hit.Score < .52 ? "· 仅作弱匹配" : "")}\n{hit.Entry.Hint}";
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
        {
            TestResult.Text = ex.Message;
        }
    }

    private void ExportClick(object sender, RoutedEventArgs e) => Export();

    private void Export()
    {
        try
        {
            var pack = Draft(trial: false);
            var dialog = new SaveFileDialog
            {
                Title = "导出攻略包",
                Filter = "攻略包 (*.gamepack)|*.gamepack",
                DefaultExt = ".gamepack",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = pack.Id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')
                    ? pack.Id + ".gamepack" : "guide.gamepack"
            };
            if (dialog.ShowDialog(this) != true) return;
            GuideFiles.Write(pack, dialog.FileName);
            _dirty = false;
            StateLabel.Text = "已导出到本机";
            if (MessageBox.Show(this, "攻略包已导出。要关闭编辑器并立即启用这个包吗？",
                "导出成功", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            ExportedPath = dialog.FileName;
            DialogResult = true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException
            or UnauthorizedAccessException or NotSupportedException)
        {
            Notify("未能导出攻略包。\n" + ex.Message);
        }
    }

    private void OpenImage(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "选择参考截图", Filter = "截图|*.png;*.jpg;*.jpeg;*.bmp" };
        if (dialog.ShowDialog(this) != true) return;
        try { SetPreview(FrameImages.Image(FrameImages.Open(dialog.FileName))); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException
            or UnauthorizedAccessException or NotSupportedException or FormatException
            or System.Runtime.InteropServices.COMException)
        {
            Notify("无法显示这张截图。\n" + ex.Message);
        }
    }

    private void UseSnapshot(object sender, RoutedEventArgs e) => SetPreview(_snapshot);

    private void SetPreview(BitmapSource? image)
    {
        Photo.Source = image;
        EmptyPreview.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed;
        Surface.Visibility = image is null ? Visibility.Collapsed : Visibility.Visible;
        if (image is not null)
        {
            Surface.Width = image.PixelWidth;
            Surface.Height = image.PixelHeight;
            Mark.StrokeThickness = Math.Max(1, Math.Max(Surface.Width, Surface.Height) / 135);
        }
        Draw(_region);
    }

    // Viewbox inverts the zoom/letterboxing for GetPosition(Surface).
    private Point RelativePoint(MouseEventArgs e)
    {
        var point = e.GetPosition(Surface);
        return new Point(Math.Clamp(point.X / Surface.Width, 0, 1), Math.Clamp(point.Y / Surface.Height, 0, 1));
    }

    private static double[] Box(Point a, Point b) =>
        [Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)];

    private void BeginRegion(object sender, MouseButtonEventArgs e)
    {
        if (Photo.Source is not null && Surface.CaptureMouse()) _start = RelativePoint(e);
    }

    private void MoveRegion(object sender, MouseEventArgs e)
    {
        if (_start is { } start) Draw(Box(start, RelativePoint(e)));
    }

    private void EndRegion(object sender, MouseButtonEventArgs e)
    {
        if (_start is not { } start) return;
        var next = Box(start, RelativePoint(e));
        if (next[2] * Surface.Width >= 1 && next[3] * Surface.Height >= 1)
        {
            _region = next;
            Dirty();
        }
        Surface.ReleaseMouseCapture();
    }

    private void CancelRegion(object sender, MouseEventArgs e)
    {
        _start = null;
        Draw(_region);
    }

    private void ClearRegion(object sender, RoutedEventArgs e)
    {
        if (_region is null) return;
        _region = null;
        Draw(null);
        Dirty();
    }

    private void Draw(double[]? box)
    {
        RegionLabel.Text = box is null ? "未设置参考框" :
            $"左 {box[0]:P0}   上 {box[1]:P0}   宽 {box[2]:P0}   高 {box[3]:P0}";
        Mark.Visibility = box is null || Photo.Source is null ? Visibility.Collapsed : Visibility.Visible;
        if (box is null) return;
        Canvas.SetLeft(Mark, box[0] * Surface.Width);
        Canvas.SetTop(Mark, box[1] * Surface.Height);
        Mark.Width = box[2] * Surface.Width;
        Mark.Height = box[3] * Surface.Height;
    }

    private void EditorKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Surface.IsMouseCaptured)
        {
            e.Handled = true;
            Surface.ReleaseMouseCapture();
        }
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            Export();
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_dirty && MessageBox.Show(this, "修改尚未导出。要放弃更改并关闭编辑器吗？",
            "关闭编辑器", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            e.Cancel = true;
    }

    private void Notify(string message) =>
        MessageBox.Show(this, message, "攻略编辑器", MessageBoxButton.OK, MessageBoxImage.Information);
}
