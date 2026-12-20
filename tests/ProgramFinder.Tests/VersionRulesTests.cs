using ProgramFinder.Core;

namespace ProgramFinder.Tests;

public class VersionRulesTests
{
    [Fact]
    public void File_name_wins_over_unused_default()
    {
        var record = new ProgramRecord
        {
            FullPath = @"\\server\share\Tools\ContosoSetup-3.2.1-x64.exe",
            RelativePath = @"Tools\ContosoSetup-3.2.1-x64.exe",
            FileName = "ContosoSetup-3.2.1-x64.exe",
            Extension = ".exe",
            Kind = "Executable",
            Role = "Installer",
            FolderContext = "Tools",
            ProductName = "Setup",
            ProductVersion = "1.0.0.0",
            FileVersion = "1.0.0.0",
            CompanyName = "Contoso"
        };

        ProgramRecordFinisher.Finish(record);

        Assert.Equal("3.2.1", record.BestVersion);
        Assert.Equal("File name", record.BestVersionSource);
        Assert.Equal("medium", record.BestVersionConfidence);
        Assert.Equal("ContosoSetup-3.2.1-x64", record.DisplayName);
        Assert.Equal("Contoso", record.Publisher);
        Assert.False(record.VersionDisagreement);
        Assert.False(record.NeedsAttention);
        Assert.Empty(record.AttentionReasons);
        var ignored = Assert.Single(record.VersionDifferences);
        Assert.Equal(VersionReasonCodes.PlaceholderIgnored, ignored.Code);
        Assert.Contains(ignored.Sources, source => source.Source == "PE ProductVersion" && source.Value == "1.0.0.0");
        Assert.Contains(ignored.Sources, source => source.Source == "PE FileVersion" && source.Value == "1.0.0.0");
        Assert.Equal("Info: Placeholder 1.0.0.0 ignored", record.VersionNotes);
        Assert.Contains(record.Evidence, item => item.Source == "PE ProductVersion" && item.Value == "1.0.0.0");
        Assert.Contains(@"\\server\share\Tools\ContosoSetup-3.2.1-x64.exe", record.AiBrief, StringComparison.Ordinal);
        Assert.Contains("3.2.1", record.AiBrief, StringComparison.Ordinal);
        Assert.Contains("Confirm online", record.AiBrief, StringComparison.Ordinal);
    }

    [Fact]
    public void Matching_metadata_and_file_name_are_not_a_conflict()
    {
        var record = new ProgramRecord
        {
            FullPath = @"D:\Software\Contoso-3.2.1.exe",
            RelativePath = "Contoso-3.2.1.exe",
            FileName = "Contoso-3.2.1.exe",
            Extension = ".exe",
            Kind = "Executable",
            ProductName = "Contoso Widget",
            ProductVersion = "3.2.1",
            FileVersion = "3.2.1.0",
            CompanyName = "Contoso"
        };

        ProgramRecordFinisher.Finish(record);

        Assert.Equal("3.2.1", record.BestVersion);
        Assert.Equal("PE ProductVersion", record.BestVersionSource);
        Assert.Equal("high", record.BestVersionConfidence);
        Assert.False(record.VersionDisagreement);
        Assert.False(record.NeedsAttention);
        Assert.Empty(record.AttentionReasons);
        Assert.Empty(record.VersionDifferences);
        Assert.Null(record.VersionNotes);
        Assert.Equal("Contoso Widget", record.DisplayName);
    }

    [Fact]
    public void Missing_version_is_called_out()
    {
        var record = new ProgramRecord
        {
            FullPath = @"D:\Software\setup.exe",
            RelativePath = "setup.exe",
            FileName = "setup.exe",
            Extension = ".exe",
            Kind = "Executable",
            Role = "Installer"
        };

        ProgramRecordFinisher.Finish(record);

        Assert.Null(record.BestVersion);
        Assert.Equal("none", record.BestVersionConfidence);
        Assert.Equal("No version found", record.VersionNotes);
        Assert.True(record.NeedsAttention);
        Assert.Equal(VersionReasonCodes.NoVersion, Assert.Single(record.AttentionReasons).Code);
        Assert.Contains(@"D:\Software\setup.exe", record.AiBrief, StringComparison.Ordinal);
        Assert.Contains("Needs a closer look: yes", record.AiBrief, StringComparison.Ordinal);
        Assert.Contains("[no-version]", record.AiBrief, StringComparison.Ordinal);
    }

