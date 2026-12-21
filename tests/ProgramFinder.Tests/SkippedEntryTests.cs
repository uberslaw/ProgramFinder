using System.Text.Json;
using ProgramFinder.Core;

namespace ProgramFinder.Tests;

/// <summary>
/// Nothing the user asked to scan may be left out without a trace. These tests cover what is read,
/// what is skipped on purpose, and where each skipped entry shows up.
///
/// Junctions, the Offline attribute and a reparse tag on a file are made for real, which needs no
/// special rights. A cloud placeholder, a deduplicated file that reads, a DFS folder and a mounted
/// drive cannot be made on a test PC, so for those the scanner is given the attributes and tags
/// through <see cref="FakeProbe"/> and the files underneath are ordinary ones.
/// </summary>
public class SkippedEntryTests
{
    private static readonly byte[] Stub = [0x4D, 0x5A, 0x00, 0x00];

    private const FileAttributes Reparse = FileAttributes.ReparsePoint;
    private const uint CloudTagInUse = 0x9000601A;

    // ---- The rules, from attributes and tags alone ----

    [Theory]
    [InlineData(FileAttributes.Archive, 0u, null)]
    // Stored by Windows Server Data Deduplication: reads like any other file.
    [InlineData(FileAttributes.Archive | Reparse | FileAttributes.SparseFile, ReparseTags.Dedup, null)]
    // A link to a file: opening it reads the file it points to.
    [InlineData(FileAttributes.Archive | Reparse, ReparseTags.SymbolicLink, null)]
    // A cloud file that is kept on this drive.
    [InlineData(FileAttributes.Archive | Reparse, CloudTagInUse, null)]
    // A tag this app has never heard of: try it, and let a failure show as a read error.
    [InlineData(FileAttributes.Archive | Reparse, 0x80000099u, null)]
    [InlineData(FileAttributes.Archive | Reparse, 0u, null)]
    // An online-only cloud file as Windows shows it to most programs: no reparse attribute at all.
    [InlineData(FileAttributes.Archive | ScanEntryRules.RecallOnDataAccess, 0u, SkipReasonCodes.OnlineOnly)]
    // The same file as Explorer and PowerShell see it.
    [InlineData(FileAttributes.Archive | Reparse | FileAttributes.Offline | FileAttributes.SparseFile | ScanEntryRules.RecallOnDataAccess, CloudTagInUse, SkipReasonCodes.OnlineOnly)]
    [InlineData(FileAttributes.Archive | ScanEntryRules.RecallOnOpen, 0u, SkipReasonCodes.OnlineOnly)]
    // Moved to an archive by a storage system.
    [InlineData(FileAttributes.Archive | FileAttributes.Offline, 0u, SkipReasonCodes.OnlineOnly)]
    // A deduplicated file cannot also be online-only, but if the attributes say so they win.
    [InlineData(FileAttributes.Archive | Reparse | FileAttributes.Offline, ReparseTags.Dedup, SkipReasonCodes.OnlineOnly)]
    [InlineData(FileAttributes.Archive | Reparse, ReparseTags.AppExecutionAlias, SkipReasonCodes.AppAlias)]
    public void A_file_is_read_unless_reading_would_download_it_or_it_holds_nothing(FileAttributes attributes, uint tag, string? expected)
    {
        Assert.Equal(expected, ScanEntryRules.SkipCodeForFile(attributes, tag));
    }

