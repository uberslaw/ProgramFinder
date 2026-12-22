using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ProgramFinder.Core;

namespace ProgramFinder.Tests;

/// <summary>
/// Keeps the in-app help honest. The help text is checked against the code and the app's XAML, so a
/// renamed button, a new reason code or a reworded status line fails here until the help is updated.
/// </summary>
public partial class HelpTests
{
    private const string FlagTopic = "Reason codes that flag a program";
    private const string InfoTopic = "Reason codes shown as Info notes";
    private const string SkipTopic = "Why some folders and files are skipped";
    private const string SkipBannerTopic = "A banner says files or folders were skipped on purpose";

    private static readonly HelpLibrary Help = HelpLibrary.Load();

    [Fact]
    public void Every_topic_has_a_title_and_a_body()
    {
        Assert.NotEmpty(Help.Topics);
        foreach (var topic in Help.Topics)
        {
            Assert.False(string.IsNullOrWhiteSpace(topic.Title), "A topic has no title.");
            Assert.False(string.IsNullOrWhiteSpace(topic.Section), $"'{topic.Title}' is not in a section.");
            Assert.True(topic.Blocks.Count > 0, $"'{topic.Title}' has no body.");
            Assert.True(topic.PlainText.Trim().Length >= 80, $"'{topic.Title}' is too short to explain anything.");
            foreach (var block in topic.Blocks)
                Assert.False(string.IsNullOrWhiteSpace(block.Text), $"'{topic.Title}' has an empty paragraph, step or bullet.");
        }
    }

