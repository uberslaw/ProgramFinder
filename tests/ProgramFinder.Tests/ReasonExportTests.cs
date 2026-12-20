using System.Text.Json;
using System.Text.Json.Nodes;
using ProgramFinder.Core;

namespace ProgramFinder.Tests;

public class ReasonExportTests
{
    [Fact]
    public void Json_and_csv_exports_carry_the_reasons()
    {
        var folder = TestSupport.CreateFolder();
        try
        {
            var flagged = Finished(@"D:\Share\Chrome\131.0.6778.86\setup.exe");
            var noted = Finished(@"D:\Share\dotnet-sdk-10.0.116-win-x64.exe", productVersion: "10.1.1626.57010");
            var pack = Path.Combine(folder, "pack.json");
            ScanExportWriter.WriteVerified(pack, new ScanExport { RootPath = @"D:\Share", Programs = [flagged, noted] });

            var programs = JsonNode.Parse(File.ReadAllText(pack))!["programs"]!.AsArray();
            var attention = programs[0]!["attentionReasons"]!.AsArray();
            Assert.True(programs[0]!["needsAttention"]!.GetValue<bool>());
            Assert.Equal("low-confidence", attention[0]!["code"]!.GetValue<string>());
            Assert.Equal("Guessed from folder name", attention[0]!["summary"]!.GetValue<string>());
            Assert.Equal("Folder name", attention[0]!["sources"]![0]!["source"]!.GetValue<string>());
            Assert.Equal("131.0.6778.86", attention[0]!["sources"]![0]!["value"]!.GetValue<string>());
            Assert.Empty(programs[0]!["versionDifferences"]!.AsArray());
            Assert.False(programs[1]!["needsAttention"]!.GetValue<bool>());
            Assert.Empty(programs[1]!["attentionReasons"]!.AsArray());
            Assert.Equal("file-name-differs", programs[1]!["versionDifferences"]![0]!["code"]!.GetValue<string>());

            var back = ScanExportWriter.Read(pack);
            Assert.Equal("low-confidence", Assert.Single(back.Programs[0].AttentionReasons).Code);
            Assert.Equal("file-name-differs", Assert.Single(back.Programs[1].VersionDifferences).Code);
            Assert.Contains("attentionReasons", back.HowToUseWithAi, StringComparison.Ordinal);

            var csv = Path.Combine(folder, "pack.csv");
            ScanExportWriter.WriteCsv(csv, back.Programs);
            var lines = File.ReadAllLines(csv);
            Assert.StartsWith("fileName,relativePath,fullPath", lines[0], StringComparison.Ordinal);
            Assert.EndsWith(",searchQueries,needsAttention,attentionReasonCodes,attentionReasons,versionDifferenceCodes,versionDifferences", lines[0], StringComparison.Ordinal);
            Assert.Contains(",true,low-confidence,", lines[1], StringComparison.Ordinal);
            Assert.Contains("comes from a parent folder name", lines[1], StringComparison.Ordinal);
            Assert.Contains(",false,,,file-name-differs,", lines[2], StringComparison.Ordinal);
            Assert.Contains("The file name says 10.0.116", lines[2], StringComparison.Ordinal);
        }
        finally
        {
            TestSupport.DeleteFolder(folder);
        }
    }

