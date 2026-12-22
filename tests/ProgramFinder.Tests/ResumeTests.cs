using System.Diagnostics;
using ProgramFinder.Core;

namespace ProgramFinder.Tests;

public class ResumeTests
{
    [Fact]
    public void Checkpoint_appends_records_and_restores_completed_folders()
    {
        var directory = TestSupport.CreateFolder();
        try
        {
            var alpha = Path.Combine(directory, "Alpha");
            var checkpoint = new ScanCheckpoint(directory);
            checkpoint.StartNew(directory, new ScanRequest
            {
                RootPath = directory,
                ReadSignatures = false,
                Extensions = [".exe"]
            }, new DateTimeOffset(2026, 12, 18, 1, 2, 3, TimeSpan.Zero));
            checkpoint.Append(new ProgramRecord
            {
                FullPath = Path.Combine(alpha, "a.exe"),
                FileName = "a.exe",
                BestVersion = "1.2.3"
            });
            checkpoint.Append(new ProgramRecord
            {
                FullPath = Path.Combine(directory, "b.exe"),
                FileName = "b.exe",
                BestVersion = "9"
            });
            checkpoint.FolderRead(alpha, isRootFiles: false);
            checkpoint.Flush();
            checkpoint.Dispose();

            File.AppendAllText(Path.Combine(directory, ScanCheckpoint.ProgramsFileName), "{\"fullPath\":\"truncated");
            Assert.False(File.Exists(Path.Combine(directory, ScanCheckpoint.StateFileName + ".tmp")));

            var loaded = ScanCheckpoint.TryLoad(directory);
            Assert.NotNull(loaded);
            Assert.Equal(2, loaded.Programs.Count);
            Assert.Equal("a.exe", loaded.Programs[0].FileName);
            Assert.Equal("1.2.3", loaded.Programs[0].BestVersion);
            Assert.Equal("b.exe", loaded.Programs[1].FileName);
            Assert.Contains(loaded.State.CompletedFolderPaths, path =>
                string.Equals(path, Path.GetFullPath(alpha), StringComparison.OrdinalIgnoreCase));
            var again = ScanCheckpoint.OpenAppending(loaded, directory);
            var resume = again.ToResume();
            again.Dispose();
            Assert.Contains(resume.CompletedFolderPaths, path =>
                string.Equals(path, Path.GetFullPath(alpha), StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            TestSupport.DeleteFolder(directory);
        }
    }

    [Fact]
    public async Task Resume_skips_a_completed_folder_and_returns_the_unread_file()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var alpha = Path.Combine(root, "Alpha");
            var nested = Path.Combine(alpha, "nested");
            Directory.CreateDirectory(nested);
            var saved = Path.Combine(nested, "a.exe");
            var arrivedLater = Path.Combine(alpha, "later.exe");
            File.WriteAllBytes(saved, [0x4D, 0x5A, 0x00, 0x00]);
            File.WriteAllBytes(arrivedLater, [0x4D, 0x5A, 0x00, 0x00]);
            var beta = Path.Combine(root, "Beta");
            Directory.CreateDirectory(beta);
            var unread = Path.Combine(beta, "b.exe");
            File.WriteAllBytes(unread, [0x4D, 0x5A, 0x00, 0x00]);

            var reads = new List<string>();
            var result = await Scan(root, reads, new ScanResume
            {
                CompletedFolderPaths = [Path.GetFullPath(alpha)],
                ReadFilePaths = [Path.GetFullPath(saved)],
                DiscoveredFolders =
                [
                    new ScanResumeFolder
                    {
                        Path = Path.GetFullPath(alpha),
                        Name = "Alpha",
                        IsTopLevel = true,
                        Files = [saved]
                    }
                ]
            });

            Assert.DoesNotContain(result.Programs, program => program.FileName == "later.exe");
            Assert.Contains(result.Programs, program => program.FileName == "b.exe");
            Assert.DoesNotContain(result.Programs, program => program.FileName == "a.exe");
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task Resume_with_every_file_already_read_does_not_read_again()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var alpha = Path.Combine(root, "Alpha");
            Directory.CreateDirectory(alpha);
            File.WriteAllBytes(Path.Combine(alpha, "a.exe"), [0x4D, 0x5A, 0x00, 0x00]);
            var beta = Path.Combine(root, "Beta");
            Directory.CreateDirectory(beta);
            File.WriteAllBytes(Path.Combine(beta, "b.exe"), [0x4D, 0x5A, 0x00, 0x00]);

            var first = await Scan(root, [], resume: null);
            Assert.Equal(2, first.Programs.Count);

            var reads = new List<string>();
            var watch = Stopwatch.StartNew();
            var second = await Scan(root, reads, new ScanResume
            {
                ReadFilePaths = first.Programs.Select(program => program.FullPath).ToList()
            });
            watch.Stop();

            Assert.Empty(second.Programs);
            Assert.Empty(reads);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"Resume took {watch.Elapsed}.");
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task Resume_uses_the_saved_file_list_for_an_in_progress_folder()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var alpha = Path.Combine(root, "Alpha");
            Directory.CreateDirectory(alpha);
            var saved = Path.Combine(alpha, "a.exe");
            var arrivedLater = Path.Combine(alpha, "later.exe");
            File.WriteAllBytes(saved, [0x4D, 0x5A, 0x00, 0x00]);
            File.WriteAllBytes(arrivedLater, [0x4D, 0x5A, 0x00, 0x00]);
            var beta = Path.Combine(root, "Beta");
            Directory.CreateDirectory(beta);
            var unread = Path.Combine(beta, "b.exe");
            File.WriteAllBytes(unread, [0x4D, 0x5A, 0x00, 0x00]);

            var reads = new List<string>();
            var result = await Scan(root, reads, new ScanResume
            {
                ReadFilePaths = [saved],
                DiscoveredFolders =
                [
                    new ScanResumeFolder
                    {
                        Path = Path.GetFullPath(alpha),
                        Name = "Alpha",
                        IsTopLevel = true,
                        Files = [saved]
                    },
                    new ScanResumeFolder
                    {
                        Path = Path.GetFullPath(beta),
                        Name = "Beta",
                        IsTopLevel = true,
                        Files = [unread]
                    }
                ]
            });

            Assert.Single(result.Programs);
            Assert.DoesNotContain(result.Programs, program => program.FileName == "later.exe");
            Assert.Contains(result.Programs, program => program.FileName == "b.exe");
            Assert.DoesNotContain(reads, path => path.EndsWith("a.exe", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task Scan_checkpoint_resume_does_not_read_completed_files_again()
    {
        var root = TestSupport.CreateFolder();
        var store = TestSupport.CreateFolder();
        try
        {
            var alpha = Path.Combine(root, "Alpha");
            var nested = Path.Combine(alpha, "nested");
            Directory.CreateDirectory(nested);
            File.WriteAllBytes(Path.Combine(nested, "a.exe"), [0x4D, 0x5A, 0x00, 0x00]);
            var beta = Path.Combine(root, "Beta");
            Directory.CreateDirectory(beta);
            File.WriteAllBytes(Path.Combine(beta, "b.exe"), [0x4D, 0x5A, 0x00, 0x00]);

            var scanner = new SoftwareFileScanner();
            var request = Request(root);
            var checkpoint = new ScanCheckpoint(store);
            var first = await scanner.ScanAsync(request, progress: null, onRecord: null, CancellationToken.None, checkpoint: checkpoint);
            Assert.Equal(2, first.Programs.Count);
            checkpoint.Dispose();

            var loaded = ScanCheckpoint.TryLoad(store);
            Assert.NotNull(loaded);
            Assert.True(loaded.State.Complete);
            Assert.Equal(2, loaded.Programs.Count);
            Assert.Contains(loaded.State.CompletedFolderPaths, path =>
                string.Equals(path, Path.GetFullPath(alpha), StringComparison.OrdinalIgnoreCase));
            Assert.Contains(loaded.State.CompletedFolderPaths, path =>
                string.Equals(path, Path.GetFullPath(beta), StringComparison.OrdinalIgnoreCase));
            Assert.False(File.Exists(Path.Combine(store, ScanCheckpoint.StateFileName + ".tmp")));

            var reads = new List<string>();
            var again = ScanCheckpoint.OpenAppending(loaded, store);
            var second = await scanner.ScanAsync(
                request,
                progress: null,
                onRecord: record => reads.Add(record.FullPath),
                CancellationToken.None,
                resume: again.ToResume(),
                checkpoint: again);
            again.Dispose();

            Assert.Empty(second.Programs);
            Assert.Empty(reads);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(store);
        }
    }

    [Fact]
    public void Export_round_trips_in_progress_and_old_packs_default_to_finished()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var pack = Path.Combine(root, "pack.json");
            var export = new ScanExport
            {
                RootPath = root,
                InProgress = true,
                HowToUseWithAi = ScanExport.InProgressNote + " " + ScanExport.HowToUseText,
                Programs = [new ProgramRecord { FullPath = Path.Combine(root, "a.exe"), FileName = "a.exe" }]
            };
            ScanExportWriter.WriteVerified(pack, export);
            var back = ScanExportWriter.Read(pack);
            Assert.True(back.InProgress);
            Assert.Contains("still in progress", back.HowToUseWithAi, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("evidence card", back.HowToUseWithAi, StringComparison.OrdinalIgnoreCase);

            var oldPath = Path.Combine(root, "old.json");
            File.WriteAllText(oldPath, "{\"rootPath\":\"C:\\\\software\",\"programs\":[]}");
            var old = ScanExportWriter.Read(oldPath);
            Assert.False(old.InProgress);
            Assert.Equal("C:\\software", old.RootPath);
            Assert.Empty(old.Programs);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    private static ScanRequest Request(string root) => new()
    {
        RootPath = root,
        ReadSignatures = false,
        MaxDegreeOfParallelism = 2,
        Extensions = [".exe"]
    };

    private static Task<ScanResult> Scan(string root, List<string> reads, ScanResume? resume) =>
        new SoftwareFileScanner().ScanAsync(
            Request(root),
            progress: null,
            onRecord: record => reads.Add(record.FullPath),
            CancellationToken.None,
            resume: resume);
}
