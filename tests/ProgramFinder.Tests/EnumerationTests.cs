using ProgramFinder.Core;

namespace ProgramFinder.Tests;

public class EnumerationTests
{
    [Fact]
    public async Task Scan_counts_top_level_folders_subfolders_and_file_types()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var alpha = Path.Combine(root, "Alpha");
            var nested = Path.Combine(alpha, "nested");
            Directory.CreateDirectory(nested);
            File.WriteAllBytes(Path.Combine(nested, "a.exe"), [0x4D, 0x5A]);
            File.WriteAllBytes(Path.Combine(nested, "b.msi"), [0xD0, 0xCF]);
            File.WriteAllBytes(Path.Combine(alpha, "c.msp"), [0xD0, 0xCF]);
            var beta = Path.Combine(root, "Beta");
            Directory.CreateDirectory(beta);
            File.WriteAllBytes(Path.Combine(beta, "d.exe"), [0x4D, 0x5A]);
            File.WriteAllBytes(Path.Combine(root, "e.exe"), [0x4D, 0x5A]);
            File.WriteAllText(Path.Combine(root, "note.txt"), "skip");
            var skipped = Path.Combine(root, "Node_Modules");
            Directory.CreateDirectory(skipped);
            File.WriteAllBytes(Path.Combine(skipped, "skip.exe"), [0x4D, 0x5A]);

            var updates = new List<ScanProgress>();
            var result = await new SoftwareFileScanner().ScanAsync(new ScanRequest
            {
                RootPath = root,
                ReadSignatures = false,
                MaxDegreeOfParallelism = 2
            }, new CollectProgress(updates), onRecord: null, CancellationToken.None);

            Assert.Equal(5, result.Programs.Count);
            Assert.True(result.CensusKnown);
            Assert.Equal(2, result.TopLevelFolderCount);
            Assert.Equal(1, result.SubfolderCount);
            Assert.Equal(3, result.ExeCount);
            Assert.Equal(1, result.MsiCount);
            Assert.Equal(1, result.MspCount);
            Assert.Equal(0, result.PackageCount);
            Assert.Contains(updates, item => item.FolderCountLine.Contains("2 top level folders", StringComparison.Ordinal));
            Assert.Contains(updates, item => item.ActivityLine.Contains("Enumerating subfolders", StringComparison.Ordinal));
            Assert.Contains(updates, item => item.ActivityLine.Contains("MSI", StringComparison.Ordinal) && item.ActivityLine.Contains("EXE", StringComparison.Ordinal));
            Assert.Contains(updates, item => item.ScanLine.Contains("Scanning", StringComparison.Ordinal) && item.ScanLine.Contains("top level folders", StringComparison.Ordinal));
            Assert.Contains(updates, item => item.TotalsLine.StartsWith("Totals:", StringComparison.Ordinal));
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task Pause_holds_the_scan_until_resume()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            File.WriteAllBytes(Path.Combine(root, "Tool-1.0.exe"), [0x4D, 0x5A]);
            using var control = new ScanControl();
            control.Pause();
            var task = new SoftwareFileScanner().ScanAsync(new ScanRequest
            {
                RootPath = root,
                ReadSignatures = false
            }, progress: null, onRecord: null, CancellationToken.None, control);

            await Task.Delay(400);
            Assert.False(task.IsCompleted);

            control.Resume();
            var result = await task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Single(result.Programs);
            Assert.Equal(0, result.TopLevelFolderCount);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    private sealed class CollectProgress : IProgress<ScanProgress>
    {
        private readonly List<ScanProgress> _updates;
        public CollectProgress(List<ScanProgress> updates) => _updates = updates;
        public void Report(ScanProgress value) => _updates.Add(value);
    }
}
