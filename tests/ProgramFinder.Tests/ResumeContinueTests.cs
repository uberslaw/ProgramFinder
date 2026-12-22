using ProgramFinder.Core;

namespace ProgramFinder.Tests;

public class ResumeContinueTests
{
    private static readonly byte[] Stub = [0x4D, 0x5A, 0x00, 0x00];

    [Theory]
    [InlineData("list")]
    [InlineData("read")]
    public async Task Resume_does_not_list_a_folder_that_was_already_listed_in_full(string step)
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        var previous = ScanCheckpoint.ListingSaveInterval;
        ScanCheckpoint.ListingSaveInterval = TimeSpan.Zero;
        try
        {
            BuildTree(root, folders: 5);
            await Stop(root, store, step);
            var saved = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(saved);
            var finishedListed = saved.State.Folders
                .Where(folder => folder.IsTopLevel && folder.EnumerationComplete)
                .Select(folder => Path.GetFullPath(folder.Path))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            Assert.NotEmpty(finishedListed);

            var listed = new List<string>();
            var again = ScanCheckpoint.OpenAppending(saved, store);
            var scanner = new SoftwareFileScanner { OnDirectoryListed = path => listed.Add(Path.GetFullPath(path)) };
            var resumed = await scanner.ScanAsync(
                Request(root), null, null, CancellationToken.None, resume: again.ToResume(), checkpoint: again);
            again.Dispose();

            Assert.False(resumed.Cancelled);
            foreach (var folder in finishedListed)
            {
                Assert.DoesNotContain(listed, path =>
                    string.Equals(path, folder, StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            }

            if (step == "read")
            {
                Assert.DoesNotContain(listed, path => string.Equals(path, Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase));
                Assert.Empty(listed);
            }
        }
        finally
        {
            ScanCheckpoint.ListingSaveInterval = previous;
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(store);
        }
    }

    [Fact]
    public async Task Resume_continues_listing_from_the_unfinished_folder()
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        var previous = ScanCheckpoint.ListingSaveInterval;
        ScanCheckpoint.ListingSaveInterval = TimeSpan.Zero;
        try
        {
            BuildTree(root, folders: 4);
            await Stop(root, store, "list");
            var saved = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(saved);
            var resume = ScanCheckpoint.OpenAppending(saved, store);
            var partial = resume.ToResume().PartialListing;
            resume.Dispose();
            Assert.True(saved.State.CensusKnown);
            Assert.True(SavedScanText.StoppedInStepOne(saved.State) || partial != null || saved.State.Folders.Count(folder => folder.IsTopLevel) < 4);

            var listed = new List<string>();
            var updates = new List<ScanProgress>();
            var again = ScanCheckpoint.OpenAppending(saved, store);
            var scanner = new SoftwareFileScanner { OnDirectoryListed = path => listed.Add(path) };
            var resumed = await scanner.ScanAsync(
                Request(root),
                new Collect(updates),
                null,
                CancellationToken.None,
                resume: again.ToResume(),
                checkpoint: again);
            again.Dispose();

            Assert.False(resumed.Cancelled);
            Assert.DoesNotContain(updates, item => item.ActivityLine.Contains("Checking the scan folder", StringComparison.Ordinal));
            Assert.Contains(updates, item => item.FolderCountLine == ScanStatus.FoldersFound(4));
            if (partial != null)
            {
                var unfinished = Path.GetFullPath(partial.TopLevelPath);
                Assert.Contains(listed, path =>
                    string.Equals(Path.GetFullPath(path), unfinished, StringComparison.OrdinalIgnoreCase)
                    || Path.GetFullPath(path).StartsWith(unfinished.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            }

            var loaded = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(loaded);
            Assert.Equal(8, loaded.Programs.Count);
        }
        finally
        {
            ScanCheckpoint.ListingSaveInterval = previous;
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(store);
        }
    }

    [Fact]
    public async Task An_unchanged_tree_resumes_to_the_same_records_as_an_uninterrupted_scan()
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        var previous = ScanCheckpoint.ListingSaveInterval;
        ScanCheckpoint.ListingSaveInterval = TimeSpan.Zero;
        try
        {
            BuildTree(root, folders: 4);
            var full = await new SoftwareFileScanner().ScanAsync(Request(root), null, null, CancellationToken.None);
            await Stop(root, store, "read");
            var saved = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(saved);
            var again = ScanCheckpoint.OpenAppending(saved, store);
            var resumed = await new SoftwareFileScanner().ScanAsync(
                Request(root), null, null, CancellationToken.None, resume: again.ToResume(), checkpoint: again);
            again.Dispose();

            Assert.False(resumed.Cancelled);
            var loaded = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(loaded);
            Assert.Equal(Paths(full.Programs), Paths(loaded.Programs));
            Assert.Equal(full.ExeCount, resumed.ExeCount);
            Assert.Equal(full.SubfolderCount, resumed.SubfolderCount);
        }
        finally
        {
            ScanCheckpoint.ListingSaveInterval = previous;
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(store);
        }
    }

    [Fact]
    public async Task A_file_added_to_a_finished_folder_while_stopped_is_not_picked_up()
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        try
        {
            BuildTree(root, folders: 3);
            await Stop(root, store, "read");
            var saved = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(saved);
            var finished = saved.State.Folders.First(folder => folder.IsTopLevel && folder.EnumerationComplete).Path;
            File.WriteAllBytes(Path.Combine(finished, "later.exe"), Stub);

            var again = ScanCheckpoint.OpenAppending(saved, store);
            var resumed = await new SoftwareFileScanner().ScanAsync(
                Request(root), null, null, CancellationToken.None, resume: again.ToResume(), checkpoint: again);
            again.Dispose();

            Assert.False(resumed.Cancelled);
            var loaded = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(loaded);
            Assert.DoesNotContain(loaded.Programs, record => record.FileName == "later.exe");
            Assert.Equal(6, loaded.Programs.Count);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(store);
        }
    }