    [Fact]
    public void Undotted_file_token_stays_weak()
    {
        var record = new ProgramRecord
        {
            FullPath = @"D:\Software\7z2408-x64.exe",
            RelativePath = "7z2408-x64.exe",
            FileName = "7z2408-x64.exe",
            Extension = ".exe",
            Kind = "Executable"
        };

        ProgramRecordFinisher.Finish(record);

        Assert.Equal("2408", record.BestVersion);
        Assert.Equal("File name number", record.BestVersionSource);
        Assert.Equal("weak", record.BestVersionConfidence);
        Assert.True(record.NeedsAttention);
        var reason = Assert.Single(record.AttentionReasons);
        Assert.Equal(VersionReasonCodes.LowConfidence, reason.Code);
        Assert.Equal("Guessed from file name number", reason.Summary);
        Assert.Equal("File name number", Assert.Single(reason.Sources).Source);
    }

    [Fact]
    public void Extra_text_in_the_version_resource_does_not_become_the_version()
    {
        var record = new ProgramRecord
        {
            FullPath = @"C:\Program Files\dotnet\dotnet.exe",
            RelativePath = "dotnet.exe",
            FileName = "dotnet.exe",
            Extension = ".exe",
            Kind = "Executable",
            ProductName = ".NET",
            CompanyName = "Microsoft Corporation",
            ProductVersion = "11.0.1 @Commit: abcdef",
            ProductVersionNumeric = "11.0.126.57004",
            FileVersion = "11.0.126.57004"
        };

        ProgramRecordFinisher.Finish(record);

        Assert.Equal("11.0.1", record.BestVersion);
        Assert.Equal("PE ProductVersion", record.BestVersionSource);
        Assert.False(record.VersionDisagreement);
        Assert.False(record.NeedsAttention);
        Assert.Equal(
            [VersionReasonCodes.FileVersionDiffers, VersionReasonCodes.NumericVersionDiffers],
            record.VersionDifferences.Select(reason => reason.Code));
        Assert.Contains("11.0.126.57004", record.AiBrief, StringComparison.Ordinal);
        Assert.Contains(".NET 11.0.1", record.AiBrief, StringComparison.Ordinal);
        Assert.Contains("Needs a closer look: no", record.AiBrief, StringComparison.Ordinal);
        Assert.Contains("[numeric-version-differs]", record.AiBrief, StringComparison.Ordinal);
    }

    [Fact]
    public void Folder_name_supplies_a_version()
    {
        var record = new ProgramRecord
        {
            FullPath = @"D:\Software\Chrome\131.0.6778.86\setup.exe",
            RelativePath = @"Chrome\131.0.6778.86\setup.exe",
            FileName = "setup.exe",
            Extension = ".exe",
            Kind = "Executable",
            FolderContext = "Chrome / 131.0.6778.86"
        };

        ProgramRecordFinisher.Finish(record);

        Assert.Equal("131.0.6778.86", record.BestVersion);
        Assert.Equal("Folder name", record.BestVersionSource);
        Assert.Equal("low", record.BestVersionConfidence);
        Assert.True(record.NeedsAttention);
        var reason = Assert.Single(record.AttentionReasons);
        Assert.Equal(VersionReasonCodes.LowConfidence, reason.Code);
        Assert.Equal("Guessed from folder name", record.VersionNotes);
        Assert.Empty(record.VersionDifferences);
    }

    [Fact]
    public void Folder_version_that_differs_from_the_file_version_is_only_a_note()
    {
        var record = Executable(
            @"C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\fxc.exe",
            productVersion: "10.0.26100.9457",
            fileVersion: "10.0.26100.9457 (WinBuild.160101.0800)",
            productVersionNumeric: "10.0.26100.9457",
            fileVersionNumeric: "10.0.26100.9457");

        ProgramRecordFinisher.Finish(record);

        Assert.Equal("10.0.26100.9457", record.BestVersion);
        Assert.False(record.NeedsAttention);
        Assert.False(record.VersionDisagreement);
        Assert.Empty(record.AttentionReasons);
        var note = Assert.Single(record.VersionDifferences);
        Assert.Equal(VersionReasonCodes.FolderNameDiffers, note.Code);
        Assert.Equal(["Folder name", "PE ProductVersion"], note.Sources.Select(source => source.Source));
        Assert.Equal(["10.0.26100.0", "10.0.26100.9457"], note.Sources.Select(source => source.Value));
        Assert.Equal("Info: Folder name says 10.0.26100.0", record.VersionNotes);
        Assert.Contains(record.Evidence, item => item.Source == "Folder name" && item.Value == "10.0.26100.0");
    }

