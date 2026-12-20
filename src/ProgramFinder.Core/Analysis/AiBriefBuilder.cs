using System.Text;

namespace ProgramFinder.Core;

internal static class AiBriefBuilder
{
    public static List<string> Queries(ProgramRecord record)
    {
        var queries = new List<string>();
        var name = record.DisplayName;
        var stem = Path.GetFileNameWithoutExtension(record.FileName);
        var publisher = Short(record.Publisher);
        var named = !string.IsNullOrWhiteSpace(name) && !string.Equals(name, stem, StringComparison.OrdinalIgnoreCase);

        if (named && !string.IsNullOrWhiteSpace(record.BestVersion))
            queries.Add(Join(name, record.BestVersion, publisher));
        else if (!string.IsNullOrWhiteSpace(record.BestVersion) && !string.IsNullOrWhiteSpace(stem))
            queries.Add(Join(stem, record.BestVersion));

        if (named)
            queries.Add(Join(name, publisher));

        if (!string.IsNullOrWhiteSpace(record.FileName))
            queries.Add(record.FileName);
        if (!string.IsNullOrWhiteSpace(record.DownloadUrl))
            queries.Add(record.DownloadUrl);

        return queries
            .Where(query => !string.IsNullOrWhiteSpace(query))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToList();
    }

