using ProgramFinder.Core;

namespace ProgramFinder.Tests;

public class ChangedFolderTests
{
    public static TheoryData<string, string> Cases => new()
    {
        { "list", "folder-added" },
        { "list", "folder-renamed" },
        { "list", "file-added" },
        { "list", "file-removed" },
        { "list", "folder-unreadable" },
        { "read", "folder-added" },
        { "read", "folder-renamed" },
        { "read", "file-added" },
        { "read", "file-removed" },
        { "read", "folder-unreadable" }
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_change_between_the_stop_and_the_resume_is_not_picked_up(string step, string change)
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        var previous = ScanCheckpoint.ListingSaveInterval;
        ScanCheckpoint.ListingSaveInterval = TimeSpan.Zero;
        var locked = "";
        try
        {
            BuildTree(root);
            var uninterrupted = await Scan(root);
            await Stop(root, store, step);
            locked = Apply(root, change);
            Unlock(locked);

            var saved = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(saved);
            var before = Relative(root, saved.Programs);
            var again = ScanCheckpoint.OpenAppending(saved, store);
            var resumed = await new SoftwareFileScanner().ScanAsync(
                Request(root), null, null, CancellationToken.None, resume: again.ToResume(), checkpoint: again);
            again.Dispose();

            Assert.False(resumed.Cancelled);
            var loaded = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(loaded);
            var after = Relative(root, loaded.Programs.Where(record => string.IsNullOrWhiteSpace(record.ReadError)));
            foreach (var path in before)
                Assert.Contains(path, after);
            Assert.DoesNotContain(after, path => path.Contains("added.exe", StringComparison.OrdinalIgnoreCase)
                || path.Contains("added-partial.exe", StringComparison.OrdinalIgnoreCase)
                || path.Contains(@"\Added\", StringComparison.OrdinalIgnoreCase)
                || path.Contains("RenamedInner", StringComparison.OrdinalIgnoreCase));
            if (change is "file-added" or "folder-added")
                Assert.Equal(Relative(root, uninterrupted.Programs), after);
            if (change == "file-removed")
            {
                // A file already saved stays on the list even if it was removed while the scan was stopped.
                foreach (var path in before)
                    Assert.Contains(path, Relative(root, loaded.Programs));
            }
        }
        finally
        {
            foreach (var path in locked.Split('|', StringSplitOptions.RemoveEmptyEntries))
                Unlock(path);
            ScanCheckpoint.ListingSaveInterval = previous;
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(store);
        }
    }

    public static TheoryData<string, string> EmptyFolderCases => new()
    {
        { "list", "file-in-empty" },
        { "list", "file-in-new-under-empty" },
        { "list", "empty-removed" },
        { "read", "file-in-empty" },
        { "read", "file-in-new-under-empty" },
        { "read", "empty-removed" }
    };

    [Theory]
    [MemberData(nameof(EmptyFolderCases))]
    public Task A_change_in_a_subfolder_that_held_no_program_file_is_not_picked_up(string step, string change) =>
        EmptyFolderChangeIsIgnored(step, change, network: true);

    [Theory]
    [MemberData(nameof(EmptyFolderCases))]
    public Task A_local_change_in_a_subfolder_that_held_no_program_file_is_not_picked_up(string step, string change) =>
        EmptyFolderChangeIsIgnored(step, change, network: false);

    private static async Task EmptyFolderChangeIsIgnored(string step, string change, bool network)
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        var previous = ScanCheckpoint.ListingSaveInterval;
        ScanCheckpoint.ListingSaveInterval = TimeSpan.Zero;
        try
        {
            BuildTree(root);
            Directory.CreateDirectory(Path.Combine(root, "Listed", "Empty"));
            File.WriteAllText(Path.Combine(root, "Listed", "Empty", "notes.txt"), "no program");
            Directory.CreateDirectory(Path.Combine(root, "Listed", "EmptyGone"));
            Directory.CreateDirectory(Path.Combine(root, "Partial", "Empty"));
            File.WriteAllText(Path.Combine(root, "Partial", "Empty", "notes.txt"), "no program");
            Directory.CreateDirectory(Path.Combine(root, "Partial", "EmptyGone"));
            var scanRoot = network ? AsNetwork(root) : root;
            await Stop(scanRoot, store, step);
            ApplyEmpty(root, change);

            var saved = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(saved);
            var listedDone = saved.State.Folders.Any(folder =>
                folder.EnumerationComplete
                && folder.Path.EndsWith("Listed", StringComparison.OrdinalIgnoreCase));
            var partialDone = saved.State.Folders.Any(folder =>
                folder.EnumerationComplete
                && folder.Path.EndsWith("Partial", StringComparison.OrdinalIgnoreCase));
            var again = ScanCheckpoint.OpenAppending(saved, store);
            var resumed = await new SoftwareFileScanner().ScanAsync(
                Request(scanRoot), null, null, CancellationToken.None, resume: again.ToResume(), checkpoint: again);
            again.Dispose();

            Assert.False(resumed.Cancelled);
            var loaded = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(loaded);
            if (listedDone)
            {
                Assert.DoesNotContain(loaded.Programs, record =>
                    record.FileName is "in-empty.exe" or "nested.exe"
                    && record.FullPath.Contains("Listed", StringComparison.OrdinalIgnoreCase));
            }

            if (partialDone)
                Assert.DoesNotContain(loaded.Programs, record => record.FileName is "in-empty-partial.exe" or "nested-partial.exe");
        }
        finally
        {
            ScanCheckpoint.ListingSaveInterval = previous;
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(store);
        }
    }