    [Fact]
    public void Pack_written_before_reasons_existed_loads_and_is_assessed_again()
    {
        var folder = TestSupport.CreateFolder();
        try
        {
            var differs = Finished(
                @"C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\fxc.exe",
                productVersion: "10.0.26100.9457",
                fileVersion: "10.0.26100.9457");
            var guessed = Finished(@"C:\Share\Chrome\131.0.6778.86\setup.exe");
            var pack = Path.Combine(folder, "old-pack.json");
            WriteOldPack(pack, AsOldRecord(differs, needsAttention: true, disagreement: true, "Version evidence does not all agree."), AsOldRecord(guessed, needsAttention: true, disagreement: false, null));
            Assert.DoesNotContain("attentionReasons", File.ReadAllText(pack), StringComparison.Ordinal);
            Assert.DoesNotContain("assessmentVersion", File.ReadAllText(pack), StringComparison.Ordinal);

            var export = ScanExportWriter.Read(pack);

            Assert.Equal(2, export.Programs.Count);
            var first = export.Programs[0];
            Assert.Equal("10.0.26100.9457", first.BestVersion);
            Assert.False(first.NeedsAttention);
            Assert.False(first.VersionDisagreement);
            Assert.Empty(first.AttentionReasons);
            Assert.Equal(VersionReasonCodes.FolderNameDiffers, Assert.Single(first.VersionDifferences).Code);
            Assert.Equal("Info: Folder name says 10.0.26100.0", first.VersionNotes);
            Assert.Contains("Needs a closer look: no", first.AiBrief, StringComparison.Ordinal);
            var second = export.Programs[1];
            Assert.True(second.NeedsAttention);
            Assert.Equal(VersionReasonCodes.LowConfidence, Assert.Single(second.AttentionReasons).Code);
            Assert.Equal("Guessed from folder name", second.VersionNotes);
        }
        finally
        {
            TestSupport.DeleteFolder(folder);
        }
    }

    [Fact]
    public void Older_record_that_cannot_be_assessed_again_keeps_its_saved_result()
    {
        var folder = TestSupport.CreateFolder();
        try
        {
            var pack = Path.Combine(folder, "sparse-pack.json");
            File.WriteAllText(pack, """
                {
                  "tool": "Program Finder",
                  "schemaVersion": 1,
                  "rootPath": "D:\\Share",
                  "programs": [
                    { "fullPath": "D:\\Share\\a.exe", "fileName": "a.exe", "bestVersion": "1.2.3", "bestVersionConfidence": "high", "needsAttention": true, "versionDisagreement": true, "versionNotes": "Version evidence does not all agree." },
                    { "fullPath": "D:\\Share\\b.exe", "fileName": "b.exe", "bestVersion": "4.5.6", "needsAttention": false },
                    { "fullPath": "D:\\Share\\c.exe", "evidence": null, "searchQueries": null, "attentionReasons": null, "versionDifferences": null },
                    null
                  ]
                }
                """);

            var export = ScanExportWriter.Read(pack);

            Assert.Equal(3, export.Programs.Count);
            var flagged = export.Programs[0];
            Assert.Equal("1.2.3", flagged.BestVersion);
            Assert.Equal("high", flagged.BestVersionConfidence);
            Assert.True(flagged.NeedsAttention);
            var reason = Assert.Single(flagged.AttentionReasons);
            Assert.Equal(VersionReasonCodes.FlaggedByOlderVersion, reason.Code);
            Assert.Contains("Version evidence does not all agree.", reason.Detail, StringComparison.Ordinal);
            var quiet = export.Programs[1];
            Assert.Equal("4.5.6", quiet.BestVersion);
            Assert.False(quiet.NeedsAttention);
            Assert.Empty(quiet.AttentionReasons);
            var bare = export.Programs[2];
            Assert.NotNull(bare.Evidence);
            Assert.NotNull(bare.SearchQueries);
            Assert.True(bare.NeedsAttention);
            Assert.Equal(VersionReasonCodes.NoVersion, Assert.Single(bare.AttentionReasons).Code);
            Assert.Empty(bare.VersionDifferences);
            Assert.Contains("No version was found", bare.ReasonsDisplay, StringComparison.Ordinal);
            Assert.Null(quiet.ReasonsDisplay);

            var csv = Path.Combine(folder, "sparse.csv");
            ScanExportWriter.WriteCsv(csv, export.Programs);
            Assert.Equal(4, File.ReadAllLines(csv).Length);
        }
        finally
        {
            TestSupport.DeleteFolder(folder);
        }
    }

