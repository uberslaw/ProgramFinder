using ProgramFinder.Core;

namespace ProgramFinder.Tests;

public class ResumeProgressTests
{
    private static readonly byte[] Stub = [0x4D, 0x5A, 0x00, 0x00];

    [Fact]
    public async Task Resume_shows_the_real_folder_total_and_carries_on_reading()
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        try
        {
            BuildTree(root, folders: 6);
            await StopAfterListing(root, store);

            var saved = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(saved);
            Assert.True(saved.State.CensusKnown);
            Assert.Equal(6, saved.State.TopLevelFolderCount);

            var updates = new List<ScanProgress>();
            var again = ScanCheckpoint.OpenAppending(saved, store);
            var resumed = await new SoftwareFileScanner().ScanAsync(
                Request(root),
                new Collect(updates),
                onRecord: null,
                CancellationToken.None,
                resume: again.ToResume(),
                checkpoint: again);
            again.Dispose();

            Assert.False(resumed.Cancelled);
            Assert.DoesNotContain(updates, item => item.Phase == "Checking");
            Assert.DoesNotContain(updates, item => item.ActivityLine.Contains("Checking the scan folder", StringComparison.Ordinal));
            Assert.Contains(updates, item => item.FolderCountLine == ScanStatus.FoldersFound(6));
            Assert.DoesNotContain(updates, item => item.FolderCountLine == ScanStatus.FoldersFound(0));
            var reading = updates.First(item => item.Phase == "Reading" && item.Total > 0);
            Assert.Equal(ScanStatus.FoldersFound(6), reading.FolderCountLine);
            Assert.Contains("reading version info", ScanProgressBoard.FoldersLine(reading), StringComparison.Ordinal);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(store);
        }
    }

    [Fact]
    public async Task Listing_records_folder_write_times_in_the_saved_scan()
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        try
        {
            BuildTree(root, folders: 3);
            var checkpoint = new ScanCheckpoint(store);
            var result = await new SoftwareFileScanner().ScanAsync(
                Request(root), null, null, CancellationToken.None, checkpoint: checkpoint);
            checkpoint.Dispose();

            Assert.False(result.Cancelled);
            var saved = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(saved);
            Assert.NotEmpty(saved.State.DirectoryWriteTicks);
            Assert.Contains(
                saved.State.DirectoryWriteTicks.Keys,
                path => string.Equals(Path.GetFullPath(path), Path.GetFullPath(Path.Combine(root, "Folder01")), StringComparison.OrdinalIgnoreCase));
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

    private static async Task StopAfterListing(string root, string store)
    {
        using var cancel = new CancellationTokenSource();
        var checkpoint = new ScanCheckpoint(store);
        try
        {
            var result = await new SoftwareFileScanner().ScanAsync(
                Request(root),
                progress: null,
                onRecord: _ => cancel.Cancel(),
                cancel.Token,
                checkpoint: checkpoint);
            checkpoint.Flush();
            Assert.True(result.Cancelled);
        }
        finally
        {
            checkpoint.Dispose();
        }
    }

    private static ScanRequest Request(string root) => new()
    {
        RootPath = root,
        ReadSignatures = false,
        MaxDegreeOfParallelism = 2,
        Extensions = [".exe"]
    };

    private sealed class Collect : IProgress<ScanProgress>
    {
        private readonly List<ScanProgress> _updates;
        public Collect(List<ScanProgress> updates) => _updates = updates;

        public void Report(ScanProgress value)
        {
            lock (_updates)
                _updates.Add(value);
        }
    }
}