    [Theory]
    [InlineData("file-in-empty")]
    [InlineData("empty-removed")]
    public async Task An_older_saved_scan_with_no_directory_list_does_not_walk_listed_folders(string change)
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        var previous = ScanCheckpoint.ListingSaveInterval;
        ScanCheckpoint.ListingSaveInterval = TimeSpan.Zero;
        try
        {
            BuildTree(root);
            Directory.CreateDirectory(Path.Combine(root, "Listed", "Empty"));
            File.WriteAllText(Path.Combine(root, "Listed", "Empty", "notes.txt"), "no program");
            Directory.CreateDirectory(Path.Combine(root, "Listed", "EmptyGone"));
            Directory.CreateDirectory(Path.Combine(root, "Partial", "Empty"));
            File.WriteAllText(Path.Combine(root, "Partial", "Empty", "notes.txt"), "no program");
            Directory.CreateDirectory(Path.Combine(root, "Partial", "EmptyGone"));
            var scanRoot = AsNetwork(root);
            await Stop(scanRoot, store, "read");
            DropDirectoryList(store);
            ApplyEmpty(root, change);

            var listed = new List<string>();
            var saved = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(saved);
            Assert.Empty(saved.State.DirectoryWriteTicks);
            var again = ScanCheckpoint.OpenAppending(saved, store);
            var scanner = new SoftwareFileScanner { OnDirectoryListed = path => listed.Add(path) };
            var resumed = await scanner.ScanAsync(
                Request(scanRoot), null, null, CancellationToken.None, resume: again.ToResume(), checkpoint: again);
            again.Dispose();

            Assert.False(resumed.Cancelled);
            Assert.Empty(listed);
            var loaded = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(loaded);
            Assert.DoesNotContain(loaded.Programs, record => record.FileName == "in-empty.exe");
        }
        finally
        {
            ScanCheckpoint.ListingSaveInterval = previous;
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(store);
        }
    }

    [Fact]
    public async Task A_top_level_folder_added_removed_or_renamed_is_not_picked_up_on_resume()
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        var previous = ScanCheckpoint.ListingSaveInterval;
        ScanCheckpoint.ListingSaveInterval = TimeSpan.Zero;
        try
        {
            BuildTree(root);
            var uninterrupted = await Scan(root);
            await Stop(root, store, "read");
            Directory.CreateDirectory(Path.Combine(root, "AddedTop"));
            File.WriteAllBytes(Path.Combine(root, "AddedTop", "new.exe"), Stub);
            Directory.Delete(Path.Combine(root, "GoneTop"), recursive: true);
            Directory.Move(Path.Combine(root, "RenameTop"), Path.Combine(root, "RenamedTop"));

            var saved = ScanCheckpoint.TryLoad(store)!;
            var again = ScanCheckpoint.OpenAppending(saved, store);
            var resumed = await new SoftwareFileScanner().ScanAsync(
                Request(root), null, null, CancellationToken.None, resume: again.ToResume(), checkpoint: again);
            again.Dispose();
            var loaded = ScanCheckpoint.TryLoad(store)!;
            Assert.DoesNotContain(loaded.Programs, record => record.FileName == "new.exe");
            Assert.Contains(loaded.Programs, record => record.FullPath.Contains("GoneTop", StringComparison.OrdinalIgnoreCase)
                || record.ReadError != null);
            Assert.Equal(uninterrupted.TopLevelFolderCount, resumed.TopLevelFolderCount);
            Assert.DoesNotContain(loaded.Programs, record => record.FullPath.Contains("RenamedTop", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            ScanCheckpoint.ListingSaveInterval = previous;
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(store);
        }
    }

    private static readonly byte[] Stub = [0x4D, 0x5A, 0x00, 0x00];

    private static void BuildTree(string root)
    {
        foreach (var top in new[] { "Listed", "Partial", "GoneTop", "RenameTop" })
        {
            var folder = Path.Combine(root, top);
            Directory.CreateDirectory(folder);
            Directory.CreateDirectory(Path.Combine(folder, "Inner"));
            File.WriteAllBytes(Path.Combine(folder, "a.exe"), Stub);
            File.WriteAllBytes(Path.Combine(folder, "Inner", "b.exe"), Stub);
        }
    }

    private static async Task Stop(string root, string store, string step)
    {
        using var cancel = new CancellationTokenSource();
        var checkpoint = new ScanCheckpoint(store);
        if (step == "list")
        {
            var probe = new StopProbe(12) { OnLimit = cancel.Cancel };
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
                    if (Interlocked.Increment(ref seen) == 3)
                        cancel.Cancel();
                },
                cancel.Token,
                checkpoint: checkpoint);
        }

        checkpoint.Flush();
        checkpoint.Dispose();
    }

    private static void ApplyEmpty(string root, string change)
    {
        switch (change)
        {
            case "file-in-empty":
                File.WriteAllBytes(Path.Combine(root, "Listed", "Empty", "in-empty.exe"), Stub);
                File.WriteAllBytes(Path.Combine(root, "Partial", "Empty", "in-empty-partial.exe"), Stub);
                return;
            case "file-in-new-under-empty":
                Directory.CreateDirectory(Path.Combine(root, "Listed", "Empty", "Newer"));
                File.WriteAllBytes(Path.Combine(root, "Listed", "Empty", "Newer", "nested.exe"), Stub);
                Directory.CreateDirectory(Path.Combine(root, "Partial", "Empty", "Newer"));
                File.WriteAllBytes(Path.Combine(root, "Partial", "Empty", "Newer", "nested-partial.exe"), Stub);
                return;
            case "empty-removed":
                Directory.Delete(Path.Combine(root, "Listed", "EmptyGone"), recursive: true);
                Directory.Delete(Path.Combine(root, "Partial", "EmptyGone"), recursive: true);
                return;
            default:
                throw new InvalidOperationException(change);
        }
    }

    private static string Apply(string root, string change)
    {
        var listedInner = Path.Combine(root, "Listed", "Inner");
        var partial = Path.Combine(root, "Partial");
        switch (change)
        {
            case "folder-added":
                Directory.CreateDirectory(Path.Combine(listedInner, "Added"));
                File.WriteAllBytes(Path.Combine(listedInner, "Added", "c.exe"), Stub);
                Directory.CreateDirectory(Path.Combine(partial, "AddedPartial"));
                File.WriteAllBytes(Path.Combine(partial, "AddedPartial", "d.exe"), Stub);
                return "";
            case "folder-renamed":
                Directory.Move(listedInner, Path.Combine(root, "Listed", "RenamedInner"));
                return "";
            case "file-added":
                File.WriteAllBytes(Path.Combine(listedInner, "added.exe"), Stub);
                File.WriteAllBytes(Path.Combine(partial, "added-partial.exe"), Stub);
                return "";
            case "file-removed":
                File.Delete(Path.Combine(listedInner, "b.exe"));
                File.Delete(Path.Combine(partial, "a.exe"));
                return "";
            case "folder-unreadable":
                Lock(listedInner);
                return listedInner;
            default:
                throw new InvalidOperationException(change);
        }
    }

    private static void Lock(string path)
    {
        var info = new DirectoryInfo(path);
        var acl = info.GetAccessControl();
        acl.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
            System.Security.Principal.WindowsIdentity.GetCurrent().Name,
            System.Security.AccessControl.FileSystemRights.ListDirectory | System.Security.AccessControl.FileSystemRights.ReadData | System.Security.AccessControl.FileSystemRights.Read,
            System.Security.AccessControl.AccessControlType.Deny));
        info.SetAccessControl(acl);
    }

    private static void Unlock(string path)
    {
        if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
            return;
        try
        {
            var info = new DirectoryInfo(path);
            var acl = info.GetAccessControl();
            acl.PurgeAccessRules(System.Security.Principal.WindowsIdentity.GetCurrent().User!);
            info.SetAccessControl(acl);
        }
        catch (Exception)
        {
        }
    }

    private static Task<ScanResult> Scan(string root) =>
        new SoftwareFileScanner().ScanAsync(Request(root), null, null, CancellationToken.None);

    private static void DropDirectoryList(string store)
    {
        var path = Path.Combine(store, ScanCheckpoint.StateFileName);
        var json = File.ReadAllText(path);
        using var document = System.Text.Json.JsonDocument.Parse(json);
        using var stream = new MemoryStream();
        using (var writer = new System.Text.Json.Utf8JsonWriter(stream))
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
        var listing = Path.Combine(store, ScanCheckpoint.ListingFileName);
        if (File.Exists(listing))
            File.Delete(listing);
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
        ListingDegreeOfParallelism = 1,
        Extensions = [".exe"]
    };

    private static List<string> Relative(string root, IEnumerable<ProgramRecord> records) =>
        records.Select(record => Path.GetRelativePath(root, record.FullPath)).Order(StringComparer.OrdinalIgnoreCase).ToList();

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