    [Theory]
    [InlineData(@"C:\App Source\IFS\tests\bin\Release\net8.0\tool.exe")]
    [InlineData(@"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\tool.exe")]
    [InlineData(@"C:\Users\someone\AppData\Local\Temp\20fnfgv5.5qs\tool.exe")]
    [InlineData(@"C:\Windows\WinSxS\amd64_microsoft-windows-tool_31bf3856ad364e35_10.0.26100.9549_none_ce81464efeea3184\tool.exe")]
    public void Folder_names_that_are_not_product_versions_do_not_raise_the_flag(string fullPath)
    {
        var record = Executable(fullPath, productVersion: "2.7.0", fileVersion: "2.7.0.0");

        ProgramRecordFinisher.Finish(record);

        Assert.Equal("2.7.0", record.BestVersion);
        Assert.False(record.NeedsAttention);
        Assert.Empty(record.AttentionReasons);
        Assert.All(record.VersionDifferences, note => Assert.Equal(VersionReasonCodes.FolderNameDiffers, note.Code));
    }

    [Fact]
    public void Numeric_version_that_differs_from_the_version_string_is_only_a_note()
    {
        var record = Executable(
            @"C:\Windows\System32\fltMC.exe",
            productVersion: "10.0.26100.1",
            fileVersion: "10.0.26100.1 (WinBuild.160101.0800)",
            productVersionNumeric: "10.0.26100.9549",
            fileVersionNumeric: "10.0.26100.9549");

        ProgramRecordFinisher.Finish(record);

        Assert.Equal("10.0.26100.1", record.BestVersion);
        Assert.Equal("high", record.BestVersionConfidence);
        Assert.False(record.NeedsAttention);
        var note = Assert.Single(record.VersionDifferences);
        Assert.Equal(VersionReasonCodes.NumericVersionDiffers, note.Code);
        Assert.Contains(note.Sources, source => source.Source == "PE product version number" && source.Value == "10.0.26100.9549");
        Assert.Contains(note.Sources, source => source.Source == "PE ProductVersion" && source.Value == "10.0.26100.1");
    }

    [Fact]
    public void File_version_that_differs_from_the_product_version_is_only_a_note()
    {
        var record = Executable(
            @"C:\tools\testhost.exe",
            productVersion: "17.8.0",
            fileVersion: "17.800.23.55801");

        ProgramRecordFinisher.Finish(record);

        Assert.Equal("17.8.0", record.BestVersion);
        Assert.False(record.NeedsAttention);
        var note = Assert.Single(record.VersionDifferences);
        Assert.Equal(VersionReasonCodes.FileVersionDiffers, note.Code);
        Assert.Equal("FileVersion says 17.800.23.55801", note.Summary);
    }

    [Fact]
    public void Shorter_version_that_is_a_prefix_of_a_longer_one_agrees()
    {
        var record = Executable(
            @"C:\tools\setup.exe",
            productVersion: "4.13.39",
            fileVersion: "4.13.39.59135",
            productVersionNumeric: "4.13.39.59135",
            fileVersionNumeric: "4.13.39.59135");

        ProgramRecordFinisher.Finish(record);

        Assert.Equal("4.13.39", record.BestVersion);
        Assert.False(record.NeedsAttention);
        Assert.Empty(record.AttentionReasons);
        Assert.Empty(record.VersionDifferences);
        Assert.Null(record.VersionNotes);
        Assert.Contains(record.Evidence, item => item.Source == "PE FileVersion" && item.Value == "4.13.39.59135");
    }

