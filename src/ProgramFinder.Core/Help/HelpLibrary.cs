using System.Text;
using System.Text.RegularExpressions;

namespace ProgramFinder.Core;

public enum HelpBlockKind
{
    Paragraph,
    Step,
    Bullet,
    Heading
}

public enum HelpInlineStyle
{
    Plain,
    /// <summary>A name the user can see in the app: a button, a menu item, a tick box, a column heading.</summary>
    UiName,
    /// <summary>Text to type, or text the app prints: a reason code, a file name, a command, a status line.</summary>
    Literal,
    /// <summary>The title of another topic, in quotes in the source.</summary>
    TopicLink
}

public sealed class HelpInline
{
    public required string Text { get; init; }
    public HelpInlineStyle Style { get; init; }
}

public sealed class HelpBlock
{
    public HelpBlockKind Kind { get; init; }
    /// <summary>The number written in front of a step. Zero for other kinds.</summary>
    public int Number { get; init; }
    public IReadOnlyList<HelpInline> Inlines { get; init; } = [];
    public string Text => string.Concat(Inlines.Select(inline => inline.Text));
}

public sealed class HelpTopic
{
    public required string Section { get; init; }
    public required string Title { get; init; }
    public IReadOnlyList<string> Keywords { get; init; } = [];
    public IReadOnlyList<HelpBlock> Blocks { get; init; } = [];
    /// <summary>The body as plain text, one block per line. The search looks here.</summary>
    public string PlainText { get; init; } = "";
}

public sealed class HelpSection
{
    public required string Title { get; init; }
    public IReadOnlyList<HelpTopic> Topics { get; init; } = [];
}

/// <summary>
/// The in-app help. The text lives in Help/HelpContent.md, which is built into this assembly.
/// This class only reads it: the file's header explains the format.
/// </summary>
public sealed partial class HelpLibrary
{
    public const string ResourceName = "ProgramFinder.Core.Help.HelpContent.md";

    private HelpLibrary(IReadOnlyList<HelpSection> sections)
    {
        Sections = sections;
        Topics = sections.SelectMany(section => section.Topics).ToList();
    }

    public IReadOnlyList<HelpSection> Sections { get; }
    public IReadOnlyList<HelpTopic> Topics { get; }

    /// <summary>The values put in place of {version} and {dataFolder} when the caller gives none.</summary>
    public static IReadOnlyDictionary<string, string> DefaultValues { get; } = new Dictionary<string, string>
    {
        ["version"] = ScanExport.CurrentToolVersion,
        ["dataFolder"] = ProgramFinderPaths.Root
    };

    /// <param name="values">Replacements for {name} placeholders. A name left out keeps its default.</param>
    public static HelpLibrary Load(IReadOnlyDictionary<string, string>? values = null) =>
        Parse(ReadSource(), values);

    public static string ReadSource()
    {
        using var stream = typeof(HelpLibrary).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("The help text is missing from this build: " + ResourceName);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public static HelpLibrary Parse(string source, IReadOnlyDictionary<string, string>? values = null)
    {
        var merged = new Dictionary<string, string>(DefaultValues, StringComparer.Ordinal);
        if (values != null)
        {
            foreach (var pair in values)
                merged[pair.Key] = pair.Value;
        }

        var drafts = new List<Draft>();
        Draft? topic = null;
        var section = "";
        var paragraph = new StringBuilder();
        var afterTitle = false;

        void EndParagraph()
        {
            if (paragraph.Length == 0)
                return;
            topic?.Blocks.Add((HelpBlockKind.Paragraph, 0, paragraph.ToString()));
            paragraph.Clear();
        }

        var text = Comment().Replace(source, "");
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            var wasAfterTitle = afterTitle;
            afterTitle = false;
            if (line.Length == 0)
            {
                EndParagraph();
                continue;
            }

            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                EndParagraph();
                topic?.Blocks.Add((HelpBlockKind.Heading, 0, line[4..].Trim()));
                continue;
            }

            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                EndParagraph();
                topic = new Draft { Section = section, Title = line[3..].Trim() };
                drafts.Add(topic);
                afterTitle = true;
                continue;
            }

