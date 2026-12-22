using ProgramFinder.Core;

namespace ProgramFinder.Tests;

public class ParallelListingTests
{
    private static readonly byte[] Stub = [0x4D, 0x5A, 0x00, 0x00];

    [Fact]
    public async Task A_stop_while_several_folders_are_listing_resumes_to_the_same_files()
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        var previous = ScanCheckpoint.ListingSaveInterval;
        ScanCheckpoint.ListingSaveInterval = TimeSpan.Zero;
        try
        {
            BuildWideTree(root, tops: 16, inners: 4);
            var full = await Scan(root);
            using var cancel = new CancellationTokenSource();
            var listed = 0;
            var checkpoint = new ScanCheckpoint(store);
            var scanner = new SoftwareFileScanner
            {
                OnDirectoryListed = _ =>
                {
                    if (Interlocked.Increment(ref listed) == 45)
                        cancel.Cancel();
                }
            };
            var stopped = await scanner.ScanAsync(Request(root), null, null, cancel.Token, checkpoint: checkpoint);
            checkpoint.Flush();
            checkpoint.Dispose();

            Assert.True(stopped.Cancelled);
            var saved = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(saved);
            var finishedListed = saved.State.Folders
                .Where(folder => folder.IsTopLevel && folder.EnumerationComplete)
                .Select(folder => Path.GetFullPath(folder.Path))
                .ToList();
            Assert.NotEmpty(finishedListed);
            var again = ScanCheckpoint.OpenAppending(saved, store);
            var resumeListed = new List<string>();
            var resumed = await new SoftwareFileScanner
            {
                OnDirectoryListed = path =>
                {
                    lock (resumeListed)
                        resumeListed.Add(Path.GetFullPath(path));
                }
            }.ScanAsync(Request(root), null, null, CancellationToken.None, resume: again.ToResume(), checkpoint: again);
            again.Dispose();

            Assert.False(resumed.Cancelled);
            Assert.Equal(Paths(full.Programs), Paths(resumed.Programs));
            Assert.Equal(full.Programs.Count, resumed.Programs.Select(record => record.FullPath).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            var loaded = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(loaded);
            Assert.Equal(Paths(full.Programs), Paths(loaded.Programs));

            foreach (var complete in finishedListed)
            {
                Assert.DoesNotContain(resumeListed, path =>
                    string.Equals(path, complete, StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith(complete.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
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
    public async Task A_file_added_under_a_folder_listed_in_full_is_not_picked_up_on_resume()
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        var previous = ScanCheckpoint.ListingSaveInterval;
        ScanCheckpoint.ListingSaveInterval = TimeSpan.Zero;
        try
        {
            BuildWideTree(root, tops: 16, inners: 4);
            using var cancel = new CancellationTokenSource();
            var listed = 0;
            var checkpoint = new ScanCheckpoint(store);
            await new SoftwareFileScanner
            {
                OnDirectoryListed = _ =>
                {
                    if (Interlocked.Increment(ref listed) == 45)
                        cancel.Cancel();
                }
            }.ScanAsync(Request(root), null, null, cancel.Token, checkpoint: checkpoint);
            checkpoint.Flush();
            checkpoint.Dispose();

            var saved = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(saved);
            var complete = saved.State.Folders.FirstOrDefault(folder => folder.IsTopLevel && folder.EnumerationComplete);
            Assert.NotNull(complete);
            File.WriteAllBytes(Path.Combine(complete.Path, "added.exe"), Stub);

            var again = ScanCheckpoint.OpenAppending(saved, store);
            var resumed = await new SoftwareFileScanner().ScanAsync(
                Request(root), null, null, CancellationToken.None, resume: again.ToResume(), checkpoint: again);
            again.Dispose();

            Assert.False(resumed.Cancelled);
            Assert.DoesNotContain(resumed.Programs, record => record.FileName == "added.exe");
            var loaded = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(loaded);
            Assert.DoesNotContain(loaded.Programs, record => record.FileName == "added.exe");
        }
        finally
        {
            ScanCheckpoint.ListingSaveInterval = previous;
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(store);
        }
    }

    private static void BuildWideTree(string root, int tops, int inners)
    {
        for (var t = 1; t <= tops; t++)
        {
            var top = Path.Combine(root, $"Top{t:00}");
            Directory.CreateDirectory(top);
            File.WriteAllBytes(Path.Combine(top, $"a{t:00}.exe"), Stub);
            for (var i = 1; i <= inners; i++)
            {
                var inner = Path.Combine(top, $"Inner{i:00}");
                Directory.CreateDirectory(inner);
                File.WriteAllBytes(Path.Combine(inner, $"b{t:00}{i:00}.exe"), Stub);
            }
        }
    }

    private static Task<ScanResult> Scan(string root) =>
        new SoftwareFileScanner().ScanAsync(Request(root), null, null, CancellationToken.None);

    private static ScanRequest Request(string root) => new()
    {
        RootPath = root,
        ReadSignatures = false,
        MaxDegreeOfParallelism = 2,
        ListingDegreeOfParallelism = 8,
        Extensions = [".exe"]
    };

    private static List<string> Paths(IEnumerable<ProgramRecord> records) =>
        records.Select(record => record.FullPath).Order(StringComparer.OrdinalIgnoreCase).ToList();
}
