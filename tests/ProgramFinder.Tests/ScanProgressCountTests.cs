using System.Security.AccessControl;
using System.Security.Principal;
using ProgramFinder.Core;

namespace ProgramFinder.Tests;

public class ScanProgressCountTests
{
    private static readonly byte[] Stub = [0x4D, 0x5A, 0x00, 0x00];

    [Fact]
    public async Task Every_top_level_folder_is_finished_at_the_end_and_root_files_are_not_a_folder()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var alpha = Directory.CreateDirectory(Path.Combine(root, "Alpha", "nested")).FullName;
            File.WriteAllBytes(Path.Combine(alpha, "a.exe"), Stub);
            var beta = Directory.CreateDirectory(Path.Combine(root, "Beta")).FullName;
            File.WriteAllBytes(Path.Combine(beta, "b.exe"), Stub);
            // Nothing to read in here. It still has to count as finished.
            Directory.CreateDirectory(Path.Combine(root, "Empty", "also empty"));
            File.WriteAllBytes(Path.Combine(root, "in-root.exe"), Stub);

            var updates = new List<ScanProgress>();
            var result = await Scan(root, updates);

            Assert.Equal(3, result.TopLevelFolderCount);
            Assert.Equal(3, result.TopLevelFoldersFinished);
            Assert.Equal(3, result.Programs.Count);

            var last = updates[^1];
            Assert.Equal("Finished", last.Phase);
            Assert.Equal(3, last.TopLevelFoldersFinished);
            Assert.Equal(3, last.TopLevelFoldersListed);
            Assert.Equal("", last.CurrentFolderPath);
            Assert.Equal(0, last.UnreadableCount);
            AssertCountsAreSound(updates);

            // The first thing read is the file in the root, before any folder is finished.
            var rootRead = updates.First(item => item.Phase == "Reading");
            Assert.True(rootRead.CurrentFolderIsRoot);
            Assert.Equal(Path.GetFullPath(root), Path.GetFullPath(rootRead.CurrentFolderPath));
            Assert.InRange(rootRead.TopLevelFoldersFinished, 0, 1);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task A_root_with_only_files_reports_no_folders_and_still_reports_the_folder_being_read()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            File.WriteAllBytes(Path.Combine(root, "one.exe"), Stub);
            File.WriteAllBytes(Path.Combine(root, "two.exe"), Stub);

            var updates = new List<ScanProgress>();
            var result = await Scan(root, updates);

            Assert.Equal(2, result.Programs.Count);
            Assert.Equal(0, result.TopLevelFolderCount);
            Assert.Equal(0, result.TopLevelFoldersFinished);
            AssertCountsAreSound(updates);
            Assert.All(updates, item => Assert.DoesNotContain("0 of 0", ScanProgressBoard.FoldersLine(item)));
            var reading = updates.First(item => item.Phase == "Reading");
            Assert.Equal(Path.GetFullPath(root), Path.GetFullPath(reading.CurrentFolderPath));
            Assert.StartsWith("Step 2 of 2: reading version info (", ScanProgressBoard.FoldersLine(reading));
            Assert.Equal(1, updates[^1].Fraction);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task An_empty_root_finishes_without_any_folder_counts()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var updates = new List<ScanProgress>();
            var result = await Scan(root, updates);

            Assert.Empty(result.Programs);
            Assert.Equal(0, result.TopLevelFolderCount);
            Assert.Equal(0, result.TopLevelFoldersFinished);
            Assert.Equal("Finished", updates[^1].Phase);
            Assert.Equal("", ScanProgressBoard.FoldersLine(updates[^1]));
            AssertCountsAreSound(updates);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task Folders_with_nothing_to_read_are_all_finished_when_no_files_are_found()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Docs"));
            Directory.CreateDirectory(Path.Combine(root, "Notes"));
            File.WriteAllText(Path.Combine(root, "Docs", "readme.txt"), "not a program");

