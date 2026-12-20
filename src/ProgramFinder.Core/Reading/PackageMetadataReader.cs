using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace ProgramFinder.Core;

internal static class PackageMetadataReader
{
    public static void Apply(ProgramRecord record)
    {
        using var archive = ZipFile.OpenRead(record.FullPath);
        var entry = Find(archive, "AppxManifest.xml") ?? Find(archive, "AppxMetadata/AppxBundleManifest.xml");
        if (entry == null)
            throw new InvalidDataException("Package manifest was not found.");
        if (entry.Length > 5 * 1024 * 1024)
            throw new InvalidDataException("Package manifest is unexpectedly large.");

        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null
        });
        var document = XDocument.Load(reader, LoadOptions.None);
        var root = document.Root ?? throw new InvalidDataException("Package manifest is empty.");
        var identity = root.Descendants().FirstOrDefault(element => element.Name.LocalName.Equals("Identity", StringComparison.OrdinalIgnoreCase));
        var identityName = Attr(identity, "Name");
        var version = Attr(identity, "Version");
        var publisher = Attr(identity, "Publisher");
        var architecture = Attr(identity, "ProcessorArchitecture");

        record.PackageIdentity ??= identityName;
        record.ProductVersion ??= version;
        record.PackagePublisher ??= publisher;
        record.PublisherDisplayName ??= Literal(root, "PublisherDisplayName") ?? EvidenceText.CommonName(publisher);
        record.ProductName ??= Literal(root, "DisplayName") ?? identityName;
        record.Architecture ??= MapArchitecture(architecture);
    }

    private static ZipArchiveEntry? Find(ZipArchive archive, string name) =>
        archive.Entries.FirstOrDefault(entry =>
            entry.FullName.Replace('\\', '/').Equals(name, StringComparison.OrdinalIgnoreCase));

    private static string? Attr(XElement? element, string name) =>
        EvidenceText.Clean(element?.Attributes().FirstOrDefault(attribute =>
            attribute.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value);

    private static string? Literal(XElement root, string localName)
    {
        foreach (var element in root.Descendants().Where(element => element.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase)))
        {
            var text = EvidenceText.Clean(element.Value);
            if (text == null || text.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
                continue;
            return text;
        }
        return null;
    }

    private static string? MapArchitecture(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Equals("neutral", StringComparison.OrdinalIgnoreCase))
            return null;
        if (value.Equals("x64", StringComparison.OrdinalIgnoreCase))
            return "x64";
        if (value.Equals("x86", StringComparison.OrdinalIgnoreCase))
            return "x86";
        if (value.Equals("arm64", StringComparison.OrdinalIgnoreCase))
            return "ARM64";
        if (value.Equals("arm", StringComparison.OrdinalIgnoreCase))
            return "ARM";
        return value;
    }
}
