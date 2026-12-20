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
        Assert.True(record.VersionDisagreement);
        Assert.True(record.NeedsAttention);
        Assert.Contains("unused default", record.VersionNotes, StringComparison.OrdinalIgnoreCase);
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
        Assert.Contains("No version found", record.VersionNotes, StringComparison.Ordinal);
        Assert.True(record.NeedsAttention);
        Assert.Contains(@"D:\Software\setup.exe", record.AiBrief, StringComparison.Ordinal);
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
        Assert.True(record.VersionDisagreement);
        Assert.Contains("11.0.126.57004", record.AiBrief, StringComparison.Ordinal);
        Assert.Contains(".NET 11.0.1", record.AiBrief, StringComparison.Ordinal);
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
    }
}
