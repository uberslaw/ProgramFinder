using System.Diagnostics;
using ProgramFinder.Core;

namespace ProgramFinder.Tests;

public class ScannerTests
{
    [Fact]
    public async Task Scan_keeps_installers_and_ignores_everything_else()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            File.WriteAllText(Path.Combine(root, "readme.txt"), "not a program");
            var skipped = Path.Combine(root, "Node_Modules");
            Directory.CreateDirectory(skipped);
            File.WriteAllBytes(Path.Combine(skipped, "skip.exe"), [0x4D, 0x5A]);
            var keep = Path.Combine(root, "keep");
            Directory.CreateDirectory(keep);
            File.WriteAllBytes(Path.Combine(keep, "Tool-1.4.0.exe"), [0x4D, 0x5A, 0x00, 0x00]);

            var first = await TestSupport.Scan(root);
            var second = await TestSupport.Scan(root);

            var program = Assert.Single(first.Programs);
            Assert.Equal("Tool-1.4.0.exe", program.FileName);
            Assert.Equal("1.4.0", program.BestVersion);
            Assert.Equal(
                first.Programs.Select(item => item.FullPath + "|" + item.BestVersion),
                second.Programs.Select(item => item.FullPath + "|" + item.BestVersion));

            var pack = Path.Combine(root, "out", "pack.json");
            var export = new ScanExport
            {
                RootPath = first.RootPath,
                StartedAt = first.StartedAt,
                FinishedAt = first.FinishedAt,
                ReadSignatures = false,
                Extensions = first.Extensions,
                Programs = first.Programs.ToList(),
                TotalScanned = first.Programs.Count
            };
            ScanExportWriter.WriteVerified(pack, export);
            var back = ScanExportWriter.Read(pack);
            Assert.Equal(1, back.ProgramCount);
            Assert.Equal("1.4.0", back.Programs[0].BestVersion);
            Assert.Contains("evidence card", back.HowToUseWithAi, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(first.RootPath, back.RootPath);

            var csv = Path.Combine(root, "out", "pack.csv");
            ScanExportWriter.WriteCsv(csv, back.Programs);
            var header = File.ReadAllLines(csv)[0];
            Assert.StartsWith("fileName,relativePath,fullPath", header, StringComparison.Ordinal);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public async Task Scan_does_not_follow_directory_links()
    {
        var root = TestSupport.CreateFolder();
        var outside = TestSupport.CreateFolder();
        try
        {
            File.WriteAllBytes(Path.Combine(outside, "Secret-9.9.9.exe"), [0x4D, 0x5A]);
            var link = Path.Combine(root, "link");
            using (var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{outside}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            })!)
            {
                process.WaitForExit();
                Assert.True(process.ExitCode == 0, process.StandardError.ReadToEnd());
            }

            var result = await TestSupport.Scan(root);
            Assert.DoesNotContain(result.Programs, program => program.FileName.Contains("Secret", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            TestSupport.DeleteFolder(root);
            TestSupport.DeleteFolder(outside);
        }
    }

    [Fact]
    public async Task Missing_folder_fails_clearly()
    {
        var missing = Path.Combine(Path.GetTempPath(), "program-finder-tests", Guid.NewGuid().ToString("N"), "missing");
        var error = await Assert.ThrowsAsync<DirectoryNotFoundException>(() => TestSupport.Scan(missing));
        Assert.Contains("Folder not found", error.Message, StringComparison.Ordinal);
    }
}
