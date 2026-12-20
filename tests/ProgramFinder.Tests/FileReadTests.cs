using System.IO.Compression;
using ProgramFinder.Core;

namespace ProgramFinder.Tests;

public class FileReadTests
{
    [Fact]
    public void Signed_executable_exposes_version_and_signer()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        Assert.True(File.Exists(path), "dotnet.exe was not in Program Files.");

        var record = FileMetadataReader.Read(path, Path.GetDirectoryName(path)!, readSignatures: true);

        Assert.False(string.IsNullOrWhiteSpace(record.BestVersion));
        Assert.Equal("PE ProductVersion", record.BestVersionSource);
        Assert.Equal("high", record.BestVersionConfidence);
        Assert.Equal(true, record.IsSigned);
        Assert.False(string.IsNullOrWhiteSpace(record.Signer));
        Assert.Contains("Microsoft", record.SignerSubject, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(record.Architecture, new[] { "x64", "x86", "ARM64" });
        Assert.Contains(path, record.AiBrief, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not a confirmed catalog entry", record.AiBrief, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Msix_manifest_version_is_read()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var path = Path.Combine(root, "Contoso.Widget.msix");
            WritePackage(path, """
                <?xml version="1.0" encoding="utf-8"?>
                <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10">
                  <Identity Name="Contoso.Widget" Version="8.2.0.0" Publisher="CN=Contoso, O=Contoso, C=US" ProcessorArchitecture="x64" />
                  <Properties>
                    <DisplayName>Contoso Widget</DisplayName>
                    <PublisherDisplayName>Contoso</PublisherDisplayName>
                  </Properties>
                </Package>
                """);

            var record = FileMetadataReader.Read(path, root, readSignatures: false);

            Assert.Equal("8.2.0.0", record.BestVersion);
            Assert.Equal("MSIX Identity Version", record.BestVersionSource);
            Assert.Equal("high", record.BestVersionConfidence);
            Assert.Equal("Contoso Widget", record.DisplayName);
            Assert.Equal("Contoso", record.Publisher);
            Assert.Equal("x64", record.Architecture);
            Assert.Equal("Contoso.Widget", record.PackageIdentity);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public void Resource_display_name_falls_back_to_identity()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var path = Path.Combine(root, "widget.msix");
            WritePackage(path, """
                <?xml version="1.0" encoding="utf-8"?>
                <Package>
                  <Identity Name="Contoso.Widget" Version="1.4.0.0" Publisher="CN=Contoso" />
                  <Properties>
                    <DisplayName>ms-resource:AppDisplayName</DisplayName>
                  </Properties>
                </Package>
                """);

            var record = FileMetadataReader.Read(path, root, readSignatures: false);

            Assert.Equal("Contoso.Widget", record.ProductName);
            Assert.Equal("1.4.0.0", record.BestVersion);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    [Fact]
    public void Mark_of_the_web_keeps_the_path_and_drops_the_query()
    {
        var root = TestSupport.CreateFolder();
        try
        {
            var path = Path.Combine(root, "ContosoSetup-3.2.1-x64.exe");
            File.WriteAllBytes(path, [0x4D, 0x5A, 0x00, 0x00]);
            File.WriteAllText(path + ":Zone.Identifier",
                "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://example.contoso/releases/1.2.3/app.exe?sig=secret\r\n");

            var record = FileMetadataReader.Read(path, root, readSignatures: false);

            Assert.Equal("3.2.1", record.BestVersion);
            Assert.Equal("x64", record.Architecture);
            Assert.Equal(3, record.ZoneId);
            Assert.Equal("Internet", record.ZoneName);
            Assert.DoesNotContain("secret", record.DownloadUrl, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("https://example.contoso/releases/1.2.3/app.exe", record.DownloadUrl, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("query removed", record.DownloadUrl, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            TestSupport.DeleteFolder(root);
        }
    }

    private static void WritePackage(string path, string manifest)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        var entry = archive.CreateEntry("AppxManifest.xml");
        using var writer = new StreamWriter(entry.Open());
        writer.Write(manifest);
    }
}