    [Fact]
    public void Version_in_the_product_name_that_differs_from_the_installer_version_is_only_a_note()
    {
        var record = new ProgramRecord
        {
            FullPath = @"C:\ProgramData\Package Cache\{0F1E2D3C}\dotnet-runtime-win-x64.msi",
            RelativePath = @"ProgramData\Package Cache\{0F1E2D3C}\dotnet-runtime-win-x64.msi",
            FileName = "dotnet-runtime-win-x64.msi",
            Extension = ".msi",
            Kind = "Windows Installer",
            ProductName = "Microsoft .NET Runtime - 9.0.23 (x64)",
            ProductVersion = "72.92.61664"
        };

        ProgramRecordFinisher.Finish(record);

        Assert.Equal("72.92.61664", record.BestVersion);
        Assert.Equal("MSI ProductVersion", record.BestVersionSource);
        Assert.False(record.NeedsAttention);
        var note = Assert.Single(record.VersionDifferences);
        Assert.Equal(VersionReasonCodes.ProductNameDiffers, note.Code);
        Assert.Contains(note.Sources, source => source.Source == "Product name" && source.Value == "9.0.23");
        Assert.Contains(note.Sources, source => source.Source == "MSI ProductVersion" && source.Value == "72.92.61664");
    }

    [Fact]
    public void Version_in_the_file_name_that_differs_from_the_metadata_is_only_a_note()
    {
        var record = Executable(
            @"\\server\share\Microsoft\dotnet-sdk-10.0.116-win-x64.exe",
            productVersion: "10.1.1626.57010",
            fileVersion: "10.1.1626.57010");

        ProgramRecordFinisher.Finish(record);

        Assert.Equal("10.1.1626.57010", record.BestVersion);
        Assert.False(record.NeedsAttention);
        Assert.False(record.VersionDisagreement);
        var note = Assert.Single(record.VersionDifferences);
        Assert.Equal(VersionReasonCodes.FileNameDiffers, note.Code);
        Assert.Equal("File name says 10.0.116", note.Summary);
        Assert.Contains("10.0.116", note.Detail, StringComparison.Ordinal);
        Assert.Contains("10.1.1626.57010", note.Detail, StringComparison.Ordinal);
        Assert.Equal("Info: File name says 10.0.116", record.VersionNotes);
    }

    [Fact]
    public void Placeholder_metadata_beside_a_folder_version_is_a_guess_not_a_disagreement()
    {
        var record = Executable(
            @"C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\arm64\ComparePackage.exe",
            productVersion: "0.0.0.0",
            fileVersion: "0.0.0.0");

        ProgramRecordFinisher.Finish(record);

        Assert.Equal("10.0.26100.0", record.BestVersion);
        Assert.Equal("Folder name", record.BestVersionSource);
        Assert.False(record.VersionDisagreement);
        Assert.True(record.NeedsAttention);
        Assert.Equal(VersionReasonCodes.LowConfidence, Assert.Single(record.AttentionReasons).Code);
        Assert.Equal(VersionReasonCodes.PlaceholderIgnored, Assert.Single(record.VersionDifferences).Code);
        Assert.Equal("Guessed from folder name. Info: Placeholder 0.0.0.0 ignored", record.VersionNotes);
    }

    [Fact]
    public void Placeholder_version_on_its_own_is_flagged_with_its_reason()
    {
        var record = Executable(@"C:\tools\helper.exe", productVersion: "1.0.0.0", fileVersion: "1.0.0.0");

        ProgramRecordFinisher.Finish(record);

        Assert.Equal("1.0.0.0", record.BestVersion);
        Assert.True(record.NeedsAttention);
        var reason = Assert.Single(record.AttentionReasons);
        Assert.Equal(VersionReasonCodes.PlaceholderVersion, reason.Code);
        Assert.Equal("Placeholder version 1.0.0.0", record.VersionNotes);
        Assert.Empty(record.VersionDifferences);
    }

    [Fact]
    public void Names_that_disagree_with_no_metadata_to_settle_it_are_a_real_conflict()
    {
        var record = Executable(@"\\server\share\Contoso\4.0\ContosoSetup-3.2.1.exe");

        ProgramRecordFinisher.Finish(record);

        Assert.Equal("3.2.1", record.BestVersion);
        Assert.Equal("File name", record.BestVersionSource);
        Assert.True(record.NeedsAttention);
        Assert.True(record.VersionDisagreement);
        var reason = Assert.Single(record.AttentionReasons);
        Assert.Equal(VersionReasonCodes.ConflictingGuesses, reason.Code);
        Assert.Equal("Names disagree: 3.2.1 vs 4.0", reason.Summary);
        Assert.Equal(["File name", "Folder name"], reason.Sources.Select(source => source.Source));
        Assert.Equal(["3.2.1", "4.0"], reason.Sources.Select(source => source.Value));
        Assert.Empty(record.VersionDifferences);
    }