    [Theory]
    [InlineData(FileAttributes.Directory, 0u, null, FolderRule.Walk)]
    [InlineData(FileAttributes.Directory | Reparse, ReparseTags.MountPoint, @"D:\Elsewhere", FolderRule.SkipLink)]
    [InlineData(FileAttributes.Directory | Reparse, ReparseTags.SymbolicLink, @"\\server\share\Elsewhere", FolderRule.SkipLink)]
    // A link whose target cannot be read is still a link.
    [InlineData(FileAttributes.Directory | Reparse, ReparseTags.MountPoint, null, FolderRule.SkipLink)]
    [InlineData(FileAttributes.Directory | Reparse, 0u, @"D:\Elsewhere", FolderRule.SkipLink)]
    // A whole drive mounted in a folder is part of the folder.
    [InlineData(FileAttributes.Directory | Reparse, ReparseTags.MountPoint, @"\\?\Volume{0a1b2c3d-0000-0000-0000-100000000000}\", FolderRule.WalkOnce)]
    // A DFS folder stands for a share and is part of the namespace being scanned.
    [InlineData(FileAttributes.Directory | Reparse, ReparseTags.Dfs, null, FolderRule.WalkOnce)]
    [InlineData(FileAttributes.Directory | Reparse, 0u, null, FolderRule.WalkOnce)]
    // Marked, but real folders that cannot lead anywhere else.
    [InlineData(FileAttributes.Directory | Reparse, CloudTagInUse, null, FolderRule.Walk)]
    [InlineData(FileAttributes.Directory | Reparse, 0x80000012u, null, FolderRule.Walk)]
    public void A_folder_is_entered_unless_it_is_a_link_to_another_folder(FileAttributes attributes, uint tag, string? target, FolderRule expected)
    {
        Assert.Equal(expected, ScanEntryRules.ForFolder(attributes, tag, target));
    }

    [Theory]
    [InlineData(@"\\?\Volume{0a1b2c3d-0000-0000-0000-100000000000}\", true)]
    [InlineData(@"\??\Volume{0a1b2c3d-0000-0000-0000-100000000000}\", true)]
    [InlineData(@"Volume{0a1b2c3d-0000-0000-0000-100000000000}", true)]
    [InlineData(@"\\?\Volume{0a1b2c3d-0000-0000-0000-100000000000}\Folder", false)]
    [InlineData(@"D:\", false)]
    [InlineData(@"D:\Folder", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_a_whole_drive_counts_as_a_mounted_drive(string? target, bool expected)
    {
        Assert.Equal(expected, ScanEntryRules.IsMountedDrive(target));
    }

    // ---- Real links and real attributes ----

    [Fact]
    public async Task A_junction_to_another_folder_is_not_followed_and_is_reported_with_where_it_points()
    {
        var root = TestSupport.CreateFolder();
        var outside = TestSupport.CreateFolder();
        try
        {
            var apps = Directory.CreateDirectory(Path.Combine(root, "Apps")).FullName;
            File.WriteAllBytes(Path.Combine(apps, "real.exe"), Stub);
            File.WriteAllBytes(Path.Combine(outside, "elsewhere.exe"), Stub);
            var link = Path.Combine(apps, "Shared");
            TestSupport.CreateJunction(link, outside);
            var topLink = Path.Combine(root, "TopLink");
            TestSupport.CreateJunction(topLink, outside);

            var result = await Scan(root);

            Assert.Equal(["real.exe"], result.Programs.Select(program => program.FileName));
            Assert.Equal(2, result.SkippedEntries.Count);
            foreach (var path in new[] { link, topLink })
            {
                var entry = Assert.Single(result.SkippedEntries, item => SamePath(item.Path, path));
                Assert.Equal(SkippedEntry.FolderKind, entry.Kind);
                Assert.Equal(SkipReasonCodes.FolderLink, entry.Code);
                Assert.Equal(SkipReasonCodes.Reason(SkipReasonCodes.FolderLink), entry.Reason);
                Assert.True(SamePath(entry.Target!, outside), $"The target was {entry.Target}.");
            }

            // A link is not one of the folders being scanned.
            Assert.Equal(1, result.TopLevelFolderCount);
            Assert.Equal(0, result.SubfolderCount);
            Assert.Empty(result.DiscoveryErrors);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(outside);
        }
    }

    [Fact]
    public async Task A_junction_that_leads_back_to_the_scan_folder_cannot_trap_the_scan()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var apps = Directory.CreateDirectory(Path.Combine(root, "Apps", "Deep")).FullName;
            File.WriteAllBytes(Path.Combine(apps, "real.exe"), Stub);
            var loop = Path.Combine(apps, "back-to-start");
            TestSupport.CreateJunction(loop, root);

            var scan = Scan(root);
            Assert.Same(scan, await Task.WhenAny(scan, Task.Delay(TimeSpan.FromSeconds(30))));
            var result = await scan;

            Assert.Equal(["real.exe"], result.Programs.Select(program => program.FileName));
            var entry = Assert.Single(result.SkippedEntries);
            Assert.True(SamePath(entry.Path, loop));
            Assert.Equal(SkipReasonCodes.FolderLink, entry.Code);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task The_scan_folder_itself_may_be_a_link_because_the_user_chose_it()
    {
        var holder = TestSupport.CreateFolder();
        var target = TestSupport.CreateFolder();
        try
        {
            var inside = Directory.CreateDirectory(Path.Combine(target, "Tools")).FullName;
            File.WriteAllBytes(Path.Combine(inside, "tool.exe"), Stub);
            var link = Path.Combine(holder, "LinkToTools");
            TestSupport.CreateJunction(link, target);

            var result = await Scan(link);

            Assert.Equal(["tool.exe"], result.Programs.Select(program => program.FileName));
            Assert.Empty(result.SkippedEntries);
        }
        finally
        {
            TestSupport.DeleteFolder(holder);
            TestSupport.DeleteFolder(target);
        }
    }

    [Fact]
    public async Task A_file_with_a_deduplication_tag_is_no_longer_dropped()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var file = Path.Combine(root, "deduplicated.exe");
            File.Copy(TestSupport.RealProgram(), file);
            TestSupport.SetReparseTag(file, ReparseTags.Dedup);
            Assert.True((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0);
            Assert.Equal(ReparseTags.Dedup, new EntryProbe().ReparseTag(file));

            var result = await Scan(root);

            // It is listed and an attempt is made to read it. This PC has no deduplication driver, so
            // Windows refuses to open it, and that is reported on the row instead of being hidden.
            var program = Assert.Single(result.Programs);
            Assert.Equal("deduplicated.exe", program.FileName);
            Assert.False(string.IsNullOrWhiteSpace(program.ReadError), "A file that cannot be opened has to say so.");
            Assert.True(program.NeedsAttention);
            Assert.Contains(program.AttentionReasons, reason => reason.Code == VersionReasonCodes.ReadError);
            Assert.Empty(result.SkippedEntries);
            Assert.Equal(1, result.ExeCount);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task An_app_execution_alias_is_skipped_and_reported()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var alias = Path.Combine(root, "store-app.exe");
            File.WriteAllBytes(alias, Stub);
            TestSupport.SetReparseTag(alias, ReparseTags.AppExecutionAlias);
            File.WriteAllBytes(Path.Combine(root, "real.exe"), Stub);

            var result = await Scan(root);

            Assert.Equal(["real.exe"], result.Programs.Select(program => program.FileName));
            var entry = Assert.Single(result.SkippedEntries);
            Assert.True(SamePath(entry.Path, alias));
            Assert.Equal(SkippedEntry.FileKind, entry.Kind);
            Assert.Equal(SkipReasonCodes.AppAlias, entry.Code);
            Assert.Equal(1, result.ExeCount);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task A_file_with_the_offline_attribute_is_skipped_reported_and_never_opened()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, "Archive")).FullName;
            var offline = Path.Combine(folder, "archived.exe");
            File.WriteAllBytes(offline, Stub);
            File.SetAttributes(offline, FileAttributes.Archive | FileAttributes.Offline);
            File.WriteAllBytes(Path.Combine(folder, "here.exe"), Stub);

            ScanResult result;
            // Nothing else can open the file while this is held. A scan that tried would report an error.
            using (new FileStream(offline, FileMode.Open, FileAccess.Read, FileShare.None))
                result = await Scan(root);

            var program = Assert.Single(result.Programs);
            Assert.Equal("here.exe", program.FileName);
            Assert.Null(program.ReadError);
            var entry = Assert.Single(result.SkippedEntries);
            Assert.True(SamePath(entry.Path, offline));
            Assert.Equal(SkippedEntry.FileKind, entry.Kind);
            Assert.Equal(SkipReasonCodes.OnlineOnly, entry.Code);
            Assert.Null(entry.Target);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task A_single_file_chosen_for_scanning_is_reported_when_it_is_left_out()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var offline = Path.Combine(root, "archived.exe");
            File.WriteAllBytes(offline, Stub);
            File.SetAttributes(offline, FileAttributes.Archive | FileAttributes.Offline);

            var result = await Scan(offline);

            Assert.Empty(result.Programs);
            var entry = Assert.Single(result.SkippedEntries);
            Assert.Equal(SkipReasonCodes.OnlineOnly, entry.Code);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task A_link_to_a_file_is_read_through_to_the_file_it_points_to()
    {
        var root = TestSupport.CreateFolder();
        var outside = TestSupport.CreateFolder();
        try
        {
            var real = Path.Combine(outside, "real.exe");
            File.Copy(TestSupport.RealProgram(), real);
            var link = Path.Combine(root, "linked.exe");
            try
            {
                File.CreateSymbolicLink(link, real);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Windows lets only administrators, or anyone on a PC in Developer Mode, make this kind
                // of link. Without it there is nothing to scan, and the rule is covered by the theory above.
                return;
            }

            var result = await Scan(root);

            var program = Assert.Single(result.Programs);
            Assert.Equal("linked.exe", program.FileName);
            Assert.Null(program.ReadError);
            Assert.False(string.IsNullOrWhiteSpace(program.BestVersion));
            Assert.Equal(new FileInfo(real).Length, program.SizeBytes);
            Assert.Empty(result.SkippedEntries);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(outside);
        }
    }

    // ---- Attributes and tags supplied, files underneath ordinary ----

    [Fact]
    public async Task A_deduplicated_file_is_read_like_any_other_file()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, "Installers")).FullName;
            var file = Path.Combine(folder, "deduplicated.exe");
            File.Copy(TestSupport.RealProgram(), file);
            var probe = new FakeProbe();
            probe.AttributesOf[file] = FileAttributes.Archive | Reparse | FileAttributes.SparseFile;
            probe.Tags[file] = ReparseTags.Dedup;

            var result = await Scan(root, probe);

            var program = Assert.Single(result.Programs);
            Assert.Equal("deduplicated.exe", program.FileName);
            Assert.Null(program.ReadError);
            Assert.False(string.IsNullOrWhiteSpace(program.BestVersion));
            Assert.Equal("PE ProductVersion", program.BestVersionSource);
            Assert.Equal(new FileInfo(file).Length, program.SizeBytes);
            Assert.Empty(result.SkippedEntries);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task An_online_only_cloud_file_is_skipped_reported_and_never_opened()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, "Cloud")).FullName;
            var placeholder = Path.Combine(folder, "online-only.exe");
            File.WriteAllBytes(placeholder, Stub);
            var kept = Path.Combine(folder, "kept-on-this-pc.exe");
            File.WriteAllBytes(kept, Stub);
            var inRoot = Path.Combine(root, "online-only-in-root.msi");
            File.WriteAllBytes(inRoot, Stub);
            var probe = new FakeProbe();
            // What a program is shown for a OneDrive file that is not on the PC: no reparse attribute.
            probe.AttributesOf[placeholder] = FileAttributes.Archive | ScanEntryRules.RecallOnDataAccess;
            probe.AttributesOf[inRoot] = FileAttributes.Archive | ScanEntryRules.RecallOnDataAccess;
            // And for one that is on the PC, in the programs that are shown the marker.
            probe.AttributesOf[kept] = FileAttributes.Archive | Reparse;
            probe.Tags[kept] = CloudTagInUse;

            ScanResult result;
            using (new FileStream(placeholder, FileMode.Open, FileAccess.Read, FileShare.None))
            using (new FileStream(inRoot, FileMode.Open, FileAccess.Read, FileShare.None))
                result = await Scan(root, probe);

            var program = Assert.Single(result.Programs);
            Assert.Equal("kept-on-this-pc.exe", program.FileName);
            Assert.Null(program.ReadError);
            Assert.Equal(2, result.SkippedEntries.Count);
            Assert.All(result.SkippedEntries, entry =>
            {
                Assert.Equal(SkipReasonCodes.OnlineOnly, entry.Code);
                Assert.Equal(SkippedEntry.FileKind, entry.Kind);
            });
            Assert.Contains(result.SkippedEntries, entry => SamePath(entry.Path, placeholder));
            Assert.Contains(result.SkippedEntries, entry => SamePath(entry.Path, inRoot));
            // Files that are not read are not in the totals of files to read.
            Assert.Equal(1, result.ExeCount);
            Assert.Equal(0, result.MsiCount);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task A_file_that_went_online_only_after_it_was_listed_is_not_downloaded()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var file = Path.Combine(root, "freed-up-later.exe");
            File.WriteAllBytes(file, Stub);
            var probe = new FakeProbe();
            probe.LaterAttributesOf[file] = FileAttributes.Archive | ScanEntryRules.RecallOnDataAccess;

            ScanResult result;
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
                result = await Scan(root, probe);

            var program = Assert.Single(result.Programs);
            Assert.Equal(ScanEntryRules.BecameOnlineOnlyMessage, program.ReadError);
            Assert.True(program.NeedsAttention);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task A_dfs_folder_is_scanned_at_the_top_level_and_further_down()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var top = Directory.CreateDirectory(Path.Combine(root, "Programs")).FullName;
            File.WriteAllBytes(Path.Combine(top, "top.exe"), Stub);
            var site = Directory.CreateDirectory(Path.Combine(root, "Site")).FullName;
            var nested = Directory.CreateDirectory(Path.Combine(site, "Programs")).FullName;
            File.WriteAllBytes(Path.Combine(nested, "nested.exe"), Stub);
            var probe = new FakeProbe();
            foreach (var folder in new[] { top, nested })
            {
                probe.AttributesOf[folder] = FileAttributes.Directory | Reparse;
                probe.Tags[folder] = ReparseTags.Dfs;
            }

            var result = await Scan(root, probe);

            Assert.Equal(["nested.exe", "top.exe"], result.Programs.Select(program => program.FileName).Order());
            Assert.Empty(result.SkippedEntries);
            Assert.Equal(2, result.TopLevelFolderCount);
            Assert.Equal(2, result.TopLevelFoldersFinished);
            Assert.Equal(1, result.SubfolderCount);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task A_dfs_folder_that_leads_back_or_repeats_is_entered_once_only()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var first = Directory.CreateDirectory(Path.Combine(root, "A-first")).FullName;
            File.WriteAllBytes(Path.Combine(first, "once.exe"), Stub);
            var again = Directory.CreateDirectory(Path.Combine(root, "B-same-share-again")).FullName;
            File.WriteAllBytes(Path.Combine(again, "once.exe"), Stub);
            var plain = Directory.CreateDirectory(Path.Combine(root, "C-plain", "Deep")).FullName;
            var backToRoot = Directory.CreateDirectory(Path.Combine(plain, "back-to-the-scan-folder")).FullName;
            File.WriteAllBytes(Path.Combine(backToRoot, "never.exe"), Stub);
            var backToParent = Directory.CreateDirectory(Path.Combine(plain, "back-to-the-folder-above")).FullName;
            File.WriteAllBytes(Path.Combine(backToParent, "never.exe"), Stub);

            var probe = new FakeProbe();
            foreach (var folder in new[] { first, again, backToRoot, backToParent })
            {
                probe.AttributesOf[folder] = FileAttributes.Directory | Reparse;
                probe.Tags[folder] = ReparseTags.Dfs;
            }

            // Two DFS folders that stand for the same share, and two that lead back up the tree.
            probe.Identities[again] = probe.RealIdentity(first);
            probe.Identities[backToRoot] = probe.RealIdentity(root);
            probe.Identities[backToParent] = probe.RealIdentity(plain);

            var result = await Scan(root, probe);

            var program = Assert.Single(result.Programs);
            Assert.True(SamePath(program.FullPath, Path.Combine(first, "once.exe")));
            Assert.Equal(3, result.SkippedEntries.Count);
            Assert.All(result.SkippedEntries, entry =>
            {
                Assert.Equal(SkipReasonCodes.FolderRepeat, entry.Code);
                Assert.Equal(SkippedEntry.FolderKind, entry.Kind);
                Assert.Equal(SkipReasonCodes.Reason(SkipReasonCodes.FolderRepeat), entry.Reason);
            });
            foreach (var folder in new[] { again, backToRoot, backToParent })
                Assert.Contains(result.SkippedEntries, entry => SamePath(entry.Path, folder));
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task Linked_folders_that_cannot_be_identified_are_followed_only_so_deep()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var probe = new FakeProbe { NoIdentities = true };
            var current = root;
            var levels = new List<string>();
            for (var level = 1; level <= 10; level++)
            {
                current = Directory.CreateDirectory(Path.Combine(current, "L" + level)).FullName;
                File.WriteAllBytes(Path.Combine(current, $"level{level}.exe"), Stub);
                probe.AttributesOf[current] = FileAttributes.Directory | Reparse;
                probe.Tags[current] = ReparseTags.Dfs;
                levels.Add(current);
            }

            var result = await Scan(root, probe);

            // Eight are entered. The ninth is refused and said so, and the tenth is never reached.
            Assert.Equal(8, result.Programs.Count);
            var entry = Assert.Single(result.SkippedEntries);
            Assert.True(SamePath(entry.Path, levels[8]));
            Assert.Equal(SkipReasonCodes.FolderRepeat, entry.Code);
            Assert.Equal(SkipReasonCodes.TooManyLinkedFoldersReason, entry.Reason);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task A_drive_mounted_in_a_folder_is_scanned_once()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var mounted = Directory.CreateDirectory(Path.Combine(root, "Apps", "MoreSpace")).FullName;
            File.WriteAllBytes(Path.Combine(mounted, "on-the-other-drive.exe"), Stub);
            var mountedAgain = Directory.CreateDirectory(Path.Combine(root, "Apps", "SameDriveAgain")).FullName;
            File.WriteAllBytes(Path.Combine(mountedAgain, "on-the-other-drive.exe"), Stub);
            const string drive = @"\\?\Volume{0a1b2c3d-0000-0000-0000-100000000000}\";
            var probe = new FakeProbe();
            foreach (var folder in new[] { mounted, mountedAgain })
            {
                probe.AttributesOf[folder] = FileAttributes.Directory | Reparse;
                probe.Tags[folder] = ReparseTags.MountPoint;
                probe.Targets[folder] = drive;
                probe.Identities[folder] = "0A1B2C3D:0005000000000005";
            }

            var result = await Scan(root, probe);

            Assert.Single(result.Programs);
            var entry = Assert.Single(result.SkippedEntries);
            Assert.Equal(SkipReasonCodes.FolderRepeat, entry.Code);
            Assert.Equal(drive, entry.Target);
            // Which of the two is entered depends on the order Windows lists them in.
            Assert.Contains(new[] { mounted, mountedAgain }, folder => SamePath(folder, entry.Path));
            Assert.False(SamePath(Path.GetDirectoryName(result.Programs[0].FullPath)!, entry.Path));
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    // ---- Where skipped entries show up ----

    [Fact]
    public async Task The_running_count_only_grows_and_ends_on_the_number_reported()
    {
        var root = TestSupport.CreateFolder();
        var outside = TestSupport.CreateFolder();
        try
        {
            foreach (var name in new[] { "Alpha", "Beta", "Gamma" })
            {
                var folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
                File.WriteAllBytes(Path.Combine(folder, "real.exe"), Stub);
                TestSupport.CreateJunction(Path.Combine(folder, "link"), outside);
            }

            var updates = new List<ScanProgress>();
            var result = await Scan(root, updates: updates);

            Assert.Equal(3, result.SkippedEntries.Count);
            var count = 0;
            foreach (var update in updates)
            {
                Assert.True(update.SkippedCount >= count, "The skipped count went down.");
                count = update.SkippedCount;
            }

            Assert.Equal(3, updates[^1].SkippedCount);
            Assert.Contains(updates, update => update.Phase == "Enumerating" && update.SkippedCount is > 0 and < 3);
            var lines = new ScanProgressBoard().Update(updates.First(update => update.SkippedCount == 2), TimeSpan.FromSeconds(1), paused: false);
            Assert.Equal("No folders have been unreadable so far · 2 files or folders skipped on purpose so far", lines.Unreadable);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(outside);
        }
    }

    [Fact]
    public void The_lines_on_screen_say_how_many_were_skipped_and_of_which_kinds()
    {
        Assert.Equal("", SkipReasonCodes.CountLine(0, running: true));
        Assert.Equal("1 file or folder skipped on purpose so far", SkipReasonCodes.CountLine(1, running: true));
        Assert.Equal("1,204 files or folders skipped on purpose", SkipReasonCodes.CountLine(1204, running: false));

        Assert.Equal("No folders have been unreadable so far", ScanProgressBoard.LeftOutLine(0, 0, running: true));
        Assert.Equal("3 folders could not be read so far · 2 files or folders skipped on purpose so far", ScanProgressBoard.LeftOutLine(3, 2, running: true));
        Assert.Equal("", ScanProgressBoard.LeftOutLine(0, 0, running: false));
        Assert.Equal("2 files or folders skipped on purpose", ScanProgressBoard.LeftOutLine(0, 2, running: false));
        Assert.Equal("1 folder could not be read · 1 file or folder skipped on purpose", ScanProgressBoard.LeftOutLine(1, 1, running: false));

        var entries = new List<SkippedEntry>
        {
            Entry(@"D:\S\a", SkipReasonCodes.FolderLink),
            Entry(@"D:\S\b.exe", SkipReasonCodes.OnlineOnly),
            Entry(@"D:\S\c", SkipReasonCodes.FolderLink),
            Entry(@"D:\S\d", SkipReasonCodes.FolderRepeat),
            Entry(@"D:\S\e.exe", SkipReasonCodes.AppAlias)
        };
        Assert.Equal("1 online-only file, 1 app execution alias, 2 links to other folders, 1 repeated folder", SkipReasonCodes.Summarize(entries));
        Assert.Null(ScanProgressBoard.LeftOutBanner(0, []));
        Assert.Equal(
            "2 folders could not be read. They are listed with the reason in the export and in last-scan.log.",
            ScanProgressBoard.LeftOutBanner(2, []));
        Assert.Equal(
            "1 file or folder was skipped on purpose (1 online-only file). They are listed with the reason in the export and in last-scan.log.",
            ScanProgressBoard.LeftOutBanner(0, [entries[1]]));
        Assert.Equal(
            "1 folder could not be read. 5 files or folders were skipped on purpose (1 online-only file, 1 app execution alias, 2 links to other folders, 1 repeated folder). They are listed with the reason in the export and in last-scan.log.",
            ScanProgressBoard.LeftOutBanner(1, entries));
    }

    [Fact]
    public void Every_reason_code_has_its_own_words()
    {
        Assert.Equal(4, SkipReasonCodes.All.Count);
        var fallback = SkipReasonCodes.Reason("no-such-code");
        foreach (var code in SkipReasonCodes.All)
        {
            Assert.NotEqual(fallback, SkipReasonCodes.Reason(code));
            Assert.Matches("^1 [a-z]", SkipReasonCodes.Summarize([Entry(@"D:\x", code)]));
            Assert.Matches("^2 [a-z]", SkipReasonCodes.Summarize([Entry(@"D:\x", code), Entry(@"D:\y", code)]));
        }
    }

    [Fact]
    public void The_log_lists_each_skipped_entry_with_its_reason()
    {
        var link = Entry(@"\\server\share\Apps\Latest", SkipReasonCodes.FolderLink, SkippedEntry.FolderKind, @"D:\Apps\v9");
        var placeholder = Entry(@"\\server\share\Apps\big.msi", SkipReasonCodes.OnlineOnly);
        var text = ScanLog.Format(new ScanResult
        {
            RootPath = @"\\server\share",
            SkippedEntries = [link, placeholder]
        });

        var lines = text.Split(["\r\n", "\n"], StringSplitOptions.None);
        Assert.Contains("Skipped on purpose: 2 (1 online-only file, 1 link to another folder)", lines);
        Assert.Contains(@"\\server\share\Apps\Latest: [folder-link] " + SkipReasonCodes.Reason(SkipReasonCodes.FolderLink) + @" It points to D:\Apps\v9", lines);
        Assert.Contains(@"\\server\share\Apps\big.msi: [online-only] " + SkipReasonCodes.Reason(SkipReasonCodes.OnlineOnly), lines);

        Assert.Contains("Skipped on purpose: 0", ScanLog.Format(new ScanResult()).Split(["\r\n", "\n"], StringSplitOptions.None));

        var many = Enumerable.Range(0, ScanLog.SkippedLinesLimit + 25)
            .Select(index => Entry($@"D:\S\{index}.exe", SkipReasonCodes.OnlineOnly))
            .ToList();
        var capped = ScanLog.Format(new ScanResult { SkippedEntries = many });
        Assert.Contains($@"D:\S\{ScanLog.SkippedLinesLimit - 1}.exe: ", capped);
        Assert.DoesNotContain($@"D:\S\{ScanLog.SkippedLinesLimit}.exe: ", capped);
        Assert.Contains("25 more are not listed here. All of them are in the export.", capped);
    }

    [Fact]
    public void The_export_carries_skipped_entries_and_older_packs_still_load()
    {
        var folder = TestSupport.CreateFolder();
        try
        {
            var path = Path.Combine(folder, "pack.json");
            var export = new ScanExport
            {
                RootPath = @"\\server\share",
                SkippedEntries =
                [
                    Entry(@"\\server\share\Apps\Latest", SkipReasonCodes.FolderLink, SkippedEntry.FolderKind, @"D:\Apps\v9"),
                    Entry(@"\\server\share\Apps\big.msi", SkipReasonCodes.OnlineOnly)
                ],
                Programs = [new ProgramRecord { FullPath = @"\\server\share\a.exe", FileName = "a.exe" }]
            };
            ScanExportWriter.WriteVerified(path, export);

            using (var document = JsonDocument.Parse(File.ReadAllText(path)))
            {
                var entries = document.RootElement.GetProperty("skippedEntries");
                Assert.Equal(2, entries.GetArrayLength());
                var first = entries[0];
                Assert.Equal(@"\\server\share\Apps\Latest", first.GetProperty("path").GetString());
                Assert.Equal("folder", first.GetProperty("kind").GetString());
                Assert.Equal("folder-link", first.GetProperty("code").GetString());
                Assert.Equal(SkipReasonCodes.Reason(SkipReasonCodes.FolderLink), first.GetProperty("reason").GetString());
                Assert.Equal(@"D:\Apps\v9", first.GetProperty("target").GetString());
                Assert.False(entries[1].TryGetProperty("target", out _));
            }

            var back = ScanExportWriter.Read(path);
            Assert.Equal(2, back.SkippedEntries.Count);
            Assert.Equal(SkipReasonCodes.OnlineOnly, back.SkippedEntries[1].Code);

            foreach (var code in SkipReasonCodes.All)
                Assert.Contains(code, ScanExport.HowToUseText);
            Assert.Contains("skippedEntries", ScanExport.HowToUseText);

            var older = Path.Combine(folder, "older.json");
            File.WriteAllText(older, """{ "rootPath": "D:\\Software", "programs": [] }""");
            Assert.Empty(ScanExportWriter.Read(older).SkippedEntries);
            File.WriteAllText(older, """{ "rootPath": "D:\\Software", "skippedEntries": null, "programs": [] }""");
            Assert.Empty(ScanExportWriter.Read(older).SkippedEntries);
        }
        finally
        {
            TestSupport.DeleteFolder(folder);
        }
    }

    [Fact]
    public async Task A_resumed_scan_keeps_every_skipped_entry_exactly_once()
    {
        var root = TestSupport.CreateFolder();
        var outside = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        try
        {
            var expected = new List<string>();
            foreach (var name in new[] { "Alpha", "Beta", "Gamma" })
            {
                var folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
                File.WriteAllBytes(Path.Combine(folder, "one.exe"), Stub);
                File.WriteAllBytes(Path.Combine(folder, "two.exe"), Stub);
                var link = Path.Combine(folder, "link");
                TestSupport.CreateJunction(link, outside);
                expected.Add(link);
                var offline = Path.Combine(folder, "archived.exe");
                File.WriteAllBytes(offline, Stub);
                File.SetAttributes(offline, FileAttributes.Archive | FileAttributes.Offline);
                expected.Add(offline);
            }

            var rootLink = Path.Combine(root, "root-link");
            TestSupport.CreateJunction(rootLink, outside);
            expected.Add(rootLink);

            // Stop the first session as soon as the first file has been read. Every folder is listed by then.
            using var cancel = new CancellationTokenSource();
            ScanResult first;
            using (var checkpoint = new ScanCheckpoint(store))
            {
                first = await new SoftwareFileScanner().ScanAsync(
                    Request(root), progress: null, onRecord: _ => cancel.Cancel(), cancel.Token, checkpoint: checkpoint);
            }

            Assert.True(first.Cancelled);
            Assert.InRange(first.Programs.Count, 1, 5);
            AssertSamePaths(expected, first.SkippedEntries);

            var saved = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(saved);
            Assert.False(saved.State.Complete);
            AssertSamePaths(expected, saved.State.SkippedEntries);
            Assert.Contains("\"skippedEntries\"", File.ReadAllText(Path.Combine(store, ScanCheckpoint.StateFileName)));

            ScanResult second;
            using (var checkpoint = ScanCheckpoint.OpenAppending(saved, store))
            {
                var resume = checkpoint.ToResume();
                AssertSamePaths(expected, resume.SkippedEntries);
                second = await new SoftwareFileScanner().ScanAsync(
                    Request(root), progress: null, onRecord: null, CancellationToken.None, resume: resume, checkpoint: checkpoint);
            }

            Assert.False(second.Cancelled);
            AssertSamePaths(expected, second.SkippedEntries);
            Assert.Equal(6, first.Programs.Count + second.Programs.Count);

            var finished = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(finished);
            Assert.True(finished.State.Complete);
            AssertSamePaths(expected, finished.State.SkippedEntries);
            Assert.Equal(6, finished.Programs.Count);
            Assert.DoesNotContain(finished.Programs, program => program.FileName == "archived.exe");
        }
        finally
        {
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(outside);
            TestSupport.DeleteFolder(store);
        }
    }

    [Fact]
    public async Task A_resumed_scan_keeps_entries_from_a_finished_folder_it_does_not_walk_again()
    {
        var root = TestSupport.CreateFolder();
        var outside = TestSupport.CreateFolder();
        try
        {
            var done = Directory.CreateDirectory(Path.Combine(root, "Done")).FullName;
            var doneLink = Path.Combine(done, "link");
            TestSupport.CreateJunction(doneLink, outside);
            var open = Directory.CreateDirectory(Path.Combine(root, "Open")).FullName;
            File.WriteAllBytes(Path.Combine(open, "a.exe"), Stub);
            var openLink = Path.Combine(open, "link");
            TestSupport.CreateJunction(openLink, outside);

            var earlier = new List<SkippedEntry>
            {
                Entry(doneLink, SkipReasonCodes.FolderLink, SkippedEntry.FolderKind, outside),
                Entry(openLink, SkipReasonCodes.FolderLink, SkippedEntry.FolderKind, outside)
            };
            var result = await Scan(root, resume: new ScanResume
            {
                CompletedFolderPaths = [done],
                SkippedEntries = earlier
            });

            AssertSamePaths([doneLink, openLink], result.SkippedEntries);
            Assert.Single(result.Programs);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(outside);
        }
    }

    [Fact]
    public void A_saved_scan_from_before_this_existed_loads_with_nothing_skipped()
    {
        var store = TestSupport.CreateFolder();
        try
        {
            File.WriteAllText(
                Path.Combine(store, ScanCheckpoint.StateFileName),
                """{ "schemaVersion": 1, "rootPath": "D:\\Software", "discoveryErrors": ["D:\\Software\\x: Access is denied."] }""");
            var state = ScanCheckpoint.TryReadState(store);
            Assert.NotNull(state);
            Assert.Empty(state.SkippedEntries);
            Assert.Single(state.DiscoveryErrors);

            using var checkpoint = ScanCheckpoint.OpenAppending(new ScanCheckpointSnapshot { State = state, Programs = [] }, store);
            Assert.Empty(checkpoint.ToResume().SkippedEntries);
            var (errors, skipped) = checkpoint.LeftOutSoFar();
            Assert.Single(errors);
            Assert.Empty(skipped);
        }
        finally
        {
            TestSupport.DeleteFolder(store);
        }
    }

    private static SkippedEntry Entry(string path, string code, string kind = SkippedEntry.FileKind, string? target = null) => new()
    {
        Path = path,
        Kind = kind,
        Code = code,
        Reason = SkipReasonCodes.Reason(code),
        Target = target
    };

    private static void AssertSamePaths(IEnumerable<string> expected, IEnumerable<SkippedEntry> actual)
    {
        static string Key(string path) => Path.GetFullPath(path).ToUpperInvariant();
        Assert.Equal(expected.Select(Key).Order(), actual.Select(entry => Key(entry.Path)).Order());
    }

    private static bool SamePath(string left, string right) =>
        string.Equals(
            Path.GetFullPath(left).TrimEnd('\\'),
            Path.GetFullPath(right).TrimEnd('\\'),
            StringComparison.OrdinalIgnoreCase);

    private static ScanRequest Request(string root) => new()
    {
        RootPath = root,
        ReadSignatures = false,
        MaxDegreeOfParallelism = 1,
        Extensions = [".exe", ".msi"]
    };

    private static Task<ScanResult> Scan(string root, EntryProbe? probe = null, List<ScanProgress>? updates = null, ScanResume? resume = null) =>
        new SoftwareFileScanner(probe).ScanAsync(
            Request(root),
            updates == null ? null : new Collect(updates),
            onRecord: null,
            CancellationToken.None,
            resume: resume);

    private sealed class Collect : IProgress<ScanProgress>
    {
        private readonly List<ScanProgress> _updates;
        public Collect(List<ScanProgress> updates) => _updates = updates;

        public void Report(ScanProgress value)
        {
            lock (_updates)
                _updates.Add(value);
            // The scanner sends at most one update every 100 ms. Waiting that long here means the
            // next one is always due, so the test sees each step of a scan that takes milliseconds.
            Thread.Sleep(110);
        }
    }
}
