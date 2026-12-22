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
    public async Task A_change_between_the_stop_and_the_resume_matches_a_fresh_scan(string step, string change)
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        var previous = ScanCheckpoint.ListingSaveInterval;
        ScanCheckpoint.ListingSaveInterval = TimeSpan.Zero;
        var locked = "";
        try
        {
            BuildTree(root);
            await Stop(root, store, step);
            locked = Apply(root, change);
            Unlock(locked);

            var freshRoot = TestSupport.CreateFolder();
            try
            {
                CopyTree(root, freshRoot);
                if (change == "folder-unreadable")
                {
                    Lock(locked);
                    locked = Path.Combine(freshRoot, "Listed", "Inner");
                    Lock(locked);
                    locked = Path.Combine(root, "Listed", "Inner") + "|" + locked;
                }

                var fresh = await Scan(freshRoot, store: null, probe: null);
                var saved = ScanCheckpoint.TryLoad(store);
                Assert.NotNull(saved);
                var again = ScanCheckpoint.OpenAppending(saved, store);
                var resumed = await new SoftwareFileScanner().ScanAsync(
                    Request(root), null, null, CancellationToken.None, resume: again.ToResume(), checkpoint: again);
                again.Dispose();

                Assert.False(resumed.Cancelled);
                var loaded = ScanCheckpoint.TryLoad(store);
                Assert.NotNull(loaded);
                Assert.Equal(Relative(freshRoot, fresh.Programs), Relative(root, loaded.Programs));
                Assert.Equal(fresh.SubfolderCount, resumed.SubfolderCount);
                Assert.Equal(fresh.ExeCount, resumed.ExeCount);
                Assert.Equal(fresh.TopLevelFolderCount, resumed.TopLevelFolderCount);
                Assert.Equal(fresh.DiscoveryErrors.Count > 0, resumed.DiscoveryErrors.Count > 0);
            }
            finally
            {
                TestSupport.DeleteFolder(freshRoot);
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
    public Task A_change_in_a_subfolder_that_held_no_program_file_matches_a_fresh_scan(string step, string change) =>
        EmptyFolderChangeMatchesFreshScan(step, change, network: true);

    [Theory]
    [MemberData(nameof(EmptyFolderCases))]
    public Task A_local_change_in_a_subfolder_that_held_no_program_file_matches_a_fresh_scan(string step, string change) =>
        EmptyFolderChangeMatchesFreshScan(step, change, network: false);

    private static async Task EmptyFolderChangeMatchesFreshScan(string step, string change, bool network)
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
            // A UNC root uses the network re-check: a folder is listed again only when its
            // modified time changed. The local path re-lists every listed directory.
            var scanRoot = network ? AsNetwork(root) : root;
            await Stop(scanRoot, store, step);
            ApplyEmpty(root, change);

            var freshLocal = TestSupport.CreateFolder();
            var freshRoot = network ? AsNetwork(freshLocal) : freshLocal;
            try
            {
                CopyTree(root, freshLocal);
                var fresh = await Scan(freshRoot, store: null, probe: null);
                var saved = ScanCheckpoint.TryLoad(store);
                Assert.NotNull(saved);
                var again = ScanCheckpoint.OpenAppending(saved, store);
                var resumed = await new SoftwareFileScanner().ScanAsync(
                    Request(scanRoot), null, null, CancellationToken.None, resume: again.ToResume(), checkpoint: again);
                again.Dispose();

                Assert.False(resumed.Cancelled);
                var loaded = ScanCheckpoint.TryLoad(store);
                Assert.NotNull(loaded);
                Assert.Equal(Relative(freshRoot, fresh.Programs), Relative(scanRoot, loaded.Programs));
                Assert.Equal(fresh.SubfolderCount, resumed.SubfolderCount);
                Assert.Equal(fresh.ExeCount, resumed.ExeCount);
                Assert.Equal(fresh.TopLevelFolderCount, resumed.TopLevelFolderCount);
            }
            finally
            {
                TestSupport.DeleteFolder(freshLocal);
            }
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
    public async Task An_older_saved_scan_with_no_directory_list_still_matches_a_fresh_scan(string change)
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

            var freshLocal = TestSupport.CreateFolder();
            var freshRoot = AsNetwork(freshLocal);
            try
            {
                CopyTree(root, freshLocal);
                var fresh = await Scan(freshRoot, store: null, probe: null);
                var saved = ScanCheckpoint.TryLoad(store);
                Assert.NotNull(saved);
                Assert.Empty(saved.State.DirectoryWriteTicks);
                var again = ScanCheckpoint.OpenAppending(saved, store);
                var resumed = await new SoftwareFileScanner().ScanAsync(
                    Request(scanRoot), null, null, CancellationToken.None, resume: again.ToResume(), checkpoint: again);
                again.Dispose();

                Assert.False(resumed.Cancelled);
                var loaded = ScanCheckpoint.TryLoad(store);
                Assert.NotNull(loaded);
                Assert.Equal(Relative(freshRoot, fresh.Programs), Relative(scanRoot, loaded.Programs));
                Assert.Equal(fresh.SubfolderCount, resumed.SubfolderCount);
                Assert.Equal(fresh.ExeCount, resumed.ExeCount);
            }
            finally
            {
                TestSupport.DeleteFolder(freshLocal);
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
    public async Task A_top_level_folder_added_removed_or_renamed_is_picked_up_on_resume()
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        var previous = ScanCheckpoint.ListingSaveInterval;
        ScanCheckpoint.ListingSaveInterval = TimeSpan.Zero;
        try
        {
            BuildTree(root);
            await Stop(root, store, "read");
            Directory.CreateDirectory(Path.Combine(root, "AddedTop"));
            File.WriteAllBytes(Path.Combine(root, "AddedTop", "new.exe"), Stub);
            Directory.Delete(Path.Combine(root, "GoneTop"), recursive: true);
            Directory.Move(Path.Combine(root, "RenameTop"), Path.Combine(root, "RenamedTop"));

            var fresh = await Scan(root, store: null, probe: null);
            var saved = ScanCheckpoint.TryLoad(store)!;
            var again = ScanCheckpoint.OpenAppending(saved, store);
            var resumed = await new SoftwareFileScanner().ScanAsync(
                Request(root), null, null, CancellationToken.None, resume: again.ToResume(), checkpoint: again);
            again.Dispose();
            var loaded = ScanCheckpoint.TryLoad(store)!;
            Assert.Equal(Relative(root, fresh.Programs), Relative(root, loaded.Programs));
            Assert.Equal(fresh.TopLevelFolderCount, resumed.TopLevelFolderCount);
            Assert.Equal(fresh.SubfolderCount, resumed.SubfolderCount);
            Assert.DoesNotContain(loaded.Programs, record => record.FullPath.Contains("GoneTop", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(loaded.Programs, record => record.FileName == "new.exe");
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

    private static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var directory in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(directory.Replace(from, to, StringComparison.OrdinalIgnoreCase));
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, file.Replace(from, to, StringComparison.OrdinalIgnoreCase));
    }

    private static Task<ScanResult> Scan(string root, string? store, EntryProbe? probe) =>
        new SoftwareFileScanner(probe).ScanAsync(Request(root), null, null, CancellationToken.None, checkpoint: store == null ? null : new ScanCheckpoint(store));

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
