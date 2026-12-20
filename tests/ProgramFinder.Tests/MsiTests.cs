using ProgramFinder.Core;

namespace ProgramFinder.Tests;

public class MsiTests
{
    [Fact]
    public void Installed_package_exposes_its_msi_version()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Installer");
        Assert.True(Directory.Exists(folder), "The Windows Installer cache was not found.");

        ProgramRecord? found = null;
        foreach (var candidate in Directory.EnumerateFiles(folder)
            .Where(path => Path.GetExtension(path).Equals(".msi", StringComparison.OrdinalIgnoreCase))
            .Take(12))
        {
            var record = FileMetadataReader.Read(candidate, folder, readSignatures: false);
            if (string.IsNullOrWhiteSpace(record.ReadError) && !string.IsNullOrWhiteSpace(record.ProductVersion))
            {
                found = record;
                break;
            }
        }

        Assert.NotNull(found);
        Assert.False(string.IsNullOrWhiteSpace(found.ProductName));
        Assert.False(string.IsNullOrWhiteSpace(found.BestVersion));
        Assert.Equal("MSI ProductVersion", found.BestVersionSource);
        Assert.Contains(found.ProductVersion!, found.AiBrief, StringComparison.Ordinal);
        Assert.Equal("high", found.BestVersionConfidence);
        Assert.Contains(found.FullPath, found.AiBrief, StringComparison.OrdinalIgnoreCase);
    }
}
