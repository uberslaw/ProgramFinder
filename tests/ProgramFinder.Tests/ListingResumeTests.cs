using System.Diagnostics;
using ProgramFinder.Core;

namespace ProgramFinder.Tests;

public class ListingResumeTests
{
    [Theory]
    [InlineData(8)]
    [InlineData(25)]
    [InlineData(60)]
    [InlineData(120)]
    public async Task A_stop_inside_one_top_level_folder_resumes_without_listing_twice(int stopAfter)
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        var previous = ScanCheckpoint.ListingSaveInterval;
        ScanCheckpoint.ListingSaveInterval = TimeSpan.Zero;
        try
        {
            BuildWideFolder(root, folders: 40, filesEach: 2);
            var full = await Scan(root, store: null, probe: null, stopAfter: 0);
            var probe = new CountingProbe(stopAfter);
            using var cancel = new CancellationTokenSource();
            probe.OnLimit = cancel.Cancel;
            var checkpoint = new ScanCheckpoint(store);
            var stopped = await new SoftwareFileScanner(probe).ScanAsync(
                Request(root),
                progress: null,
                onRecord: null,
                cancel.Token,
                checkpoint: checkpoint);
            checkpoint.Flush();
            checkpoint.Dispose();

            Assert.True(stopped.Cancelled);
            var saved = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(saved);
            Assert.True(SavedScanText.StoppedInStepOne(saved.State) || saved.State.SubfolderCount > 0);

            var reads = new List<string>();
            var again = ScanCheckpoint.OpenAppending(saved, store);
            var resumeProbe = new CountingProbe(int.MaxValue);
            var resumed = await new SoftwareFileScanner(resumeProbe).ScanAsync(
                Request(root),
                progress: null,
                onRecord: record => reads.Add(record.FullPath),
                CancellationToken.None,
                resume: again.ToResume(),
                checkpoint: again);
            again.Dispose();

            Assert.False(resumed.Cancelled);
            var loaded = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(loaded);
            Assert.Equal(Paths(full.Programs), Paths(loaded.Programs));
            Assert.Equal(full.SubfolderCount, resumed.SubfolderCount);
            Assert.Equal(full.ExeCount, resumed.ExeCount);
            Assert.Equal(full.SubfolderCount, loaded.State.SubfolderCount);
            Assert.Equal(Paths(full.Programs).Count, Paths(loaded.Programs).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            var listedBefore = ScanListingJournalListed(store);
            Assert.True(listedBefore.Count >= 1);
        }
        finally
        {
            ScanCheckpoint.ListingSaveInterval = previous;
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(store);
        }
    }

    [Fact]
    public async Task A_torn_listing_line_loses_at_most_the_entry_being_written()
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        var previous = ScanCheckpoint.ListingSaveInterval;
        ScanCheckpoint.ListingSaveInterval = TimeSpan.Zero;
        try
        {
            BuildWideFolder(root, folders: 12, filesEach: 1);
            var full = await Scan(root, store: null, probe: null, stopAfter: 0);
            var checkpoint = new ScanCheckpoint(store);
            using var cancel = new CancellationTokenSource();
            var probe = new CountingProbe(20) { OnLimit = cancel.Cancel };
            await new SoftwareFileScanner(probe).ScanAsync(Request(root), null, null, cancel.Token, checkpoint: checkpoint);
            checkpoint.Flush();
            checkpoint.Dispose();

            var listing = Path.Combine(store, ScanCheckpoint.ListingFileName);
            var bytes = File.ReadAllBytes(listing);
            Assert.True(bytes.Length > 20);
            File.WriteAllBytes(listing, bytes[..^12]);

            var saved = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(saved);
            var again = ScanCheckpoint.OpenAppending(saved, store);
            var resumed = await new SoftwareFileScanner().ScanAsync(
                Request(root), null, null, CancellationToken.None, resume: again.ToResume(), checkpoint: again);
            again.Dispose();
            var loaded = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(loaded);
            Assert.Equal(Paths(full.Programs), Paths(loaded.Programs));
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
    public async Task Closing_saves_and_returns_within_the_close_budget()
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        try
        {
            BuildWideFolder(root, folders: 30, filesEach: 1);
            using var cancel = new CancellationTokenSource();
            var checkpoint = new ScanCheckpoint(store);
            var started = new TaskCompletionSource();
            var scan = new SoftwareFileScanner().ScanAsync(
                Request(root),
                new InlineProgress(_ => started.TrySetResult()),
                null,
                cancel.Token,
                checkpoint: checkpoint);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var statePath = Path.Combine(store, ScanCheckpoint.StateFileName);
            var until = DateTime.UtcNow.AddSeconds(10);
            while (!File.Exists(statePath) && DateTime.UtcNow < until)
                Thread.Sleep(20);
            Assert.True(File.Exists(statePath));
            var watch = Stopwatch.StartNew();
            cancel.Cancel();
            Assert.False(ScanClose.AsksBeforeClosing(scanning: true));
            Assert.True(ScanClose.WaitForScan(scan, ScanClose.WaitMilliseconds));
            checkpoint.Flush();
            checkpoint.Dispose();
            watch.Stop();
            Assert.True(watch.ElapsedMilliseconds < ScanClose.WaitMilliseconds, $"Close path took {watch.ElapsedMilliseconds} ms.");
            Console.WriteLine("Close path ms: " + watch.ElapsedMilliseconds);
            var saved = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(saved);
            Assert.False(saved.State.Complete);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(store);
        }
    }

