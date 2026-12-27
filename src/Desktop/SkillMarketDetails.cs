using GameAgent.Session;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private string? SkillDetails(SkillListing listing)
    {
        string? outcome = null;
        var dialog = SkillReviewWindow(listing, message => outcome = message);
        dialog.ShowDialog();
        return outcome;
    }

    private Window SkillReviewWindow(SkillListing listing, Action<string> committed)
    {
        var skill = listing.Skill;
        int stars = listing.Stars;
        var body = new StackPanel { Margin = new(26, 22, 26, 22) };
        var modal = new Window
        {
            Owner = this, ShowInTaskbar = false, Title = skill.Name + "  ·  技能详情",
            Width = 540, MaxHeight = Math.Max(320, SystemParameters.WorkArea.Height - 60),
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        void Explain(string line, bool quiet = false, int gap = 6)
        {
            var text = MarketLabel(line, quiet ? 13 : 14, subtle: quiet);
            text.Margin = new(0, gap, 0, 0);
            text.TextWrapping = TextWrapping.Wrap;
            text.LineHeight = 23;
            body.Children.Add(text);
        }
        var intro = new DockPanel();
        MarketDock(intro, SkillSymbol(skill.Id), Dock.Left, new(0, 0, 13, 0));
        intro.Children.Add(MarketLabel(skill.Name, 21, true));
        body.Children.Add(intro);
        Explain(skill.Guidance, gap: 14);
        Explain(skill.Keywords.Length > 0 ? "按关键词匹配，包括 " + skill.Keywords.Replace(" ", "、") :
            "为游戏启用后，默认适用于每次模型问答。", true);
        Explain("每次最多使用三个相关技能。外部模型仅在允许分享记忆时使用。", true);
        var sample = new StackPanel();
        sample.Children.Add(MarketLabel("试着问", 12, subtle: true));
        var question = MarketLabel(skill.Example, 14);
        question.TextWrapping = TextWrapping.Wrap;
        question.Margin = new(0, 5, 0, 0);
        question.LineHeight = 22;
        sample.Children.Add(question);
        var callout = new Border { Padding = new(14, 11, 14, 11), CornerRadius = new(11),
            Margin = new(0, 15, 0, 21), Child = sample };
        callout.SetResourceReference(Border.BackgroundProperty, "Panel");
        body.Children.Add(callout);
        body.Children.Add(MarketLabel("我的评价", 15, true));

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(-5, 5, 0, 8) };
        var score = MarketLabel("", 13, subtle: true);
        score.Margin = new(10, 0, 0, 0);
        var comment = new TextBox
        {
            MaxLength = 240, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            VerticalContentAlignment = VerticalAlignment.Top, Height = 79,
            Text = listing.Review, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        AutomationProperties.SetName(comment, "本机短评，最多 240 字");
        var hint = MarketLabel("写下使用感受（可选）", subtle: true);
        hint.VerticalAlignment = VerticalAlignment.Top;
        hint.Margin = new(12, 9, 0, 0);
        hint.IsHitTestVisible = false;
        var group = new Grid();
        group.Children.Add(comment);
        group.Children.Add(hint);
        var message = MarketLabel("", 12, subtle: true);
        message.Margin = new(0, 8, 0, 0);
        message.TextWrapping = TextWrapping.Wrap;
        var actions = new DockPanel { Margin = new(0, 20, 0, 0), LastChildFill = false };
        var buttons = new List<Button>();

        void Finish(Action update, string notice)
        {
            if (!MarketWrite(update, out var error))
            {
                message.Text = error;
                return;
            }
            committed(notice);
            modal.Close();
        }
        var save = MarketButton("保存评价", () => Finish(() => MarketData.Review(skill.Id, stars, comment.Text),
            $"已保存对「{skill.Name}」的本机评价。"), "Primary");
        var cancel = MarketButton("关闭", () => modal.Close());
        cancel.IsCancel = true;
        MarketDock(actions, save, Dock.Right);
        MarketDock(actions, cancel, Dock.Right, new(0, 0, 6, 0));

        void ShowScore()
        {
            for (int i = 0; i < buttons.Count; ++i)
            {
                buttons[i].Content = i < stars ? "\uE735" : "\uE734";
                buttons[i].SetResourceReference(Control.ForegroundProperty, i < stars ? "Ink" : "Subtle");
            }
            score.Text = stars == 0 ? "点击星星评分" : $"{stars} / 5";
            save.IsEnabled = stars > 0 && MarketData.Readable;
            hint.Visibility = comment.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
            message.Text = MarketData.Readable
                ? $"仅保存在本机，不会给模型或其他玩家看。    {comment.Text.Length} / 240"
                : "本地技能库暂不可写。";
        }
        for (int index = 1; index <= 5; ++index)
        {
            int value = index;
            var star = MarketButton("\uE734", () => { stars = value; ShowScore(); });
            star.FontFamily = new FontFamily("Segoe MDL2 Assets");
            star.FontSize = 21;
            star.Padding = new(2);
            star.Width = 35;
            star.ToolTip = value + " 星";
            AutomationProperties.SetName(star, value + " 星");
            buttons.Add(star);
            row.Children.Add(star);
        }
        row.Children.Add(score);
        body.Children.Add(row);
        body.Children.Add(group);
        body.Children.Add(message);
        comment.TextChanged += (_, _) => ShowScore();
        ShowScore();
        if (listing.Owned)
        {
            var remove = MarketButton("移出库", () =>
            {
                if (MessageBox.Show(modal,
                    $"从技能库移除「{skill.Name}」并在所有游戏中停用？已有评价会保留。",
                    "确认移出", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                Finish(() => MarketData.Remove(skill.Id), $"已从库中移除「{skill.Name}」，所有关联均已解除。");
            });
            MarketDock(actions, remove, Dock.Left);
        }
        if (listing.Stars > 0)
        {
            var clear = MarketButton("删除评价", () =>
            {
                if (MessageBox.Show(modal, "删除本机的评分和短评？", "删除评价",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                    Finish(() => MarketData.Review(skill.Id, 0, ""), $"已清除对「{skill.Name}」的评价。");
            });
            MarketDock(actions, clear, Dock.Left);
        }
        body.Children.Add(actions);
        return modal;
    }
}