            var updates = new List<ScanProgress>();
            var result = await Scan(root, updates);

            Assert.Empty(result.Programs);
            Assert.Equal(2, result.TopLevelFolderCount);
            Assert.Equal(2, result.TopLevelFoldersFinished);
            Assert.Equal(2, updates[^1].TopLevelFoldersFinished);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task Resume_starts_from_the_folders_finished_earlier_instead_of_zero()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var alpha = Directory.CreateDirectory(Path.Combine(root, "Alpha")).FullName;
            File.WriteAllBytes(Path.Combine(alpha, "a.exe"), Stub);
            var beta = Directory.CreateDirectory(Path.Combine(root, "Beta")).FullName;
            File.WriteAllBytes(Path.Combine(beta, "b.exe"), Stub);
            var gamma = Directory.CreateDirectory(Path.Combine(root, "Gamma")).FullName;
            File.WriteAllBytes(Path.Combine(gamma, "c.exe"), Stub);

            var updates = new List<ScanProgress>();
            var result = await Scan(root, updates, new ScanResume
            {
                // Gone is finished in the saved scan but no longer exists, so it must not be counted.
                CompletedFolderPaths = [alpha, beta, Path.Combine(root, "Gone")],
                ReadFilePaths = [Path.Combine(alpha, "a.exe"), Path.Combine(beta, "b.exe")],
                DiscoveredFolders =
                [
                    new ScanResumeFolder { Path = alpha, Name = "Alpha", IsTopLevel = true, Files = [Path.Combine(alpha, "a.exe")] },
                    new ScanResumeFolder { Path = beta, Name = "Beta", IsTopLevel = true, Files = [Path.Combine(beta, "b.exe")] }
                ],
                CensusKnown = true,
                TopLevelFolderCount = 4
            });

            Assert.Single(result.Programs);
            Assert.Equal(3, result.TopLevelFolderCount);
            Assert.Equal(3, result.TopLevelFoldersFinished);

