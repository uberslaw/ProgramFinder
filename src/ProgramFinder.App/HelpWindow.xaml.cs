using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using ProgramFinder.Core;

namespace ProgramFinder.App;

/// <summary>One row of the topic list: a topic, or the name of a section above its topics.</summary>
public sealed class HelpListItem
{
    public required string Title { get; init; }
    public bool IsHeader { get; init; }
    public HelpTopic? Topic { get; init; }
}

/// <summary>
/// Shows the help. The text comes from <see cref="HelpLibrary"/>: nothing a topic says is written here.
/// </summary>
public partial class HelpWindow : Window
{
    public const string AboutTopic = "About Program Finder";

    private static readonly FontFamily LiteralFont = new("Cascadia Mono, Consolas");
    private static readonly Brush LiteralBackground = Frozen("#EEF1F5");

    private readonly HelpLibrary _library;
    private HelpTopic? _topic;
    private bool _filling;

    public HelpWindow()
    {
        InitializeComponent();
        _library = HelpLibrary.Load(new Dictionary<string, string> { ["version"] = AppVersion });
        FillList(null);
        Display(_library.Topics.FirstOrDefault());
    }

    public static string AppVersion =>
        typeof(HelpWindow).Assembly.GetName().Version?.ToString(3) ?? ScanExport.CurrentToolVersion;

    public HelpTopic? CurrentTopic => _topic;

    /// <summary>Takes the font and colours of the main window, so the two always look alike.</summary>
    public void MatchLook(Window window)
    {
        FontFamily = window.FontFamily;
        FontSize = window.FontSize;
        Foreground = window.Foreground;
        Background = window.Background;
        Display(_topic);
    }

    /// <summary>Centres this window on the main window, kept inside the screen's working area.</summary>
    public void PlaceOver(Window window)
    {
        if (window.WindowState != WindowState.Normal || double.IsNaN(window.Left) || double.IsNaN(window.Top))
            return;
        var area = SystemParameters.WorkArea;
        var left = window.Left + (window.ActualWidth - Width) / 2;
        var top = window.Top + (window.ActualHeight - Height) / 2;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Math.Max(area.Left, Math.Min(left, area.Right - Width));
        Top = Math.Max(area.Top, Math.Min(top, area.Bottom - Height));
    }

    /// <summary>Opens a topic by its title. Returns false when there is no such topic.</summary>
    public bool ShowTopic(string title)
    {
        var topic = _library.Find(title);
        if (topic == null)
            return false;
        // The topic may be hidden by what is typed in the find box.
        if (SearchBox.Text.Length > 0)
            SearchBox.Text = "";
        Select(topic);
        return true;
    }

    /// <summary>Types into the find box, as the user would.</summary>
    public void Find(string words) => SearchBox.Text = words;

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
        else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var words = SearchBox.Text.Trim();
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (words.Length == 0)
        {
            FillList(null);
            Select(_topic);
            return;
        }