    private static void BuildTree(string root, int folders)
    {
        for (var i = 1; i <= folders; i++)
        {
            var top = Path.Combine(root, $"Folder{i:00}");
            Directory.CreateDirectory(Path.Combine(top, "Inner"));
            File.WriteAllBytes(Path.Combine(top, $"app{i:00}.exe"), Stub);
            File.WriteAllBytes(Path.Combine(top, "Inner", $"tool{i:00}.exe"), Stub);
        }
    }

    private static async Task Stop(string root, string store, string step)
    {
        using var cancel = new CancellationTokenSource();
        var checkpoint = new ScanCheckpoint(store);
        if (step == "list")
        {
            var probe = new StopProbe(10) { OnLimit = cancel.Cancel };
            await new SoftwareFileScanner(probe).ScanAsync(Request(root), null, null, cancel.Token, checkpoint: checkpoint);
        }
        else
        {
            var seen = 0;
            await new SoftwareFileScanner().ScanAsync(
                Request(root),
                null,
                _ =>
                {
                    if (Interlocked.Increment(ref seen) == 2)
                        cancel.Cancel();
                },
                cancel.Token,
                checkpoint: checkpoint);
        }

        checkpoint.Flush();
        checkpoint.Dispose();
    }

    private static ScanRequest Request(string root) => new()
    {
        RootPath = root,
        ReadSignatures = false,
        MaxDegreeOfParallelism = 2,
        ListingDegreeOfParallelism = 1,
        Extensions = [".exe"]
    };

    private static List<string> Paths(IEnumerable<ProgramRecord> records) =>
        records.Select(record => record.FullPath).Order(StringComparer.OrdinalIgnoreCase).ToList();

    private sealed class Collect : IProgress<ScanProgress>
    {
        private readonly List<ScanProgress> _updates;
        public Collect(List<ScanProgress> updates) => _updates = updates;
        public void Report(ScanProgress value) => _updates.Add(value);
    }

    private sealed class StopProbe : EntryProbe
    {
        private readonly int _stopAfter;
        private int _calls;
        public StopProbe(int stopAfter) => _stopAfter = stopAfter;
        public Action? OnLimit { get; set; }
        public override FileAttributes Attributes(string path)
        {
            if (Interlocked.Increment(ref _calls) == _stopAfter)
                OnLimit?.Invoke();
            return base.Attributes(path);
        }
    }
}