            var counted = updates.Where(item => item.Phase is "Enumerating" or "Reading").ToList();
            Assert.NotEmpty(counted);
            Assert.All(counted, item => Assert.InRange(item.TopLevelFoldersFinished, 2, 3));
            Assert.All(counted, item => Assert.InRange(item.TopLevelFoldersListed, 2, 3));
            Assert.All(counted, item => Assert.True(item.Fraction >= 0.33, $"The bar went back to {item.Fraction}."));
            AssertCountsAreSound(updates);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task Checkpoint_resume_restores_finished_folders_after_a_cancelled_scan()
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        try
        {
            foreach (var name in new[] { "Alpha", "Beta", "Gamma" })
            {
                var folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
                File.WriteAllBytes(Path.Combine(folder, name + ".exe"), Stub);
            }

            var scanner = new SoftwareFileScanner();
            var request = Request(root);
            using var stop = new CancellationTokenSource();
            var checkpoint = new ScanCheckpoint(store);
            var first = await scanner.ScanAsync(request, progress: null, onRecord: _ => stop.Cancel(), stop.Token, checkpoint: checkpoint);
            checkpoint.Dispose();

            Assert.True(first.Cancelled);
            Assert.Equal(3, first.TopLevelFolderCount);
            Assert.InRange(first.TopLevelFoldersFinished, 0, 2);

            var loaded = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(loaded);
            Assert.False(loaded.State.Complete);
            Assert.Equal(first.TopLevelFoldersFinished, ScanProgressBoard.FinishedInSavedScan(loaded.State));

            var updates = new List<ScanProgress>();
            var again = ScanCheckpoint.OpenAppending(loaded, store);
            var second = await scanner.ScanAsync(
                request,
                new Collect(updates),
                onRecord: null,
                CancellationToken.None,
                resume: again.ToResume(),
                checkpoint: again);
            again.Dispose();

            Assert.False(second.Cancelled);
            Assert.Equal(3, second.TopLevelFoldersFinished);
            Assert.All(
                updates.Where(item => item.Phase is "Enumerating" or "Reading"),
                item => Assert.True(item.TopLevelFoldersFinished >= first.TopLevelFoldersFinished));
            Assert.Equal(3, first.Programs.Count + second.Programs.Count);
            AssertCountsAreSound(updates);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(store);
        }
    }

    [Fact]
    public async Task An_unreadable_top_level_folder_counts_as_finished_and_as_unreadable()
    {
        var root = TestSupport.CreateFolder();
        var locked = new DirectoryInfo(Path.Combine(root, "Locked"));
        FileSystemAccessRule? deny = null;
        try
        {
            var open = Directory.CreateDirectory(Path.Combine(root, "Open")).FullName;
            File.WriteAllBytes(Path.Combine(open, "a.exe"), Stub);
            locked.Create();
            File.WriteAllBytes(Path.Combine(locked.FullName, "hidden.exe"), Stub);

            deny = new FileSystemAccessRule(
                WindowsIdentity.GetCurrent().User!,
                FileSystemRights.ListDirectory,
                AccessControlType.Deny);
            var security = locked.GetAccessControl();
            security.AddAccessRule(deny);
            locked.SetAccessControl(security);

            var updates = new List<ScanProgress>();
            var result = await Scan(root, updates);

            var error = Assert.Single(result.DiscoveryErrors);
            Assert.StartsWith(locked.FullName, error, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(2, result.TopLevelFolderCount);
            Assert.Equal(2, result.TopLevelFoldersFinished);
            Assert.Single(result.Programs);

            // The running count ends on the same number the banner and last-scan.log use.
            Assert.Equal(result.DiscoveryErrors.Count, updates[^1].UnreadableCount);
            Assert.Equal("1 folder could not be read", ScanProgressBoard.UnreadableLine(updates[^1].UnreadableCount, running: false));
            AssertCountsAreSound(updates);

            // Scanning the same folders again from a saved scan must not report the same folder twice.
            var repeat = await Scan(root, [], new ScanResume { DiscoveryErrors = result.DiscoveryErrors.ToList() });
            Assert.Single(repeat.DiscoveryErrors);
        }
        finally
        {
            if (deny != null && locked.Exists)
            {
                var security = locked.GetAccessControl();
                security.RemoveAccessRule(deny);
                locked.SetAccessControl(security);
            }

            TestSupport.DeleteFolder(root);
        }
    }

    private static void AssertCountsAreSound(List<ScanProgress> updates)
    {
        var finished = 0;
        var unreadable = 0;
        foreach (var item in updates)
        {
            Assert.True(item.TopLevelFoldersFinished >= finished, "Finished folders went down.");
            Assert.True(item.UnreadableCount >= unreadable, "Unreadable folders went down.");
            finished = item.TopLevelFoldersFinished;
            unreadable = item.UnreadableCount;
            if (item.Phase is "Listing" or "Checking")
                continue;
            Assert.InRange(item.TopLevelFoldersFinished, 0, item.TopLevelFolderCount);
            Assert.InRange(item.TopLevelFoldersListed, item.TopLevelFoldersFinished, item.TopLevelFolderCount);
            Assert.False(double.IsNaN(item.Fraction));
            Assert.InRange(item.Fraction, 0, 1);
        }
    }

    private static ScanRequest Request(string root) => new()
    {
        RootPath = root,
        ReadSignatures = false,
        MaxDegreeOfParallelism = 2,
        Extensions = [".exe"]
    };

    private static Task<ScanResult> Scan(string root, List<ScanProgress> updates, ScanResume? resume = null) =>
        new SoftwareFileScanner().ScanAsync(
            Request(root),
            new Collect(updates),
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
            // next one is always due, so the tests see every step of a scan that takes milliseconds.
            Thread.Sleep(110);
        }
    }
}