        var found = _library.Search(words);
        FillList(found);
        // The best match opens straight away, so typing is enough to get to a topic.
        if (found.Count > 0)
            Select(found[0]);
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Down or Key.Enter) || TopicList.Items.Count == 0)
            return;
        e.Handled = true;
        if (TopicList.SelectedItem == null)
            TopicList.SelectedItem = TopicList.Items.OfType<HelpListItem>().FirstOrDefault(item => !item.IsHeader);
        if (TopicList.ItemContainerGenerator.ContainerFromItem(TopicList.SelectedItem) is ListBoxItem row)
            row.Focus();
        else
            TopicList.Focus();
    }

    private void TopicList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling)
            return;
        if (TopicList.SelectedItem is HelpListItem { Topic: { } topic })
            Display(topic);
    }

    /// <param name="found">Search results in rank order, or null for every topic under its section.</param>
    private void FillList(IReadOnlyList<HelpTopic>? found)
    {
        var items = new List<HelpListItem>();
        if (found == null)
        {
            foreach (var section in _library.Sections)
            {
                items.Add(new HelpListItem { Title = section.Title, IsHeader = true });
                foreach (var topic in section.Topics)
                    items.Add(new HelpListItem { Title = topic.Title, Topic = topic });
            }
        }
        else
        {
            foreach (var topic in found)
                items.Add(new HelpListItem { Title = topic.Title, Topic = topic });
        }

        _filling = true;
        try
        {
            TopicList.ItemsSource = items;
        }
        finally
        {
            _filling = false;
        }

        NoMatches.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Select(HelpTopic? topic)
    {
        if (topic == null)
            return;
        var item = TopicList.Items.OfType<HelpListItem>().FirstOrDefault(row => ReferenceEquals(row.Topic, topic));
        _filling = true;
        try
        {
            TopicList.SelectedItem = item;
        }
        finally
        {
            _filling = false;
        }

        if (item != null)
            TopicList.ScrollIntoView(item);
        Display(topic);
    }

    private void Display(HelpTopic? topic)
    {
        if (topic == null)
            return;
        _topic = topic;
        TopicView.Document = Build(topic);
    }

    private FlowDocument Build(HelpTopic topic)
    {
        // The main window's own text is small for reading paragraphs, so the help never goes below 13.
        var size = Math.Max(13, FontSize);
        var muted = (Brush)FindResource("Muted");
        var document = new FlowDocument
        {
            FontFamily = FontFamily,
            FontSize = size,
            Foreground = Foreground,
            PagePadding = new Thickness(22, 16, 22, 22),
            MaxPageWidth = 820,
            TextAlignment = TextAlignment.Left,
            IsHyphenationEnabled = false,
            LineHeight = Math.Round(size * 1.5)
        };

        document.Blocks.Add(new Paragraph(new Run(topic.Section))
        {
            Foreground = muted,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 2)
        });
        document.Blocks.Add(new Paragraph(new Run(topic.Title))
        {
            FontSize = size + 9,
            LineHeight = double.NaN,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 12)
        });

        List? list = null;
        var listKind = HelpBlockKind.Paragraph;
        foreach (var block in topic.Blocks)
        {
            if (block.Kind is HelpBlockKind.Step or HelpBlockKind.Bullet)
            {
                if (list == null || listKind != block.Kind)
                {
                    listKind = block.Kind;
                    list = new List
                    {
                        MarkerStyle = block.Kind == HelpBlockKind.Step ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                        StartIndex = block.Kind == HelpBlockKind.Step ? Math.Max(1, block.Number) : 1,
                        Margin = new Thickness(0, 0, 0, 10),
                        Padding = new Thickness(26, 0, 0, 0)
                    };
                    document.Blocks.Add(list);
                }

                var item = new Paragraph { Margin = new Thickness(0, 0, 0, 5) };
                Fill(item, block);
                list.ListItems.Add(new ListItem(item));
                continue;
            }

            list = null;
            var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 10) };
            if (block.Kind == HelpBlockKind.Heading)
            {
                paragraph.FontWeight = FontWeights.SemiBold;
                paragraph.FontSize = size + 2;
                paragraph.Margin = new Thickness(0, 8, 0, 6);
            }

            Fill(paragraph, block);
            document.Blocks.Add(paragraph);
        }

        return document;
    }

    private void Fill(Paragraph paragraph, HelpBlock block)
    {
        foreach (var inline in block.Inlines)
        {
            switch (inline.Style)
            {
                case HelpInlineStyle.UiName:
                    paragraph.Inlines.Add(new Run(inline.Text) { FontWeight = FontWeights.SemiBold });
                    break;
                case HelpInlineStyle.Literal:
                    paragraph.Inlines.Add(new Run(inline.Text) { FontFamily = LiteralFont, Background = LiteralBackground });
                    break;
                case HelpInlineStyle.TopicLink:
                    var title = inline.Text;
                    var link = new Hyperlink(new Run(title))
                    {
                        Foreground = (Brush)FindResource("Accent"),
                        ToolTip = "Open this topic"
                    };
                    link.Click += (_, _) => ShowTopic(title);
                    paragraph.Inlines.Add(link);
                    break;
                default:
                    paragraph.Inlines.Add(new Run(inline.Text));
                    break;
            }
        }
    }

    private static Brush Frozen(string colour)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colour));
        brush.Freeze();
        return brush;
    }
}