    [Fact]
    public async Task A_folder_removed_between_stop_and_resume_does_not_leave_ghost_files()
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        var previous = ScanCheckpoint.ListingSaveInterval;
        ScanCheckpoint.ListingSaveInterval = TimeSpan.Zero;
        try
        {
            BuildWideFolder(root, folders: 16, filesEach: 1);
            using var cancel = new CancellationTokenSource();
            var probe = new CountingProbe(18) { OnLimit = cancel.Cancel };
            var checkpoint = new ScanCheckpoint(store);
            await new SoftwareFileScanner(probe).ScanAsync(Request(root), null, null, cancel.Token, checkpoint: checkpoint);
            checkpoint.Flush();
            checkpoint.Dispose();

            var gone = Path.Combine(root, "Wide", "F00");
            Directory.Delete(gone, recursive: true);
            Directory.CreateDirectory(Path.Combine(root, "AddedTop"));
            File.WriteAllBytes(Path.Combine(root, "AddedTop", "new.exe"), [0x4D, 0x5A, 0x00, 0x00]);

            var saved = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(saved);
            var again = ScanCheckpoint.OpenAppending(saved, store);
            var resumed = await new SoftwareFileScanner().ScanAsync(
                Request(root), null, null, CancellationToken.None, resume: again.ToResume(), checkpoint: again);
            again.Dispose();
            Assert.False(resumed.Cancelled);
            var loaded = ScanCheckpoint.TryLoad(store)!;
            Assert.DoesNotContain(loaded.Programs, record => record.FullPath.Contains(@"\F00\", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(loaded.Programs, record => record.FileName == "new.exe");
        }
        finally
        {
            ScanCheckpoint.ListingSaveInterval = previous;
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(store);
        }
    }

    private static void BuildWideFolder(string root, int folders, int filesEach)
    {
        var wide = Path.Combine(root, "Wide");
        Directory.CreateDirectory(wide);
        for (var i = 0; i < folders; i++)
        {
            var folder = Path.Combine(wide, "F" + i.ToString("00"));
            Directory.CreateDirectory(folder);
            for (var n = 0; n < filesEach; n++)
                File.WriteAllBytes(Path.Combine(folder, $"p{n}.exe"), [0x4D, 0x5A, 0x00, 0x00]);
        }
    }

    private static ScanRequest Request(string root) => new()
    {
        RootPath = root,
        ReadSignatures = false,
        MaxDegreeOfParallelism = 2,
        Extensions = [".exe"]
    };

    private static Task<ScanResult> Scan(string root, string? store, EntryProbe? probe, int stopAfter) =>
        new SoftwareFileScanner(probe).ScanAsync(Request(root), null, null, CancellationToken.None, checkpoint: store == null ? null : new ScanCheckpoint(store));

    private static List<string> ScanListingJournalListed(string store)
    {
        var path = Path.Combine(store, ScanCheckpoint.ListingFileName);
        if (!File.Exists(path))
            return [];
        return File.ReadAllLines(path).Where(line => line.Contains("\"kind\":\"listed\"", StringComparison.Ordinal)).ToList();
    }

    private static List<string> Paths(IEnumerable<ProgramRecord> records) =>
        records.Select(record => record.FullPath).Order(StringComparer.OrdinalIgnoreCase).ToList();

    private sealed class CountingProbe : EntryProbe
    {
        private readonly int _stopAfter;
        private int _calls;

        public CountingProbe(int stopAfter) => _stopAfter = stopAfter;

        public Action? OnLimit { get; set; }

        public int FolderLists => _calls;

        public override FileAttributes Attributes(string path)
        {
            var count = Interlocked.Increment(ref _calls);
            if (count == _stopAfter)
                OnLimit?.Invoke();
            return base.Attributes(path);
        }
    }
}