    [Fact]
    public void Names_that_agree_by_prefix_are_not_a_conflict()
    {
        var record = Executable(@"\\server\share\Chrome\131.0.6778.86\ChromeSetup-131.0.exe");

        ProgramRecordFinisher.Finish(record);

        Assert.False(record.NeedsAttention);
        Assert.False(record.VersionDisagreement);
        Assert.Empty(record.AttentionReasons);
    }

    [Fact]
    public void Read_error_is_its_own_reason()
    {
        var record = Executable(@"C:\tools\broken.exe", productVersion: "2.0.1");
        record.ReadError = "Executable metadata: The file is truncated.";

        ProgramRecordFinisher.Finish(record);

        Assert.True(record.NeedsAttention);
        var reason = Assert.Single(record.AttentionReasons);
        Assert.Equal(VersionReasonCodes.ReadError, reason.Code);
        Assert.Contains("The file is truncated.", reason.Detail, StringComparison.Ordinal);
        Assert.Equal("Could not read all of the file", record.VersionNotes);
    }

    [Fact]
    public void Needs_attention_is_exactly_the_attention_set_and_every_reason_is_complete()
    {
        var records = new[]
        {
            Executable(@"C:\a\setup.exe"),
            Executable(@"C:\a\7z2408-x64.exe"),
            Executable(@"C:\a\1.2.3\setup.exe"),
            Executable(@"C:\a\4.0\Tool-3.2.1.exe"),
            Executable(@"C:\a\Tool-3.2.1.exe", productVersion: "1.0.0.0"),
            Executable(@"C:\a\helper.exe", productVersion: "0.0.0.0"),
            Executable(@"C:\a\named.exe", productVersion: "Release build"),
            Executable(@"C:\a\net8.0\Tool-9.9.exe", productVersion: "17.8.0", fileVersion: "17.800.23.55801", productVersionNumeric: "17.800.23.55801"),
            Executable(@"C:\a\fine.exe", productVersion: "5.4.3", fileVersion: "5.4.3.0")
        };

        foreach (var record in records)
        {
            ProgramRecordFinisher.Finish(record);

            Assert.Equal(record.AttentionReasons.Count > 0, record.NeedsAttention);
            Assert.Equal(
                record.AttentionReasons.Any(reason => reason.Code == VersionReasonCodes.ConflictingGuesses),
                record.VersionDisagreement);
            Assert.All(record.AttentionReasons.Concat(record.VersionDifferences), reason =>
            {
                Assert.False(string.IsNullOrWhiteSpace(reason.Code));
                Assert.False(string.IsNullOrWhiteSpace(reason.Detail));
                Assert.InRange(reason.Summary.Length, 1, 48);
            });
            Assert.All(record.VersionDifferences, reason =>
            {
                Assert.NotEmpty(reason.Sources);
                Assert.All(reason.Sources, source =>
                {
                    Assert.False(string.IsNullOrWhiteSpace(source.Source));
                    Assert.False(string.IsNullOrWhiteSpace(source.Value));
                });
                if (reason.Code != VersionReasonCodes.PlaceholderIgnored)
                    Assert.Equal(2, reason.Sources.Count);
            });
            if (record.NeedsAttention)
                Assert.False(string.IsNullOrWhiteSpace(record.VersionNotes));
        }

        Assert.Equal(6, records.Count(record => record.NeedsAttention));
        Assert.Equal("Metadata is not a version number", Assert.Single(records[6].AttentionReasons).Summary);
    }

    private static ProgramRecord Executable(
        string fullPath,
        string? productVersion = null,
        string? fileVersion = null,
        string? productVersionNumeric = null,
        string? fileVersionNumeric = null)
    {
        var root = Path.GetPathRoot(fullPath) ?? "";
        var relative = fullPath[root.Length..];
        var folders = (Path.GetDirectoryName(relative) ?? "").Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return new ProgramRecord
        {
            FullPath = fullPath,
            RelativePath = relative,
            FileName = Path.GetFileName(fullPath),
            Extension = ".exe",
            Kind = "Executable",
            FolderContext = folders.Length == 0 ? null : string.Join(" / ", folders.TakeLast(4)),
            ProductVersion = productVersion,
            FileVersion = fileVersion,
            ProductVersionNumeric = productVersionNumeric,
            FileVersionNumeric = fileVersionNumeric
        };
    }
}
