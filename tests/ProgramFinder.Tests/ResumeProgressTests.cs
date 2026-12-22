using System.Text.Json;
using ProgramFinder.Core;

namespace ProgramFinder.Tests;

public class ResumeProgressTests
{
    private static readonly byte[] Stub = [0x4D, 0x5A, 0x00, 0x00];

    [Fact]
    public async Task Resume_shows_the_real_folder_total_and_a_moving_check_count()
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
            var checking = updates.Where(item => item.Phase == "Checking").ToList();
            Assert.NotEmpty(checking);
            Assert.All(checking, item => Assert.Equal(ScanStatus.FoldersFound(6), item.FolderCountLine));
            Assert.DoesNotContain(checking, item => item.FolderCountLine == ScanStatus.FoldersFound(0));
            Assert.Contains(checking, item => item.TopLevelFoldersChecked > 0);
            Assert.True(
                checking.Select(item => item.TopLevelFoldersChecked).Distinct().Count() > 1,
                "The checking count did not move.");
            Assert.All(checking, item =>
            {
                var line = ScanProgressBoard.FoldersLine(item);
                Assert.StartsWith("Checking ", line);
                Assert.Contains("top level folder", line);
                Assert.Equal(
                    ScanProgressBoard.EstimateAfterCheckText,
                    new ScanProgressBoard().Update(item, TimeSpan.FromSeconds(5), paused: false).Remaining);
            });
            Assert.Contains(checking, item => !string.IsNullOrWhiteSpace(item.CurrentFolderPath));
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

    [Fact]
    public async Task Resume_records_folder_times_that_an_older_saved_scan_did_not_hold()
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        try
        {
            BuildTree(root, folders: 4);
            await StopAfterListing(root, store);
            DropDirectoryList(store);

            var saved = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(saved);
            Assert.Empty(saved.State.DirectoryWriteTicks);

            var scanRoot = AsNetwork(root);
            var again = ScanCheckpoint.OpenAppending(saved, store);
            var resumed = await new SoftwareFileScanner().ScanAsync(
                Request(scanRoot), null, null, CancellationToken.None, resume: again.ToResume(), checkpoint: again);
            again.Dispose();

            Assert.False(resumed.Cancelled);
            var loaded = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(loaded);
            Assert.NotEmpty(loaded.State.DirectoryWriteTicks);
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

    private static void DropDirectoryList(string store)
    {
        var path = Path.Combine(store, ScanCheckpoint.StateFileName);
        var json = File.ReadAllText(path);
        using var document = JsonDocument.Parse(json);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.NameEquals("directoryWriteTicks"))
                    continue;
                property.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        File.WriteAllBytes(path, stream.ToArray());
    }

    private static string AsNetwork(string local)
    {
        var full = Path.GetFullPath(local);
        Assert.True(full.Length >= 3 && full[1] == ':', full);
        var unc = @"\\localhost\" + full[0] + "$" + full[2..];
        Assert.True(Directory.Exists(unc), "The test folder was not reachable as " + unc);
        return unc;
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
            Thread.Sleep(110);
        }
    }
}