    /// <param name="scannedAt">When the file was scanned, if that was not just now. Used to judge the signer certificate.</param>
    public static string Build(ProgramRecord record, DateTimeOffset? scannedAt = null)
    {
        var brief = new StringBuilder();
        brief.AppendLine("Program Finder evidence card");
        brief.AppendLine("Extracted from the file and its path. This is not a confirmed catalog entry.");
        Break(brief);
        Line(brief, "File name", record.FileName);
        Line(brief, "Path", record.FullPath);
        Line(brief, "Relative path", record.RelativePath);
        Line(brief, "Folder context", record.FolderContext);
        Line(brief, "Kind", record.Kind);
        Line(brief, "Role", record.Role);
        if (record.SizeBytes is long size)
            Line(brief, "Size", EvidenceText.FormatSize(size));
        Line(brief, "Modified (file system, not a release date)", EvidenceText.Utc(record.ModifiedUtc));
        Line(brief, "Created (file system, can change when copied)", EvidenceText.Utc(record.CreatedUtc));
        Break(brief);
        Line(brief, "Product name", record.ProductName);
        Line(brief, "Description", record.FileDescription);
        Line(brief, "Publisher", record.Publisher);
        Line(brief, "Manufacturer", record.Manufacturer);
        Line(brief, "Company (version resource)", record.CompanyName);
        Line(brief, "Product version (from file)", record.ProductVersion);
        Line(brief, "File version (from file)", record.FileVersion);
        Line(brief, "Original file name", record.OriginalFileName);
        Line(brief, "Internal name", record.InternalName);
        Line(brief, "Architecture", record.Architecture);
        Line(brief, "Subsystem", record.PeSubsystem);
        Line(brief, "PE linker timestamp (not a release date)", EvidenceText.Utc(record.PeLinkerTimestampUtc));
        Line(brief, "Language", record.Language);
        Line(brief, "Copyright", record.Copyright);
        Line(brief, "Comments", Trim(record.Comments, 300));
        if (record.IsPreRelease == true)
            brief.AppendLine("Pre-release flag: set in the version resource.");
        if (record.IsPatched == true)
            brief.AppendLine("Patched flag: set in the version resource. The file may have been modified after it was built.");
        Line(brief, "Private build", record.PrivateBuild);
        Line(brief, "Special build", record.SpecialBuild);
        Break(brief);
        Line(brief, "Signed", record.IsSigned switch
        {
            true => "yes, embedded Authenticode signature",
            false => "no embedded Authenticode signature (catalog signatures are not checked)",
            _ => null
        });
        Line(brief, "Signer", record.Signer);
        Line(brief, "Signer subject", record.SignerSubject);
        Line(brief, "Signer thumbprint", record.SignerThumbprint);
        Line(brief, "Signer certificate valid through", EvidenceText.Utc(record.SignerNotAfterUtc));
        if (record.SignerNotAfterUtc is DateTimeOffset expiry && expiry < (scannedAt ?? DateTimeOffset.UtcNow))
            brief.AppendLine("Signer certificate was expired at the time of the scan.");
        Line(brief, "Signature read error", record.SignatureError);
        Break(brief);
        Line(brief, "Product code", record.ProductCode);
        Line(brief, "Upgrade code", record.UpgradeCode);
        Line(brief, "Package code", record.PackageCode);
        Line(brief, "Package identity", record.PackageIdentity);
        Line(brief, "Package publisher", record.PackagePublisher);
        if (record.PackageProperties != null)
        {
            foreach (var pair in record.PackageProperties.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (pair.Key.Contains("URL", StringComparison.OrdinalIgnoreCase))
                    Line(brief, "Package URL (" + pair.Key + ")", pair.Value);
            }
        }
        Line(brief, "Download URL (Mark of the Web)", record.DownloadUrl);
        Line(brief, "Mark of the Web zone", record.ZoneName ?? (record.ZoneId?.ToString()));
        Line(brief, "Read error", record.ReadError);
        Break(brief);
        Line(brief, "Chosen version", record.BestVersion);
        Line(brief, "Chosen version source", record.BestVersionSource);
        Line(brief, "Confidence", record.BestVersionConfidence);
        if (record.AttentionReasons.Count > 0)
        {
            brief.AppendLine("Needs a closer look: yes");
            Reasons(brief, record.AttentionReasons);
        }
        else
        {
            brief.AppendLine("Needs a closer look: no");
        }

        if (record.VersionDifferences.Count > 0)
        {
            brief.AppendLine("Differences between sources (for information, these do not put the version in doubt):");
            Reasons(brief, record.VersionDifferences);
        }

        if (record.Evidence.Count > 0)
        {
            brief.AppendLine("Other version evidence:");
            foreach (var item in record.Evidence.OrderByDescending(item => item.Score))
            {
                brief.Append("- ").Append(item.Source).Append(": ").Append(item.Value).Append(" (").Append(item.Confidence).Append(')');
                if (!string.IsNullOrWhiteSpace(item.Detail))
                    brief.Append(". ").Append(item.Detail);
                brief.AppendLine();
            }
        }
        else
        {
            brief.AppendLine("No version evidence was found in the file metadata or the path.");
        }

        if (record.SearchQueries.Count > 0)
        {
            brief.AppendLine();
            brief.AppendLine("Suggested web searches:");
            for (var index = 0; index < record.SearchQueries.Count; index++)
            {
                var search = string.Concat(index + 1, ". ", record.SearchQueries[index]);
                brief.AppendLine(search);
            }
        }

        brief.AppendLine();
        brief.AppendLine("Confirm online:");
        brief.AppendLine("- Vendor and official product name");
        brief.AppendLine("- Whether the chosen version matches a published release");
        brief.AppendLine("- Release date and a source URL");
        brief.AppendLine("- Which value to trust if the evidence conflicts");
        brief.AppendLine();
        brief.AppendLine("File system dates are not release dates. No file hash was calculated.");
        return brief.ToString().TrimEnd();
    }

    private static void Reasons(StringBuilder brief, List<VersionReason> reasons)
    {
        foreach (var reason in reasons)
            brief.Append("- ").Append(reason.Detail).Append(" [").Append(reason.Code).AppendLine("]");
    }

    private static void Break(StringBuilder brief)
    {
        if (brief.Length > 0 && !brief.ToString().EndsWith("\n\n", StringComparison.Ordinal))
            brief.AppendLine();
    }

    private static void Line(StringBuilder brief, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            brief.Append(label).Append(": ").AppendLine(value.Trim());
    }

    private static string? Short(string? value)
    {
        var cleaned = EvidenceText.Clean(value);
        return cleaned is { Length: > 80 } ? null : cleaned;
    }

    private static string? Trim(string? value, int max)
    {
        var cleaned = EvidenceText.Clean(value);
        if (cleaned == null || cleaned.Length <= max)
            return cleaned;
        return cleaned[..max] + "...";
    }

    private static string Join(params string?[] parts) =>
        string.Join(' ', parts.Where(part => !string.IsNullOrWhiteSpace(part)).Select(part => part!.Trim()));
}