    [Fact]
    public void Topic_titles_are_unique()
    {
        var repeated = Help.Topics
            .GroupBy(topic => topic.Title, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToList();
        Assert.Empty(repeated);
    }

    [Fact]
    public void The_sections_are_the_ones_the_help_promises()
    {
        Assert.Equal(
            new[] { "How To", "How it works", "Why and when", "What to do if...", "Where things are stored", "About" },
            Help.Sections.Select(section => section.Title).ToArray());
        foreach (var section in Help.Sections)
            Assert.NotEmpty(section.Topics);
    }

    [Fact]
    public void Numbered_steps_count_up_from_one()
    {
        foreach (var topic in Help.Topics)
        {
            var expected = 1;
            foreach (var block in topic.Blocks)
            {
                if (block.Kind != HelpBlockKind.Step)
                {
                    expected = 1;
                    continue;
                }

                Assert.True(block.Number == expected, $"'{topic.Title}' has step {block.Number} where step {expected} belongs.");
                expected++;
            }
        }
    }

    [Fact]
    public void The_help_works_offline()
    {
        foreach (var topic in Help.Topics)
        {
            Assert.DoesNotContain("http://", topic.PlainText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("https://", topic.PlainText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("www.", topic.PlainText, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Placeholders_are_filled_in()
    {
        foreach (var topic in Help.Topics)
            Assert.False(Placeholder().IsMatch(topic.PlainText), $"'{topic.Title}' has a placeholder that was not filled in.");

        var custom = HelpLibrary.Load(new Dictionary<string, string> { ["version"] = "9.8.7" });
        var about = custom.Find("About Program Finder");
        Assert.NotNull(about);
        Assert.Contains("Program Finder 9.8.7", about.PlainText, StringComparison.Ordinal);
        Assert.Contains(ProgramFinderPaths.Root, about.PlainText, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_topic_named_after_See_exists()
    {
        var titles = Help.Topics.Select(topic => topic.Title).ToHashSet(StringComparer.Ordinal);
        var source = HelpLibrary.ReadSource();
        var named = new List<string>();
        foreach (Match reference in SeeReference().Matches(source))
        {
            foreach (Match quoted in Quoted().Matches(reference.Groups[1].Value))
                named.Add(quoted.Groups[1].Value);
        }

        Assert.NotEmpty(named);
        foreach (var title in named)
            Assert.True(titles.Contains(title), $"The help says to see \"{title}\", but there is no topic with that title.");

        var links = Inlines(HelpInlineStyle.TopicLink).Select(item => item.Text).ToHashSet(StringComparer.Ordinal);
        foreach (var title in named)
            Assert.Contains(title, links);
    }

    [Fact]
    public void Every_reason_code_is_explained()
    {
        string[] flagging =
        [
            VersionReasonCodes.ReadError,
            VersionReasonCodes.NoVersion,
            VersionReasonCodes.PlaceholderVersion,
            VersionReasonCodes.LowConfidence,
            VersionReasonCodes.ConflictingGuesses,
            VersionReasonCodes.FlaggedByOlderVersion
        ];
        var all = ReasonCodes();
        Assert.True(all.Count >= 14, "The reason codes could not be read from VersionReasonCodes.");

        var flagBullets = CodeBullets(FlagTopic);
        var infoBullets = CodeBullets(InfoTopic);
        foreach (var code in all)
        {
            var expected = flagging.Contains(code) ? flagBullets : infoBullets;
            var where = flagging.Contains(code) ? FlagTopic : InfoTopic;
            Assert.True(expected.ContainsKey(code), $"Reason code '{code}' has no bullet of its own in \"{where}\".");
            Assert.True(expected[code].Text.Length > code.Length + 30, $"Reason code '{code}' is listed but not explained.");
        }

        // A code explained under the wrong heading would tell the user a flag is only a note, or the reverse.
        foreach (var code in flagBullets.Keys)
            Assert.Contains(code, flagging);
        foreach (var code in infoBullets.Keys)
            Assert.DoesNotContain(code, flagging);
    }

    [Fact]
    public void Every_code_the_help_mentions_is_a_real_reason_code()
    {
        var all = ReasonCodes();
        all.UnionWith(SkipReasonCodes.All);
        foreach (var (topic, inline) in Inlines(HelpInlineStyle.Literal))
        {
            if (CodeShaped().IsMatch(inline))
                Assert.True(all.Contains(inline), $"'{topic.Title}' mentions the code '{inline}', which the app does not produce.");
        }
    }

    [Fact]
    public void Every_reason_for_skipping_is_explained()
    {
        Assert.NotEmpty(SkipReasonCodes.All);
        var bullets = CodeBullets(SkipTopic);
        var steps = Topic(SkipBannerTopic).Blocks.Where(block => block.Kind == HelpBlockKind.Step).ToList();
        foreach (var code in SkipReasonCodes.All)
        {
            Assert.True(bullets.ContainsKey(code), $"The reason '{code}' has no bullet of its own in \"{SkipTopic}\".");
            Assert.True(bullets[code].Text.Length > code.Length + 60, $"The reason '{code}' is listed but not explained.");
            Assert.True(
                steps.Any(step => step.Inlines.Any(inline => inline.Style == HelpInlineStyle.Literal && inline.Text == code)),
                $"\"{SkipBannerTopic}\" does not say what to do about '{code}'.");
        }

        foreach (var code in bullets.Keys)
            Assert.Contains(code, SkipReasonCodes.All);

        // Codes for skipped entries and codes for flagged programs are different lists in different fields.
        foreach (var code in SkipReasonCodes.All)
            Assert.DoesNotContain(code, ReasonCodes());
    }

    [Fact]
    public void The_skipped_messages_in_the_help_are_the_ones_the_app_writes()
    {
        var entries = new List<SkippedEntry>
        {
            new() { Code = SkipReasonCodes.OnlineOnly },
            new() { Code = SkipReasonCodes.AppAlias },
            new() { Code = SkipReasonCodes.FolderLink },
            new() { Code = SkipReasonCodes.FolderLink },
            new() { Code = SkipReasonCodes.FolderRepeat }
        };
        var both = ScanProgressBoard.LeftOutBanner(2, entries)!;
        string[] topics = ["A banner says folders could not be read", SkipBannerTopic];
        foreach (var title in topics)
        {
            var sentences = Literals(Topic(title)).Where(literal => literal.EndsWith('.') && literal.Contains(' ')).ToList();
            Assert.True(sentences.Count >= 2, $"\"{title}\" does not quote the banner.");
            Assert.Contains(ScanProgressBoard.LeftOutListedText, sentences);
            foreach (var sentence in sentences)
                Assert.True(both.Contains(sentence, StringComparison.Ordinal), $"\"{title}\" quotes '{sentence}', which the banner does not say. It says: {both}");
        }

        Assert.Contains("2 folders could not be read.", Literals(Topic(topics[0])));
        Assert.Contains(Literals(Topic(SkipBannerTopic)), literal => literal.StartsWith("5 files or folders were skipped on purpose (", StringComparison.Ordinal));
        Assert.Contains(ScanEntryRules.BecameOnlineOnlyMessage, Literals(Topic(SkipTopic)));

        // The log's limits are quoted wherever the log is described.
        foreach (var title in new[] { SkipBannerTopic, "You need to find the log", "Logs" })
            Assert.Matches($@"\b(first|most) {ScanLog.SkippedLinesLimit}\b", Topic(title).PlainText);
        var log = ScanLog.Format(new ScanResult
        {
            DiscoveryErrors = Enumerable.Range(0, 60).Select(index => $"unreadable-{index}:").ToList(),
            SkippedEntries = entries
        });
        Assert.Contains("unreadable-49:", log, StringComparison.Ordinal);
        Assert.DoesNotContain("unreadable-50:", log, StringComparison.Ordinal);
        Assert.Contains("50 folders that could not be read", Topic("You need to find the log").PlainText, StringComparison.Ordinal);
        foreach (var code in SkipReasonCodes.All)
            Assert.Contains($"[{code}]", log, StringComparison.Ordinal);
    }

    public static TheoryData<string, string> NotesWording => new()
    {
        { VersionReasonCodes.ReadError, "Could not read all of the file" },
        { VersionReasonCodes.NoVersion, "No version found" },
        { VersionReasonCodes.PlaceholderVersion, "Placeholder version" },
        { VersionReasonCodes.LowConfidence, "Guessed from folder name" },
        { VersionReasonCodes.LowConfidence, "Guessed from file name number" },
        { VersionReasonCodes.LowConfidence, "Guessed from product name" },
        { VersionReasonCodes.LowConfidence, "Guessed from original file name" },
        { VersionReasonCodes.LowConfidence, "Metadata is not a version number" },
        { VersionReasonCodes.ConflictingGuesses, "Names disagree:" },
        { VersionReasonCodes.FileNameDiffers, "File name says" },
        { VersionReasonCodes.OriginalFileNameDiffers, "Original file name says" },
        { VersionReasonCodes.ProductNameDiffers, "Product name says" },
        { VersionReasonCodes.FolderNameDiffers, "Folder name says" },
        { VersionReasonCodes.FileVersionDiffers, "FileVersion says" },
        { VersionReasonCodes.NumericVersionDiffers, "Numeric version says" },
        { VersionReasonCodes.PlaceholderIgnored, "Placeholder" }
    };

    /// <summary>
    /// The words the help says appear in the Notes column are the words the assessment writes, and
    /// the help quotes them under the right code.
    /// </summary>
    [Theory]
    [MemberData(nameof(NotesWording))]
    public void The_notes_wording_in_the_help_is_what_the_app_writes(string code, string wording)
    {
        var produced = SampleRecords()
            .SelectMany(record => record.AttentionReasons.Concat(record.VersionDifferences))
            .Where(reason => reason.Code == code)
            .Select(reason => reason.Summary)
            .ToList();
        Assert.True(produced.Any(summary => summary.StartsWith(wording, StringComparison.Ordinal)),
            $"No sample file made the app write '{wording}' for {code}. It wrote: {string.Join(" | ", produced)}");

        var bullets = CodeBullets(FlagTopic).Concat(CodeBullets(InfoTopic)).ToDictionary(pair => pair.Key, pair => pair.Value);
        Assert.Contains(bullets[code].Inlines, inline => inline.Style == HelpInlineStyle.Literal && inline.Text == wording);
    }

    [Fact]
    public void The_confidence_words_are_the_ones_the_app_uses()
    {
        var produced = SampleRecords().Select(record => record.BestVersionConfidence ?? "").ToHashSet();
        var topic = Topic("What the confidence level means");
        var explained = topic.Blocks
            .Where(block => block.Kind == HelpBlockKind.Bullet && block.Inlines.Count > 0 && block.Inlines[0].Style == HelpInlineStyle.Literal)
            .Select(block => block.Inlines[0].Text)
            .ToHashSet();
        Assert.Equal(new[] { "high", "low", "medium", "none", "weak" }, explained.Order().ToArray());
        foreach (var confidence in produced)
            Assert.Contains(confidence, explained);
        foreach (var confidence in explained)
            Assert.Contains(confidence, produced);
    }

    [Fact]
    public void The_version_sources_are_the_ones_the_app_uses()
    {
        var produced = SampleRecords()
            .SelectMany(record => record.Evidence)
            .Select(item => item.Source)
            .ToHashSet();
        var topic = Topic("Where a version can come from and how one is chosen");
        var listed = topic.Blocks
            .Where(block => block.Kind == HelpBlockKind.Step && block.Inlines.Count > 0 && block.Inlines[0].Style == HelpInlineStyle.Literal)
            .Select(block => block.Inlines[0].Text)
            .ToList();
        foreach (var source in produced)
            Assert.True(listed.Contains(source), $"The app takes versions from '{source}', which the help does not list.");
        foreach (var source in listed)
            Assert.True(produced.Contains(source), $"The help lists the version source '{source}', which no sample file produced.");
    }

    [Fact]
    public void The_version_limits_in_the_help_are_real()
    {
        var topic = Topic("A version looks wrong or cut short");
        var literals = Literals(topic);
        // Each pair in the topic is written as: `what the file says` shows as `what the app shows`.
        (string Raw, string Shown)[] pairs = [("1.2.3.4.5", "1.2.3.4"), ("1.2.123456", "1.2.12345"), ("1.02", "1.2"), ("1.2.3-beta", "1.2.3")];
        foreach (var (raw, shown) in pairs)
        {
            Assert.Contains(raw, literals);
            Assert.Contains(shown, literals);
            var record = Sample("tool.exe", productVersion: raw);
            Assert.Equal(shown, record.BestVersion);
            Assert.Equal(raw, record.ProductVersion);
        }

        var dated = Sample("tool.exe", productVersion: "20240115.1");
        Assert.NotEqual("20240115.1", dated.BestVersion);
        Assert.Contains("20240115", literals);
    }

    [Fact]
    public void Every_name_in_bold_exists_in_the_app()
    {
        var onScreen = XamlNames();
        var setInCode = CodeStrings(Path.Combine(RepoRoot(), "src", "ProgramFinder.App"));
        Assert.Contains("Scan", onScreen);
        var bold = Inlines(HelpInlineStyle.UiName).ToList();
        Assert.True(bold.Count > 40, "The help should name the buttons and menus it talks about in bold.");
        foreach (var (topic, name) in bold)
        {
            Assert.True(onScreen.Contains(name) || setInCode.Contains(name),
                $"'{topic.Title}' names **{name}**, but nothing in the app's XAML or code shows that exact text.");
        }
    }

    [Fact]
    public void Every_menu_path_leads_to_a_real_menu_item()
    {
        var menus = Menus();
        Assert.Contains("File", menus.Keys);
        Assert.Contains("Help", menus.Keys);
        var source = HelpLibrary.ReadSource();
        var paths = MenuPath().Matches(source);
        Assert.NotEmpty(paths);
        foreach (Match path in paths)
        {
            var menu = path.Groups[1].Value;
            var item = path.Groups[2].Value;
            Assert.True(menus.ContainsKey(menu), $"The help mentions the {menu} menu, which the main window does not have.");
            Assert.True(menus[menu].Contains(item), $"The help says {menu} > {item}, but the {menu} menu has: {string.Join(", ", menus[menu])}");
        }

        // Every item of every menu is mentioned somewhere, so a new menu item gets documented.
        foreach (var (menu, items) in menus)
        {
            foreach (var item in items)
                Assert.True(source.Contains($"**{menu}** > **{item}**", StringComparison.Ordinal), $"The help never mentions {menu} > {item}.");
        }
    }

    [Fact]
    public void The_help_opens_from_the_menu_and_with_F1()
    {
        var window = XDocument.Load(Path.Combine(RepoRoot(), "src", "ProgramFinder.App", "MainWindow.xaml"));
        var helpItem = window.Descendants()
            .Where(element => element.Name.LocalName == "MenuItem")
            .FirstOrDefault(element => (string?)element.Attribute("Header") == "Program Finder _Help");
        Assert.NotNull(helpItem);
        Assert.Equal("F1", (string?)helpItem.Attribute("InputGestureText"));

        var code = File.ReadAllText(Path.Combine(RepoRoot(), "src", "ProgramFinder.App", "MainWindow.xaml.cs"));
        Assert.Contains("Key.F1", code, StringComparison.Ordinal);

        var helpCode = File.ReadAllText(Path.Combine(RepoRoot(), "src", "ProgramFinder.App", "HelpWindow.xaml.cs"));
        var about = AboutConstant().Match(helpCode);
        Assert.True(about.Success, "HelpWindow no longer names the topic the About menu item opens.");
        Assert.NotNull(Help.Find(about.Groups[1].Value));
        Assert.Contains("{version}", HelpLibrary.ReadSource(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_progress_topic_quotes_the_lines_the_app_shows()
    {
        var listing = new ScanProgress
        {
            Phase = "Enumerating",
            TopLevelFolderCount = 40,
            TopLevelFoldersListed = 14,
            TopLevelFoldersFinished = 12,
            CurrentFolderPath = @"\\server\share\Software\" + new string('a', 120) + @"\Tools",
            UnreadableCount = 3
        };
        var reading = new ScanProgress
        {
            Phase = "Reading",
            TopLevelFolderCount = 40,
            TopLevelFoldersFinished = 12,
            Read = 1204,
            Total = 9800
        };
        var checking = new ScanProgress
        {
            Phase = "Checking",
            TopLevelFolderCount = 40,
            TopLevelFoldersChecked = 12,
            TopLevelFoldersToCheck = 40
        };
        var shown = new List<string>
        {
            ScanStatus.FoldersFound(40),
            ScanStatus.FoldersFound(0),
            ScanProgressBoard.FoldersLine(listing),
            ScanProgressBoard.FoldersLine(reading),
            ScanProgressBoard.FoldersLine(checking),
            ScanProgressBoard.CurrentFolderLine(listing),
            ScanStatus.Totals(5, 1, 2, 3, 4, complete: false),
            ScanStatus.Totals(5, 1, 2, 3, 4, complete: true),
            ScanProgressBoard.UnreadableLine(3, running: true),
            ScanProgressBoard.UnreadableLine(0, running: true),
            ScanProgressBoard.LeftOutLine(3, 2, running: true),
            ScanProgressBoard.LeftOutListedText
        };
        var appCode = SourceText(Path.Combine(RepoRoot(), "src", "ProgramFinder.App"));

        var topic = Topic("What the progress display shows");
        var literals = Literals(topic);
        Assert.Contains(ScanStatus.FoldersFound(40), literals);
        Assert.Contains(ScanProgressBoard.FoldersLine(checking), literals);
        Assert.Contains(ScanProgressBoard.FinishedLine(12, 40), literals);
        Assert.Contains(ScanProgressBoard.UnreadableLine(3, running: true), literals);
        Assert.Contains(ScanProgressBoard.UnreadableLine(0, running: true), literals);
        Assert.Contains(ScanProgressBoard.LeftOutLine(3, 2, running: true), literals);
        Assert.Equal(ScanProgressBoard.LeftOutLine(3, 2, running: true), new ScanProgressBoard().Update(
            new ScanProgress { Phase = "Enumerating", TopLevelFolderCount = 40, UnreadableCount = 3, SkippedCount = 2 },
            TimeSpan.FromSeconds(5),
            paused: false).Unreadable);
        Assert.Equal("", ScanProgressBoard.LeftOutLine(0, 0, running: false));
        foreach (var literal in literals)
        {
            Assert.True(
                shown.Any(line => line.Contains(literal, StringComparison.Ordinal)) || appCode.Contains(literal, StringComparison.Ordinal),
                $"The progress topic quotes '{literal}', which is not in any line the app shows.");
        }
    }

    [Fact]
    public void The_filter_topic_quotes_the_count_line()
    {
        var topic = Topic("Filter the list");
        var literals = Literals(topic);
        Assert.Contains(ScanSummaryText.Format(1204, 80, 1204, "", scanning: true), literals);
        Assert.Contains(ScanSummaryText.Format(1204, 80, 320, "setup", scanning: true), literals);
        var export = Topic("Why the export holds only the rows shown");
        Assert.Contains("so far", export.PlainText, StringComparison.Ordinal);
    }

    [Fact]
    public void The_estimate_topic_quotes_the_words_the_app_shows()
    {
        var board = new ScanProgressBoard();
        ScanProgress Listing(int listed) => new() { Phase = "Enumerating", TopLevelFolderCount = 40, TopLevelFoldersListed = listed };
        ScanProgress Reading(int read) => new() { Phase = "Reading", TopLevelFolderCount = 40, Read = read, Total = 1600 };

        var early = board.Update(Listing(0), TimeSpan.Zero, paused: false).Remaining;
        var listing = board.Update(Listing(10), TimeSpan.FromSeconds(120), paused: false).Remaining;
        board.Update(Reading(0), TimeSpan.FromSeconds(200), paused: false);
        var reading = board.Update(Reading(100), TimeSpan.FromSeconds(300), paused: false).Remaining;
        var checking = new ScanProgressBoard().Update(
            new ScanProgress { Phase = "Checking", TopLevelFolderCount = 40, TopLevelFoldersToCheck = 40 },
            TimeSpan.FromSeconds(5),
            paused: false).Remaining;

        var literals = Literals(Topic("How the time estimate is worked out"));
        Assert.Equal(ScanProgressBoard.EstimatingText, early);
        Assert.Contains(early, literals);
        Assert.Contains(listing, literals);
        Assert.Contains(reading, literals);
        Assert.Equal(ScanProgressBoard.EstimateAfterCheckText, checking);
        Assert.Contains(checking, literals);
        Assert.Contains(ScanEta.Describe(TimeSpan.FromSeconds(30))!, literals);

        var text = Topic("How the time estimate is worked out").PlainText;
        Assert.Contains($"{ScanEta.MinimumTime.TotalSeconds:0} seconds", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_saved_scan_messages_in_the_help_are_the_ones_the_app_writes()
    {
        const string resumeTopic = "Resume an unfinished scan after the app was closed";
        const string replacedTopic = "When the saved scan is written and when it is replaced";
        const string bannerTopic = "The app shows an error banner";
        var listing = new ScanCheckpointState
        {
            RootPath = @"D:\Software",
            CensusKnown = true,
            TopLevelFolderCount = 40,
            Folders = [new ScanCheckpointFolder { Path = @"D:\Software\Alpha", Name = "Alpha", IsTopLevel = true, EnumerationComplete = true, Files = [@"D:\Software\Alpha\a.exe"] }]
        };
        var reading = new ScanCheckpointState
        {
            RootPath = @"D:\Software",
            CensusKnown = true,
            TopLevelFolderCount = 1,
            Folders = listing.Folders
        };
        var notCounted = new ScanCheckpointState { RootPath = @"D:\Software" };
        var unfinished = new SavedScanInfo { Status = SavedScanStatus.Ready, Directory = @"C:\Data\resume", State = listing };
        var unreadable = new SavedScanInfo { Status = SavedScanStatus.Unreadable, Directory = @"C:\Data\resume" };
        var newer = new SavedScanInfo { Status = SavedScanStatus.Newer, Directory = @"C:\Data\resume", SchemaVersion = ScanCheckpoint.CurrentSchemaVersion + 1 };

        (string Topic, string Quoted, string Written)[] quotes =
        [
            (resumeTopic, "It stopped in step 1 of 2, listing files.", SavedScanText.InterruptedPrompt(listing, 0)),
            (resumeTopic, "It stopped in step 2 of 2, reading version info.", SavedScanText.InterruptedPrompt(reading, 0)),
            (resumeTopic, "It stopped before the top level folders had been counted", SavedScanText.InterruptedPrompt(notCounted, 0)),
            (replacedTopic, "An unfinished scan of", SavedScanText.BeforeNewScan(unfinished, 0).Message),
            (replacedTopic, "A new scan replaces it, and what it saved cannot be brought back.", SavedScanText.BeforeNewScan(unfinished, 0).Message),
            (replacedTopic, "Start a new scan now?", SavedScanText.BeforeNewScan(unreadable, 0).Message),
            (replacedTopic, "Start a new scan now?", SavedScanText.BeforeNewScan(newer, 0).Message),
            (replacedTopic, "The saved scan files that could not be read were moved to", SavedScanText.SetAsideNote(@"C:\Data\resume\set-aside-20261222-093015")),
            (replacedTopic, ScanCheckpoint.SetAsidePrefix, ScanCheckpoint.SetAsidePrefix),
            ("Saved scan", ScanCheckpoint.SetAsidePrefix, ScanCheckpoint.SetAsidePrefix),
            ("What is safe to delete", ScanCheckpoint.SetAsidePrefix, ScanCheckpoint.SetAsidePrefix),
            (bannerTopic, "The saved scan on this PC could not be read", SavedScanText.Problem(unreadable)!),
            (bannerTopic, "The saved scan on this PC was written by a newer Program Finder", SavedScanText.Problem(newer)!),
            (bannerTopic, "The saved scan files are in use by another Program Finder window.", ScanCheckpoint.InUseMessage)
        ];
        foreach (var (title, quoted, written) in quotes)
        {
            Assert.True(Literals(Topic(title)).Contains(quoted), $"'{title}' no longer quotes '{quoted}'.");
            Assert.True(written.Contains(quoted, StringComparison.Ordinal), $"'{title}' quotes '{quoted}', but the app writes: {written}");
        }

        // Both messages about files that cannot be used say where the files are, as the help promises.
        Assert.Contains(@"C:\Data\resume", SavedScanText.Problem(unreadable)!, StringComparison.Ordinal);
        Assert.Contains(@"C:\Data\resume", SavedScanText.Problem(newer)!, StringComparison.Ordinal);
        Assert.Contains(@"D:\Software", SavedScanText.BeforeNewScan(unfinished, 0).Message, StringComparison.Ordinal);

        // The buttons of the box that asks before a new scan, named in the help and in the question itself.
        var box = XDocument.Load(Path.Combine(RepoRoot(), "src", "ProgramFinder.App", "NewScanPromptWindow.xaml"));
        var buttons = box.Descendants()
            .Where(element => element.Name.LocalName == "Button")
            .Select(element => (string?)element.Attribute("Content"))
            .ToList();
        Assert.Equal([SavedScanText.ResumeInsteadCaption, SavedScanText.StartNewCaption, "Cancel"], buttons);
        Assert.Contains(SavedScanText.ResumeInsteadCaption, SavedScanText.BeforeNewScan(unfinished, 0).Message, StringComparison.Ordinal);
        var named = Topic(replacedTopic).Blocks
            .SelectMany(block => block.Inlines)
            .Where(inline => inline.Style == HelpInlineStyle.UiName)
            .Select(inline => inline.Text)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains(SavedScanText.ResumeInsteadCaption, named);
        Assert.Contains(SavedScanText.StartNewCaption, named);

        // The help says Enter in the folder box asks the same question: the key goes through the Scan button's own handler.
        var window = File.ReadAllText(Path.Combine(RepoRoot(), "src", "ProgramFinder.App", "MainWindow.xaml.cs"));
        Assert.Contains("Scan_Click(sender, e);", window, StringComparison.Ordinal);
        Assert.Contains("SavedScanText.BeforeNewScan(", window, StringComparison.Ordinal);

        // At most seven files are being read at any instant: six at a time, and one installer database.
        var update = Topic("Update Program Finder during a scan").PlainText;
        Assert.Equal(6, new ScanRequest { RootPath = @"D:\Software" }.MaxDegreeOfParallelism);
        Assert.Contains("seven files at most", update, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_banner_message_in_the_help_is_in_the_code()
    {
        var code = SourceText(Path.Combine(RepoRoot(), "src"));
        string[] topics =
        [
            "The app shows an error banner",
            "The export says nothing matches the filter",
            "The scan finds nothing",
            "Choose file types and the Read signers option"
        ];
        foreach (var title in topics)
        {
            var literals = Literals(Topic(title)).Where(literal => literal.Contains(' ') || literal.EndsWith('.')).ToList();
            Assert.NotEmpty(literals);
            foreach (var literal in literals)
                Assert.True(code.Contains(literal, StringComparison.Ordinal), $"'{title}' quotes the message '{literal}', which is not in the code.");
        }
    }

    [Fact]
    public void The_command_line_topic_matches_the_command_line()
    {
        var cli = File.ReadAllText(Path.Combine(RepoRoot(), "src", "ProgramFinder.App", "Cli.cs"));
        var topic = Topic("Run a scan from the command line");
        var inHelp = Literals(topic)
            .SelectMany(literal => Switch().Matches(literal).Select(match => match.Value))
            .ToHashSet();
        var inCode = Switch().Matches(cli).Select(match => match.Value).ToHashSet();
        Assert.Contains("--scan", inCode);
        foreach (var name in inHelp)
            Assert.True(inCode.Contains(name), $"The help documents {name}, which the command line does not accept.");
        foreach (var name in inCode)
            Assert.True(inHelp.Contains(name), $"The command line accepts {name}, which the help does not document.");

        foreach (var code in new[] { "0", "1", "2", "3" })
            Assert.Contains("return " + code + ";", cli, StringComparison.Ordinal);
        Assert.Contains("code 0 when the scan finished, 3 when it was cancelled, 2 when the command or the folder was wrong, and 1 when", topic.PlainText, StringComparison.Ordinal);
    }

    [Fact]
    public void The_csv_columns_in_the_help_are_the_ones_written()
    {
        var folder = TestSupport.CreateFolder();
        try
        {
            var path = Path.Combine(folder, "columns.csv");
            ScanExportWriter.WriteCsv(path, [Sample("tool-1.2.3.exe")]);
            var columns = File.ReadLines(path).First().Split(',');
            Assert.True(columns.Length > 20);

            var topic = Topic("Export an AI pack or a CSV");
            var block = topic.Blocks.Single(item => item.Text.StartsWith("The CSV has these columns", StringComparison.Ordinal));
            var listed = block.Inlines.Where(inline => inline.Style == HelpInlineStyle.Literal).Select(inline => inline.Text).ToArray();
            Assert.Equal(columns, listed);
        }
        finally
        {
            TestSupport.DeleteFolder(folder);
        }
    }

    [Fact]
    public void Every_pack_field_the_help_names_is_in_the_pack()
    {
        var record = Sample("tool-1.2.3.exe", folder: "Kit 4.8");
        var export = new ScanExport
        {
            RootPath = @"D:\Software",
            Filter = "tool",
            DiscoveryErrors = ["x"],
            SkippedEntries =
            [
                new SkippedEntry
                {
                    Path = @"D:\Software\Latest",
                    Kind = SkippedEntry.FolderKind,
                    Code = SkipReasonCodes.FolderLink,
                    Reason = SkipReasonCodes.Reason(SkipReasonCodes.FolderLink),
                    Target = @"D:\Software\v9"
                }
            ],
            Programs = [record]
        };
        var json = JsonSerializer.Serialize(export, ScanExportWriter.JsonOptions);
        var fields = JsonField().Matches(json).Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("howToUseWithAi", fields);

        var folder = TestSupport.CreateFolder();
        try
        {
            var path = Path.Combine(folder, "columns.csv");
            ScanExportWriter.WriteCsv(path, [record]);
            foreach (var column in File.ReadLines(path).First().Split(','))
                fields.Add(column);
        }
        finally
        {
            TestSupport.DeleteFolder(folder);
        }

        var named = Inlines(HelpInlineStyle.Literal).Where(item => CamelCase().IsMatch(item.Text)).ToList();
        Assert.True(named.Count > 10);
        foreach (var (topic, field) in named)
            Assert.True(fields.Contains(field), $"'{topic.Title}' names the field '{field}', which is not in the pack or the CSV.");

        foreach (var field in new[] { "filter", "evidence", "discoveryErrors", "skippedEntries" })
        {
            Assert.Contains(field, fields);
            Assert.Contains(Inlines(HelpInlineStyle.Literal), item => item.Text == field);
        }

        // The parts of a skipped entry are named where the pack is described, and the pack's own note names the list.
        var exportTopic = Literals(Topic("Export an AI pack or a CSV"));
        foreach (var field in new[] { "path", "kind", "code", "reason", "target" })
        {
            Assert.Contains(field, fields);
            Assert.Contains(field, exportTopic);
        }
        Assert.Contains("skippedEntries", ScanExport.HowToUseText, StringComparison.Ordinal);
        foreach (var code in SkipReasonCodes.All)
            Assert.Contains(code, ScanExport.HowToUseText, StringComparison.Ordinal);

        // The questions the help suggests asking an AI lean on these, and so does the pack's own note.
        Assert.Contains("needsAttention", ScanExport.HowToUseText, StringComparison.Ordinal);
    }

    [Fact]
    public void The_stored_files_in_the_help_are_the_files_the_app_uses()
    {
        string[] names =
        [
            ScanCheckpoint.StateFileName,
            ScanCheckpoint.ProgramsFileName,
            ScanCheckpoint.ListingFileName,
            ScanCheckpoint.StateFileName + ".tmp",
            ScanCheckpoint.LegacyStateFileName,
            ScanCheckpoint.LegacyProgramsFileName,
            ScanCheckpoint.LegacyListingFileName,
            ScanCheckpoint.LegacyStateFileName + ".tmp",
            Path.GetFileName(ProgramFinderPaths.SettingsFile),
            Path.GetFileName(ProgramFinderPaths.LastScanLog),
            Path.GetFileName(ProgramFinderPaths.AppLog),
            Path.GetFileName(ProgramFinderPaths.Logs),
            Path.GetFileName(ProgramFinderPaths.Resume)
        ];
        var stored = Help.Sections.Single(section => section.Title == "Where things are stored");
        var literals = stored.Topics.SelectMany(Literals).ToHashSet(StringComparer.Ordinal);
        foreach (var name in names)
            Assert.True(literals.Contains(name), $"The \"Where things are stored\" section does not mention '{name}'.");

        var dataFolder = Topic("The Program Finder data folder");
        Assert.Contains(ProgramFinderPaths.Root, dataFolder.PlainText, StringComparison.Ordinal);
        Assert.Contains(@"%LOCALAPPDATA%\ProgramFinder", dataFolder.PlainText, StringComparison.Ordinal);
        Assert.EndsWith(@"\ProgramFinder", ProgramFinderPaths.Root, StringComparison.Ordinal);

        // File names quoted anywhere in the help must be ones the app really writes.
        foreach (var (topic, literal) in Inlines(HelpInlineStyle.Literal))
        {
            if (!FileName().IsMatch(literal))
                continue;
            var name = literal[(literal.LastIndexOf('\\') + 1)..];
            Assert.True(names.Contains(name), $"'{topic.Title}' names the file '{literal}', which the app does not use.");
        }
    }

    [Fact]
    public async Task The_skipped_folder_names_in_the_help_are_skipped()
    {
        var topic = Topic(SkipTopic);
        var bullet = topic.Blocks.Single(block => block.Text.StartsWith("Folders with these names", StringComparison.Ordinal));
        var names = bullet.Inlines.Where(inline => inline.Style == HelpInlineStyle.Literal).Select(inline => inline.Text).ToList();
        Assert.True(names.Count >= 7);

        var root = TestSupport.CreateFolder();
        try
        {
            foreach (var name in names)
            {
                Directory.CreateDirectory(Path.Combine(root, name));
                File.WriteAllBytes(Path.Combine(root, name, "hidden-1.0.0.exe"), [1]);
            }
            Directory.CreateDirectory(Path.Combine(root, "Kept"));
            File.WriteAllBytes(Path.Combine(root, "Kept", "kept-1.0.0.exe"), [1]);
            File.WriteAllBytes(Path.Combine(root, "Kept", "notes.txt"), [1]);

            var result = await TestSupport.Scan(root);
            var found = Assert.Single(result.Programs);
            Assert.Equal("kept-1.0.0.exe", found.FileName);
            Assert.Empty(result.DiscoveryErrors);
            Assert.Equal(1, result.TopLevelFolderCount);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public void Known_limitations_are_stated()
    {
        (string Topic, string Words)[] stated =
        [
            ("Why the export holds only the rows shown", "There is no separate button that exports everything"),
            ("Export an AI pack or a CSV", "write only the rows the list is showing"),
            ("How signer reading works", "does not look in catalogs"),
            ("How signer reading works", "MSIX and APPX files get no signer"),
            ("Why a file shows as unsigned when Windows trusts it", "catalog-signed file therefore shows Signed: No"),
            ("A version looks wrong or cut short", "A part longer than five digits is cut short"),
            ("A version looks wrong or cut short", "Only the first four parts are kept"),
            ("How the time estimate is worked out", "Where it is weak"),
            ("How the saved scan and resume work", "a listed directory is listed again only when its modified time has changed"),
            ("What \"needs a closer look\" means", "There is no way to clear a flag by hand"),
            (SkipTopic, "Links are not followed"),
            (SkipTopic, "through a junction or a symbolic link to a folder is not in the list"),
            (SkipTopic, "An online-only program file is not in the list"),
            (SkipTopic, "can be listed under both paths"),
            (SkipBannerTopic, "The window itself shows only the counts"),
            ("Export an AI pack or a CSV", "A CSV has no place for either list"),
            ("What the app reads from each kind of file", "No file hash is calculated")
        ];
        foreach (var (title, words) in stated)
            Assert.Contains(words, Topic(title).PlainText, StringComparison.Ordinal);
    }

    [Fact]
    public void Typing_finds_a_topic()
    {
        Assert.Equal(Help.Topics.Count, Help.Search("").Count);
        Assert.Equal(Help.Topics.Count, Help.Search("   ").Count);
        Assert.Empty(Help.Search("zzzqqq"));

        Assert.Equal("Compare two scans", Help.Search("compare")[0].Title);
        Assert.Equal("Compare two scans", Help.Search("COMPARE scans")[0].Title);
        Assert.Contains(Help.Search("resume"), topic => topic.Title == "Resume an unfinished scan after the app was closed");
        Assert.Contains(Help.Search("catalog"), topic => topic.Title == "How signer reading works");
        Assert.Contains(Help.Search("low-confidence"), topic => topic.Title == FlagTopic);
        Assert.Contains(Help.Search("too big"), topic => topic.Title == "The pack is too large for an AI tool");
        Assert.Contains(Help.Search("localappdata"), topic => topic.Title == "The Program Finder data folder");

        // A title match comes before a match that is only in the text.
        var log = Help.Search("log");
        Assert.True(log.Count > 3);
        Assert.Contains("log", log[0].Title, StringComparison.OrdinalIgnoreCase);

        // Every word has to match.
        Assert.DoesNotContain(Help.Search("compare zzzqqq"), topic => topic.Title == "Compare two scans");
    }

    [Fact]
    public void The_help_file_format_is_read_as_its_header_says()
    {
        const string source = """
            <!-- a comment
            ## Not a topic
            -->
            # First
            ## Alpha topic
            keywords: one, two words
            A paragraph with **Scan** and `code`
            on two lines.

            ### Small heading
            1. Step one
            2. Step two with {name}
            - A bullet. See "Beta topic".

            # Second
            ## Beta topic
            Body.
            """;
        var library = HelpLibrary.Parse(source, new Dictionary<string, string> { ["name"] = "a value" });

        Assert.Equal(new[] { "First", "Second" }, library.Sections.Select(section => section.Title).ToArray());
        var alpha = Assert.Single(library.Sections[0].Topics);
        Assert.Equal("Alpha topic", alpha.Title);
        Assert.Equal("First", alpha.Section);
        Assert.Equal(new[] { "one", "two words" }, alpha.Keywords.ToArray());
        Assert.Equal(
            new[] { HelpBlockKind.Paragraph, HelpBlockKind.Heading, HelpBlockKind.Step, HelpBlockKind.Step, HelpBlockKind.Bullet },
            alpha.Blocks.Select(block => block.Kind).ToArray());
        Assert.Equal("A paragraph with Scan and code on two lines.", alpha.Blocks[0].Text);
        Assert.Contains(alpha.Blocks[0].Inlines, inline => inline.Style == HelpInlineStyle.UiName && inline.Text == "Scan");
        Assert.Contains(alpha.Blocks[0].Inlines, inline => inline.Style == HelpInlineStyle.Literal && inline.Text == "code");
        Assert.Equal(1, alpha.Blocks[2].Number);
        Assert.Equal(2, alpha.Blocks[3].Number);
        Assert.Equal("Step two with a value", alpha.Blocks[3].Text);
        Assert.Contains(alpha.Blocks[4].Inlines, inline => inline.Style == HelpInlineStyle.TopicLink && inline.Text == "Beta topic");
        Assert.Equal("A bullet. See \"Beta topic\".", alpha.Blocks[4].Text);
        Assert.Same(alpha, library.Find("alpha TOPIC"));
        Assert.Null(library.Find("Not a topic"));
    }

    private static HelpTopic Topic(string title) =>
        Help.Find(title) ?? throw new InvalidOperationException($"There is no help topic called \"{title}\".");

    private static HashSet<string> Literals(HelpTopic topic) =>
        topic.Blocks
            .SelectMany(block => block.Inlines)
            .Where(inline => inline.Style == HelpInlineStyle.Literal)
            .Select(inline => inline.Text)
            .ToHashSet(StringComparer.Ordinal);

    private static IEnumerable<(HelpTopic Topic, string Text)> Inlines(HelpInlineStyle style)
    {
        foreach (var topic in Help.Topics)
        {
            foreach (var block in topic.Blocks)
            {
                foreach (var inline in block.Inlines)
                {
                    if (inline.Style == style)
                        yield return (topic, inline.Text);
                }
            }
        }
    }

    /// <summary>The bullets of a topic that start with a code, by that code.</summary>
    private static Dictionary<string, HelpBlock> CodeBullets(string title)
    {
        var bullets = new Dictionary<string, HelpBlock>(StringComparer.Ordinal);
        foreach (var block in Topic(title).Blocks)
        {
            if (block.Kind == HelpBlockKind.Bullet && block.Inlines.Count > 0 && block.Inlines[0].Style == HelpInlineStyle.Literal)
                bullets.Add(block.Inlines[0].Text, block);
        }
        return bullets;
    }

    private static HashSet<string> ReasonCodes() =>
        typeof(VersionReasonCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);

    private static ProgramRecord Sample(
        string fileName,
        string? folder = null,
        string kind = "Executable",
        string? productVersion = null,
        string? productVersionNumeric = null,
        string? fileVersion = null,
        string? fileVersionNumeric = null,
        string? productName = null,
        string? originalFileName = null,
        string? readError = null)
    {
        var relative = folder == null ? fileName : folder + @"\" + fileName;
        var record = new ProgramRecord
        {
            FullPath = @"D:\Software\" + relative,
            RelativePath = relative,
            FileName = fileName,
            Extension = Path.GetExtension(fileName),
            Kind = kind,
            FolderContext = folder,
            ProductVersion = productVersion,
            ProductVersionNumeric = productVersionNumeric,
            FileVersion = fileVersion,
            FileVersionNumeric = fileVersionNumeric,
            ProductName = productName,
            OriginalFileName = originalFileName,
            ReadError = readError
        };
        ProgramRecordFinisher.Finish(record);
        return record;
    }

    /// <summary>Files made up to bring out every reason, every confidence level and every version source.</summary>
    private static List<ProgramRecord> SampleRecords() =>
    [
        Sample("setup.exe"),
        Sample("setup.exe", readError: "Access is denied."),
        Sample("setup.exe", productVersion: "1.0.0.0"),
        Sample("setup.exe", folder: "App 4.8"),
        Sample("7z2408-x64.exe"),
        Sample("setup.exe", productName: "Contoso 5.1"),
        Sample("setup.exe", originalFileName: "tool-2.3.exe"),
        Sample("setup.exe", productVersion: "2024"),
        Sample("tool-1.2.3.exe", folder: "Tool 2.0"),
        Sample("tool-1.2.3.exe"),
        Sample("tool-1.2.3.exe", productVersion: "2.0.0"),
        Sample("tool.exe", productVersion: "2.0.0", originalFileName: "tool-1.5.0.exe"),
        Sample("tool.exe", productVersion: "2.0.0", productName: "Contoso 5.1"),
        Sample("tool.exe", folder: "SDK 4.8", productVersion: "2.0.0"),
        Sample("tool.exe", productVersion: "2.0.0", fileVersion: "3.1.0"),
        Sample("tool.exe", productVersion: "2.0.0", productVersionNumeric: "2.1.5.0", fileVersionNumeric: "3.1.0.7"),
        Sample("tool-3.2.1.exe", productVersion: "1.0.0.0", fileVersion: "1.0.0.0"),
        Sample("tool.msi", kind: "Windows Installer", productVersion: "6.1.0"),
        Sample("tool.msix", kind: "MSIX package", productVersion: "7.0.1.0")
    ];

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "ProgramFinder.slnx")))
            directory = directory.Parent;
        return directory?.FullName
            ?? throw new InvalidOperationException("The tests must run from inside the repository, so they can read the app's XAML.");
    }

    private static IEnumerable<string> SourceFiles(string folder, string pattern) =>
        Directory.EnumerateFiles(folder, pattern, SearchOption.AllDirectories)
            .Where(path => !path.Contains(@"\obj\", StringComparison.OrdinalIgnoreCase) && !path.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase));

    private static string SourceText(string folder) =>
        string.Join('\n', SourceFiles(folder, "*.cs").Concat(SourceFiles(folder, "*.xaml")).Select(File.ReadAllText));

    /// <summary>Every piece of text the app's windows show: headers, button and tick box captions, labels and titles.</summary>
    private static HashSet<string> XamlNames()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in SourceFiles(Path.Combine(RepoRoot(), "src", "ProgramFinder.App"), "*.xaml"))
        {
            foreach (var element in XDocument.Load(path).Descendants())
            {
                foreach (var attribute in element.Attributes())
                {
                    var name = attribute.Name.LocalName;
                    if (name is "Header" or "Content")
                        names.Add(WithoutAccessKey(attribute.Value));
                    else if (name is "Text" or "Title")
                        names.Add(attribute.Value);
                }
            }
        }
        return names;
    }

    /// <summary>The main window's menus: each top menu name with the items under it.</summary>
    private static Dictionary<string, List<string>> Menus()
    {
        var window = XDocument.Load(Path.Combine(RepoRoot(), "src", "ProgramFinder.App", "MainWindow.xaml"));
        var bar = window.Descendants().First(element => element.Name.LocalName == "Menu");
        var menus = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var top in bar.Elements().Where(element => element.Name.LocalName == "MenuItem"))
        {
            menus[WithoutAccessKey((string?)top.Attribute("Header") ?? "")] = top.Elements()
                .Where(element => element.Name.LocalName == "MenuItem")
                .Select(element => WithoutAccessKey((string?)element.Attribute("Header") ?? ""))
                .ToList();
        }
        return menus;
    }

    private static string WithoutAccessKey(string header)
    {
        var index = header.IndexOf('_');
        return index < 0 ? header : header.Remove(index, 1);
    }

    /// <summary>Whole string literals in the app's code, for captions the code sets instead of the XAML.</summary>
    private static HashSet<string> CodeStrings(string folder)
    {
        var strings = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in SourceFiles(folder, "*.cs"))
        {
            foreach (Match match in StringLiteral().Matches(File.ReadAllText(path)))
                strings.Add(match.Groups[1].Value);
        }
        return strings;
    }

    [GeneratedRegex(@"\{[A-Za-z]+\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex("""\b[Ss]ee ((?:"[^"]+"(?:,? and |, )?)+)""")]
    private static partial Regex SeeReference();

    [GeneratedRegex("\"([^\"]+)\"")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"^[a-z]+(?:-[a-z]+)+$")]
    private static partial Regex CodeShaped();

    [GeneratedRegex(@"^[a-z]+(?:[A-Z][a-z]+)+$")]
    private static partial Regex CamelCase();

    [GeneratedRegex(@"\*\*(File|Help)\*\* > \*\*([^*]+)\*\*")]
    private static partial Regex MenuPath();

    [GeneratedRegex("AboutTopic = \"([^\"]+)\"")]
    private static partial Regex AboutConstant();

    [GeneratedRegex(@"(?<![\w-])--[a-z][a-z-]*")]
    private static partial Regex Switch();

    [GeneratedRegex("\"([A-Za-z]+)\":")]
    private static partial Regex JsonField();

    [GeneratedRegex(@"^[\w\\.-]*\w\.(?:json|jsonl|log|tmp)$", RegexOptions.IgnoreCase)]
    private static partial Regex FileName();

    [GeneratedRegex("\"((?:[^\"\\\\]|\\\\.)*)\"")]
    private static partial Regex StringLiteral();
}