            if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                EndParagraph();
                section = line[2..].Trim();
                topic = null;
                continue;
            }

            if (topic == null)
                continue;

            if (wasAfterTitle && line.StartsWith("keywords:", StringComparison.OrdinalIgnoreCase))
            {
                topic.Keywords.AddRange(line["keywords:".Length..]
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                continue;
            }

            var step = Step().Match(line);
            if (step.Success)
            {
                EndParagraph();
                topic.Blocks.Add((HelpBlockKind.Step, int.Parse(step.Groups[1].Value), step.Groups[2].Value.Trim()));
                continue;
            }

            if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                EndParagraph();
                topic.Blocks.Add((HelpBlockKind.Bullet, 0, line[2..].Trim()));
                continue;
            }

            if (paragraph.Length > 0)
                paragraph.Append(' ');
            paragraph.Append(line);
        }

        EndParagraph();

        var titles = new HashSet<string>(drafts.Select(draft => draft.Title), StringComparer.Ordinal);
        var sections = new List<HelpSection>();
        foreach (var group in drafts.GroupBy(draft => draft.Section))
        {
            var topics = new List<HelpTopic>();
            foreach (var draft in group)
            {
                var blocks = draft.Blocks
                    .Select(block => new HelpBlock
                    {
                        Kind = block.Kind,
                        Number = block.Number,
                        Inlines = Inlines(block.Text, merged, titles)
                    })
                    .ToList();
                topics.Add(new HelpTopic
                {
                    Section = draft.Section,
                    Title = draft.Title,
                    Keywords = draft.Keywords,
                    Blocks = blocks,
                    PlainText = string.Join('\n', blocks.Select(block => block.Text))
                });
            }

            sections.Add(new HelpSection { Title = group.Key, Topics = topics });
        }

        return new HelpLibrary(sections);
    }

    public HelpTopic? Find(string? title) =>
        Topics.FirstOrDefault(topic => string.Equals(topic.Title, title, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Topics that contain every word of the query in their title, keywords or text. Case is ignored.
    /// Topics that match in the title come first, then keywords, then text. An empty query gives every topic.
    /// </summary>
    public IReadOnlyList<HelpTopic> Search(string? query)
    {
        var words = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
            return Topics;

        var found = new List<(int Rank, int Order, HelpTopic Topic)>();
        for (var index = 0; index < Topics.Count; index++)
        {
            var topic = Topics[index];
            var keywords = string.Join(' ', topic.Keywords);
            var rank = 0;
            var matched = true;
            foreach (var word in words)
            {
                if (Has(topic.Title, word))
                    continue;
                if (Has(keywords, word))
                {
                    rank = Math.Max(rank, 1);
                    continue;
                }

                if (Has(topic.PlainText, word) || Has(topic.Section, word))
                {
                    rank = 2;
                    continue;
                }

                matched = false;
                break;
            }

            if (matched)
                found.Add((rank, index, topic));
        }

        return found
            .OrderBy(item => item.Rank)
            .ThenBy(item => item.Order)
            .Select(item => item.Topic)
            .ToList();
    }

    private static bool Has(string text, string word) =>
        text.Contains(word, StringComparison.OrdinalIgnoreCase);

    private static List<HelpInline> Inlines(string text, Dictionary<string, string> values, HashSet<string> titles)
    {
        var inlines = new List<HelpInline>();
        var position = 0;
        foreach (Match match in Marked().Matches(text))
        {
            if (match.Index > position)
                AddPlain(inlines, Fill(text[position..match.Index], values), titles);
            var bold = match.Groups[1].Success;
            inlines.Add(new HelpInline
            {
                Text = Fill(bold ? match.Groups[1].Value : match.Groups[2].Value, values),
                Style = bold ? HelpInlineStyle.UiName : HelpInlineStyle.Literal
            });
            position = match.Index + match.Length;
        }

        if (position < text.Length)
            AddPlain(inlines, Fill(text[position..], values), titles);
        return inlines;
    }

    /// <summary>Plain text, with the title of another topic in quotes turned into a link to it.</summary>
    private static void AddPlain(List<HelpInline> inlines, string text, HashSet<string> titles)
    {
        var position = 0;
        foreach (Match match in Quoted().Matches(text))
        {
            var title = match.Groups[1].Value;
            if (!titles.Contains(title))
                continue;
            // The quotes stay in the plain text on either side of the link.
            var start = match.Groups[1].Index;
            if (start > position)
                inlines.Add(new HelpInline { Text = text[position..start], Style = HelpInlineStyle.Plain });
            inlines.Add(new HelpInline { Text = title, Style = HelpInlineStyle.TopicLink });
            position = start + title.Length;
        }

        if (position < text.Length)
            inlines.Add(new HelpInline { Text = text[position..], Style = HelpInlineStyle.Plain });
    }

    private static string Fill(string text, Dictionary<string, string> values)
    {
        if (!text.Contains('{'))
            return text;
        return Placeholder().Replace(text, match =>
            values.TryGetValue(match.Groups[1].Value, out var value) ? value : match.Value);
    }

    private sealed class Draft
    {
        public string Section = "";
        public string Title = "";
        public List<string> Keywords { get; } = [];
        public List<(HelpBlockKind Kind, int Number, string Text)> Blocks { get; } = [];
    }

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex Comment();

    [GeneratedRegex(@"^(\d+)\.\s+(.*)$")]
    private static partial Regex Step();

    [GeneratedRegex(@"\*\*(.+?)\*\*|`([^`]+)`")]
    private static partial Regex Marked();

    [GeneratedRegex("\"([^\"]+)\"")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"\{([A-Za-z]+)\}")]
    private static partial Regex Placeholder();
}
