using GameAgent.Session;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace GameAgent.Desktop;

public partial class MainWindow
{
    private SkillMarket? skillStore;
    private SkillMarket MarketData => skillStore ??= new(testing ? null : dataRoot);

    private string ActiveSkillPrompt(string gameName, string question) =>
        MarketData.Prompt(string.IsNullOrWhiteSpace(gameName) ? CurrentGameId : gameName, question);

    private string ActiveSkillSummary(string gameName)
    {
        if (!MarketData.Readable) return "本地技能库暂不可读";
        var names = MarketData.Summary(string.IsNullOrWhiteSpace(gameName) ? CurrentGameId : gameName);
        return names.Length == 0 ? "暂无" : names;
    }

    private void RefreshMarket() => ShowGameSkills(CurrentGameId);

    private static TextBlock MarketLabel(string value, double size = 13, bool strong = false, bool subtle = false)
    {
        var text = new TextBlock
        {
            Text = value, FontSize = size, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, subtle ? "Subtle" : "Ink");
        return text;
    }

    private Button MarketButton(string title, Action run, string style = "Ghost")
    {
        var button = new Button
        {
            Content = title, FontSize = 13, Padding = new(11, 5, 11, 5), MinHeight = 31
        };
        if (style.Length > 0) button.Style = (Style)FindResource(style);
        button.Click += (_, _) => run();
        return button;
    }

    private static Border SkillSymbol(string id)
    {
        var icon = new TextBlock
        {
            FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 19,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Text = id switch
            {
                "clues" => "\uEA80", "duel" => "\uE7C1", "map" => "\uE707", "build" => "\uE713",
                "craft" => "\uE8FD", "language" => "\uE774", "race" => "\uE804", _ => "\uE734"
            }
        };
        var tile = new Border { CornerRadius = new(10), Width = 38, Height = 38, Child = icon };
        tile.SetResourceReference(Border.BackgroundProperty, "Soft");
        return tile;
    }

    private static void MarketDock(DockPanel host, FrameworkElement element, Dock side, Thickness margin = default)
    {
        element.Margin = margin;
        DockPanel.SetDock(element, side);
        host.Children.Add(element);
    }

