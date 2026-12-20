namespace ProgramFinder.Core;

internal static class VersionAssessment
{
    public static void Apply(ProgramRecord record)
    {
        var evidence = new List<VersionEvidence>();
        AddMetadata(evidence, record.ProductVersion, MetadataSource(record), MetadataScore(record));
        AddMetadata(evidence, record.ProductVersionNumeric, "PE product version number", 74);
        AddMetadata(evidence, record.FileVersion, "PE FileVersion", 68);
        AddMetadata(evidence, record.FileVersionNumeric, "PE file version number", 60);

        var filePreferred = FileNameHints.PreferredDottedVersion(record.FileName);
        if (filePreferred != null)
            Add(evidence, "File name", filePreferred, 55, "Taken from the installer file name.");

        foreach (var extra in FileNameHints.DottedVersions(record.FileName))
        {
            if (filePreferred != null && Versions.Same(extra, filePreferred))
                continue;
            Add(evidence, "File name", extra, 40, "Another version token in the file name.");
        }

        if (filePreferred == null)
        {
            var token = FileNameHints.TrailingNumberToken(record.FileName);
            if (token != null)
                Add(evidence, "File name number", token, 18, "Undotted number in the file name. Often a build or a year, not a confirmed version.");
        }

        var original = FileNameHints.PreferredDottedVersion(record.OriginalFileName);
        if (original != null && (filePreferred == null || !Versions.Same(original, filePreferred)))
            Add(evidence, "Original file name", original, 52, "Taken from the PE original file name.");

        var embedded = FileNameHints.PreferredDottedVersion(record.ProductName);
        if (embedded != null)
            Add(evidence, "Product name", embedded, 42, "A version was embedded in the product name.");

        var folderText = string.Join(' ', new[] { record.FolderContext, Path.GetDirectoryName(record.RelativePath) }.Where(value => !string.IsNullOrWhiteSpace(value)));
        var folderVersion = FileNameHints.PreferredDottedVersion(folderText);
        if (folderVersion != null)
            Add(evidence, "Folder name", folderVersion, 48, "Taken from a parent folder name.");

        var redundantNumbers = evidence
            .Where(item => item.Source.Contains("number", StringComparison.OrdinalIgnoreCase)
                && evidence.Any(other => !ReferenceEquals(other, item) && other.Score >= item.Score && Versions.Same(other.Value, item.Value)))
            .ToList();
        foreach (var redundant in redundantNumbers)
            evidence.Remove(redundant);

        VersionEvidence? best = null;
        foreach (var item in evidence)
        {
            if (best == null || item.Score > best.Score)
                best = item;
        }

        record.Evidence = evidence;
        if (best == null)
        {
            record.BestVersion = null;
            record.BestVersionSource = null;
            record.BestVersionConfidence = "none";
            record.VersionDisagreement = false;
        }
        else
        {
            record.BestVersion = Versions.Token(best.Value) ?? best.Value.Trim();
            record.BestVersionSource = best.Source;
            record.BestVersionConfidence = Confidence(best);
            record.VersionDisagreement = Disagrees(evidence);
        }

        record.VersionNotes = Notes(record, evidence);
        record.NeedsAttention =
            !string.IsNullOrWhiteSpace(record.ReadError)
            || record.VersionDisagreement
            || string.IsNullOrWhiteSpace(record.BestVersion)
            || record.BestVersionConfidence is "low" or "weak" or "none"
            || Versions.IsUnusedDefault(record.BestVersion);
    }

    private static void AddMetadata(List<VersionEvidence> evidence, string? value, string source, int score)
    {
        var cleaned = EvidenceText.Clean(value);
        if (cleaned == null)
            return;
        if (evidence.Any(item => item.Source == source && Versions.Same(item.Value, cleaned)))
            return;
        if (Versions.IsUnusedDefault(cleaned))
            Add(evidence, source, cleaned, Math.Min(score, 32), "This value is a common unused default in version resources.");
        else if (!Versions.LooksLikeVersion(cleaned))
            Add(evidence, source, cleaned, Math.Min(score, 36), "The metadata is present but is not a dotted numeric version.");
        else
            Add(evidence, source, cleaned, score, null);
    }

    private static void Add(List<VersionEvidence> evidence, string source, string value, int score, string? detail)
    {
        if (evidence.Any(item => item.Source == source && Versions.Same(item.Value, value) && item.Score >= score))
            return;
        var confidence = Versions.IsUnusedDefault(value)
            ? "low"
            : score >= 80 ? "high"
            : score >= 55 ? "medium"
            : score >= 40 ? "low"
            : "weak";
        evidence.Add(new VersionEvidence
        {
            Source = source,
            Value = value,
            Score = score,
            Confidence = confidence,
            Detail = detail
        });
    }

    private static string Confidence(VersionEvidence best)
    {
        if (Versions.IsUnusedDefault(best.Value))
            return "low";
        return best.Score >= 80 ? "high"
            : best.Score >= 55 ? "medium"
            : best.Score >= 40 ? "low"
            : "weak";
    }

    private static bool Disagrees(List<VersionEvidence> evidence)
    {
        var comparable = evidence.Where(item => item.Score >= 30 && Versions.LooksLikeVersion(item.Value)).ToList();
        if (!comparable.Any(item => item.Score >= 48))
            return false;
        for (var left = 0; left < comparable.Count; left++)
        {
            for (var right = left + 1; right < comparable.Count; right++)
            {
                if (!Versions.Same(comparable[left].Value, comparable[right].Value))
                    return true;
            }
        }
        return false;
    }

    private static string? Notes(ProgramRecord record, List<VersionEvidence> evidence)
    {
        var notes = new List<string>();
        if (!string.IsNullOrWhiteSpace(record.ReadError))
            notes.Add("Could not read metadata.");
        if (string.IsNullOrWhiteSpace(record.BestVersion))
            notes.Add("No version found in the file metadata or the path.");
        else if (record.VersionDisagreement)
            notes.Add("Version evidence does not all agree.");

        var unused = evidence.Where(item => Versions.IsUnusedDefault(item.Value)).ToList();
        if (unused.Count > 0 && Versions.IsUnusedDefault(record.BestVersion))
            notes.Add($"Metadata version looks like an unused default ({record.BestVersion}).");
        else if (unused.Count > 0)
            notes.Add("A metadata version looks like an unused default and was not chosen.");

        return notes.Count == 0 ? null : string.Join(' ', notes);
    }

    private static string MetadataSource(ProgramRecord record) => record.Kind switch
    {
        "Windows Installer" or "Installer patch" => "MSI ProductVersion",
        "MSIX package" or "MSIX bundle" => "MSIX Identity Version",
        _ => "PE ProductVersion"
    };

    private static int MetadataScore(ProgramRecord record) => record.Kind switch
    {
        "Windows Installer" or "Installer patch" or "MSIX package" or "MSIX bundle" => 100,
        _ => 80
    };
}