    [Fact]
    public void Saved_scan_written_before_reasons_existed_loads_with_reasons()
    {
        var folder = TestSupport.CreateFolder();
        try
        {
            var checkpoint = new ScanCheckpoint(folder);
            checkpoint.StartNew(@"C:\Share", new ScanRequest { RootPath = @"C:\Share", ReadSignatures = false, Extensions = [".exe"] }, DateTimeOffset.Now);
            checkpoint.Flush();
            checkpoint.Dispose();
            var differs = Finished(@"C:\Share\net8.0\testhost.exe", productVersion: "17.8.0", fileVersion: "17.800.23.55801");
            var old = AsOldRecord(differs, needsAttention: true, disagreement: true, "Version evidence does not all agree.");
            File.WriteAllText(Path.Combine(folder, ScanCheckpoint.ProgramsFileName), old.ToJsonString() + Environment.NewLine);

            var snapshot = ScanCheckpoint.TryLoad(folder);

            Assert.NotNull(snapshot);
            var record = Assert.Single(snapshot.Programs);
            Assert.Equal("17.8.0", record.BestVersion);
            Assert.False(record.NeedsAttention);
            Assert.Equal(
                [VersionReasonCodes.FolderNameDiffers, VersionReasonCodes.FileVersionDiffers],
                record.VersionDifferences.Select(reason => reason.Code));
            var again = ScanCheckpoint.OpenAppending(snapshot, folder);
            var resume = again.ToResume();
            again.Dispose();
            Assert.Single(resume.ReadFilePaths);
        }
        finally
        {
            TestSupport.DeleteFolder(folder);
        }
    }

    [Fact]
    public void Comparing_an_older_pack_with_a_new_one_reports_no_change_for_the_same_file()
    {
        var folder = TestSupport.CreateFolder();
        try
        {
            var record = Finished(@"C:\Share\net8.0\testhost.exe", productVersion: "17.8.0", fileVersion: "17.800.23.55801");
            record.SizeBytes = 1234;
            var earlier = Path.Combine(folder, "earlier.json");
            var later = Path.Combine(folder, "later.json");
            WriteOldPack(earlier, AsOldRecord(record, needsAttention: true, disagreement: true, "Version evidence does not all agree."));
            ScanExportWriter.WriteVerified(later, new ScanExport { RootPath = @"C:\Share", Programs = [record] });

            var diff = ScanDiff.Compare(ScanExportWriter.Read(earlier).Programs, ScanExportWriter.Read(later).Programs);

            Assert.Empty(diff.Added);
            Assert.Empty(diff.Missing);
            Assert.Empty(diff.Changed);
        }
        finally
        {
            TestSupport.DeleteFolder(folder);
        }
    }

    private static ProgramRecord Finished(string fullPath, string? productVersion = null, string? fileVersion = null)
    {
        var root = Path.GetPathRoot(fullPath) ?? "";
        var relative = fullPath[root.Length..];
        var folders = (Path.GetDirectoryName(relative) ?? "").Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var record = new ProgramRecord
        {
            FullPath = fullPath,
            RelativePath = relative,
            FileName = Path.GetFileName(fullPath),
            Extension = ".exe",
            Kind = "Executable",
            FolderContext = folders.Length == 0 ? null : string.Join(" / ", folders.TakeLast(4)),
            ProductVersion = productVersion,
            FileVersion = fileVersion
        };
        ProgramRecordFinisher.Finish(record);
        return record;
    }

    /// <summary>The record as a build without reason codes wrote it.</summary>
    private static JsonObject AsOldRecord(ProgramRecord record, bool needsAttention, bool disagreement, string? notes)
    {
        var node = JsonSerializer.SerializeToNode(record, ScanExportWriter.JsonOptions)!.AsObject();
        node.Remove("attentionReasons");
        node.Remove("versionDifferences");
        node.Remove("assessmentVersion");
        node.Remove("versionNotes");
        node["needsAttention"] = needsAttention;
        node["versionDisagreement"] = disagreement;
        if (notes != null)
            node["versionNotes"] = notes;
        return node;
    }

    private static void WriteOldPack(string path, params JsonObject[] programs)
    {
        var pack = new JsonObject
        {
            ["tool"] = "Program Finder",
            ["toolVersion"] = "1.0.0",
            ["schemaVersion"] = 1,
            ["rootPath"] = @"C:\",
            ["startedAt"] = "2026-12-21T07:05:02+10:00",
            ["finishedAt"] = "2026-12-21T07:10:46+10:00",
            ["programCount"] = programs.Length,
            ["programs"] = new JsonArray(programs.Select(program => (JsonNode?)program).ToArray())
        };
        File.WriteAllText(path, pack.ToJsonString(ScanExportWriter.JsonOptions));
    }
}