    private static bool MarketWrite(Action save, out string error)
    {
        try
        {
            save();
            error = "";
            return true;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        { error = e.Message; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        { error = "未能保存，请检查技能库文件和本机目录的写入权限。"; }
        return false;
    }

    // A game switch here changes only the scope being configured. It never switches an
    // active window, alters a launch profile, or sends the selected game's name to a model.
    private void ShowGameSkills(string gameName)
    {
        var data = MarketData;
        var target = string.IsNullOrWhiteSpace(gameName) ? CurrentGameId : gameName.Trim();
        var choices = new[] { target, CurrentGameId, "通用问答" }.Concat(LauncherGames())
            .Concat(memories.Games).Concat(data.Games).Concat(gameCenter.Games).Append(GameCenterStore.Zero).DistinctBy(GameCenterStore.Key).ToArray();
        var root = new DockPanel();
        var head = new DockPanel();
        MarketDock(root, head, Dock.Top, new(0, 3, 0, 15));
        MarketDock(head, MarketButton("攻略工坊", ShowGuideLibrary, ""), Dock.Right, new(12, 0, 0, 0));
        var gameChoice = new ComboBox { Width = 178, ItemsSource = choices, SelectedIndex = 0, FontSize = 13 };
        AutomationProperties.SetName(gameChoice, "配置技能的游戏");
        MarketDock(head, gameChoice, Dock.Right);
        MarketDock(head, MarketLabel("配置游戏", subtle: true), Dock.Right, new(0, 0, 10, 0));
        var heading = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(MarketLabel("Skill 市场", 24, true));
        var local = MarketLabel($"内置 {data.Browse(target).Count} 项", 12, subtle: true);
        local.Margin = new(13, 5, 0, 0);
        heading.Children.Add(local);
        head.Children.Add(heading);

        var tools = new DockPanel();
        MarketDock(root, tools, Dock.Top, new(0, 0, 0, 12));
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        MarketDock(tools, tabs, Dock.Left, new(0, 0, 14, 0));
        var sort = new ComboBox
        {
            Width = 135, ItemsSource = new[] { "默认排序", "我的评分优先", "最近入库优先", "按名称排序" },
            SelectedIndex = 0, FontSize = 13
        };
        AutomationProperties.SetName(sort, "技能排序");
        MarketDock(tools, sort, Dock.Right, new(10, 0, 0, 0));
        var field = new Grid { MaxWidth = 315 };
        var search = new TextBox { MaxLength = 90, Padding = new(12, 6, 10, 6), FontSize = 13, MinHeight = 36 };
        AutomationProperties.SetName(search, "搜索技能与关键词");
        var hint = MarketLabel("搜索技能与关键词", subtle: true);
        hint.Margin = new(13, 0, 7, 0);
        hint.IsHitTestVisible = false;
        field.Children.Add(search);
        field.Children.Add(hint);
        var searchArea = new Grid();
        searchArea.ColumnDefinitions.Add(new());
        searchArea.ColumnDefinitions.Add(new() { Width = new(315, GridUnitType.Star), MaxWidth = 315 });
        Grid.SetColumn(field, 1);
        searchArea.Children.Add(field);
        tools.Children.Add(searchArea);

        var footer = MarketLabel("", 12, subtle: true);
        MarketDock(root, footer, Dock.Bottom, new(1, 10, 1, 1));
        var cards = new UniformGrid { Columns = 2, VerticalAlignment = VerticalAlignment.Top, Margin = new(-5, -5, -5, 0) };
        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            PanningMode = PanningMode.VerticalOnly, Content = cards
        };
        scroller.SizeChanged += (_, _) =>
        {
            int columns = scroller.ActualWidth switch { < 650 => 1, >= 1090 => 3, _ => 2 };
            if (cards.Columns != columns) cards.Columns = columns;
        };
        root.Children.Add(scroller);
        var view = SkillView.Discover;

        void Status(string text = "")
        {
            footer.Text = !data.Readable ? "本地技能库无法读取，原文件已保留。当前仅可浏览。" :
                text.Length > 0 ? text : "入库后可为单个游戏启用。点技能名称查看用法。评分和短评仅保存在本机。";
            footer.ToolTip = footer.Text;
        }

        void Select(SkillView next)
        {
            view = next;
            Refresh(true);
        }

        void Change(SkillListing row)
        {
            var skill = row.Skill;
            bool success = MarketWrite(() =>
            {
                if (row.Owned) data.Enable(skill.Id, target, !row.Enabled);
                else data.Add(skill.Id);
            }, out var error);
            Refresh(false);
            Status(!success ? error : row.Owned
                ? $"「{target}」已{(row.Enabled ? "停用" : "启用")}「{skill.Name}」。" +
                    (row.Enabled ? "" : "使用外部模型时，还需在「记忆」允许本次分享。")
                : $"「{skill.Name}」已加入库。点「启用」应用到「{target}」。");
        }

        void Details(SkillListing row)
        {
            string? result = SkillDetails(row);
            if (result == null) return;
            Refresh(false);
            Status(result);
        }

        void Refresh(bool reset)
        {
            if (reset) scroller.ScrollToTop();
            gameChoice.ToolTip = target;
            hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            tabs.Children.Clear();
            int enabled = data.Browse(target, view: SkillView.Enabled).Count;
            foreach (var (tab, title) in new[]
            {
                (SkillView.Discover, "发现"), (SkillView.Library, $"我的库  {data.Count}"),
                (SkillView.Enabled, $"已启用  {enabled}")
            })
            {
                var toggle = MarketButton(title, () => Select(tab));
                toggle.Margin = new(0, 0, 4, 0);
                toggle.MinHeight = 35;
                if (tab == view)
                {
                    toggle.SetResourceReference(Control.BackgroundProperty, "Selected");
                    toggle.FontWeight = FontWeights.SemiBold;
                }
                tabs.Children.Add(toggle);
            }
            var rows = data.Browse(target, search.Text, view, (SkillOrder)sort.SelectedIndex);
            cards.Children.Clear();
            if (rows.Count == 0)
            {
                var empty = new StackPanel { Margin = new(8, 60, 8, 0), HorizontalAlignment = HorizontalAlignment.Center };
                var title = MarketLabel(search.Text.Trim().Length > 0 ? "没有匹配的技能" :
                    view == SkillView.Library ? "技能库还是空的" : "这个游戏还没有启用技能", 17, true);
                title.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Children.Add(title);
                var discover = MarketButton("查看全部技能", () => { search.Clear(); Select(SkillView.Discover); }, "");
                discover.Margin = new(0, 15, 0, 0);
                discover.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Children.Add(discover);
                scroller.Content = empty;
            }
            else
            {
                scroller.Content = cards;
                foreach (var item in rows)
                    cards.Children.Add(MarketCard(item, target, () => Details(item), () => Change(item)));
            }
            Status();
        }

        search.TextChanged += (_, _) => Refresh(true);
        sort.SelectionChanged += (_, _) => Refresh(true);
        gameChoice.SelectionChanged += (_, _) =>
        {
            if (gameChoice.SelectedItem is not string selected) return;
            target = selected;
            Refresh(true);
        };
        MarketHost.Content = root;
        Refresh(true);
    }

    private Border MarketCard(SkillListing item, string target, Action details, Action change)
    {
        var skill = item.Skill;
        var card = new Border
        {
            Style = (Style)FindResource("Tile"), Margin = new(5), Padding = new(14, 15, 14, 13)
        };
        var content = new DockPanel();
        card.Child = content;
        var description = new DockPanel();
        MarketDock(description, SkillSymbol(skill.Id), Dock.Left, new(0, 0, 12, 0));
        var words = new StackPanel();
        var name = new DockPanel();
        MarketDock(name, MarketLabel(skill.Kind, 12, subtle: true), Dock.Right, new(8, 0, 0, 0));
        name.Children.Add(MarketLabel(skill.Name, 16, true));
        words.Children.Add(name);
        var subtitle = MarketLabel(skill.Tagline, 13, subtle: true);
        subtitle.TextWrapping = TextWrapping.Wrap;
        subtitle.Margin = new(0, 4, 0, 0);
        words.Children.Add(subtitle);
        description.Children.Add(words);
        var inspect = MarketButton(skill.Name, details);
        inspect.Content = description;
        inspect.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        inspect.Padding = new(2);
        inspect.ToolTip = skill.Example;
        AutomationProperties.SetName(inspect, "查看 " + skill.Name);
        MarketDock(content, inspect, Dock.Top);
        var actions = new DockPanel { Margin = new(45, 10, 0, 0) };
        var main = MarketButton(!item.Owned ? "＋ 加入库" : item.Enabled ? "✓ 已启用" : "启用",
            change, item.Owned && !item.Enabled ? "Primary" : "");
        main.Padding = new(11, 3, 11, 3);
        main.MinHeight = 29;
        main.MinWidth = 76;
        main.IsEnabled = MarketData.Readable && (!item.Owned || target != "未识别窗口");
        main.ToolTip = !item.Owned ? "加入我的技能库，暂不启用" : target == "未识别窗口" ? "请先为游戏命名" :
            $"在「{target}」中{(item.Enabled ? "停用" : "启用")}此技能";
        AutomationProperties.SetName(main, (item.Owned ? item.Enabled ? "停用 " : "启用 " : "加入库 ") + skill.Name);
        MarketDock(actions, main, Dock.Right, new(8, 0, 0, 0));

        var rating = MarketButton("我的评价", details);
        rating.Padding = new(7, 2, 7, 2);
        rating.MinHeight = 29;
        rating.HorizontalContentAlignment = HorizontalAlignment.Left;
        var line = new DockPanel();
        var grade = MarketLabel(item.Stars == 0 ? "\uE734" : new string('\uE735', item.Stars), 13, subtle: item.Stars == 0);
        grade.FontFamily = new FontFamily("Segoe MDL2 Assets");
        MarketDock(line, grade, Dock.Left, new(0, 0, 6, 0));
        line.Children.Add(MarketLabel(item.Stars == 0 ? "评价" : item.Review.Length == 0 ? "编辑" :
            item.Review.ReplaceLineEndings(" "), 12, subtle: true));
        rating.Content = line;
        rating.ToolTip = item.Stars == 0 ? "添加本机评分与短评" : $"{item.Stars} 星  {item.Review}";
        AutomationProperties.SetName(rating, $"评价 {skill.Name}，当前 {item.Stars} 星");
        actions.Children.Add(rating);
        content.Children.Add(actions);
        return card;
    }
}
