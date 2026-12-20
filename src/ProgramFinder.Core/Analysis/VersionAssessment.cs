namespace ProgramFinder.Core;

internal static class VersionAssessment
{
    /// <summary>
    /// Version 2 added reason codes and stopped counting sources that differ by design as a problem.
    /// </summary>
    public const int CurrentRules = 2;

    private const string FileNameSource = "File name";
    private const string FileNameNumberSource = "File name number";
    private const string OriginalFileNameSource = "Original file name";
    private const string ProductNameSource = "Product name";
    private const string FolderNameSource = "Folder name";
    private const string FileVersionSource = "PE FileVersion";
    private const string ProductNumberSource = "PE product version number";
    private const string FileNumberSource = "PE file version number";

    public static void Apply(ProgramRecord record)
    {
        var evidence = Collect(record);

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
        }
        else
        {
            record.BestVersion = Versions.Token(best.Value) ?? best.Value.Trim();
            record.BestVersionSource = best.Source;
            record.BestVersionConfidence = Confidence(best);
        }

        var attention = Attention(record, evidence, best);
        record.AttentionReasons = attention;
        record.VersionDifferences = Differences(evidence, best);
        record.VersionDisagreement = attention.Any(reason => reason.Code == VersionReasonCodes.ConflictingGuesses);
        record.NeedsAttention = attention.Count > 0;
        record.VersionNotes = Notes(attention, record.VersionDifferences);
        record.AssessmentVersion = CurrentRules;
    }

    private static List<VersionEvidence> Collect(ProgramRecord record)
    {
        var evidence = new List<VersionEvidence>();
        AddMetadata(evidence, record.ProductVersion, MetadataSource(record), MetadataScore(record));
        AddMetadata(evidence, record.ProductVersionNumeric, ProductNumberSource, 74);
        AddMetadata(evidence, record.FileVersion, FileVersionSource, 68);
        AddMetadata(evidence, record.FileVersionNumeric, FileNumberSource, 60);

        var filePreferred = FileNameHints.PreferredDottedVersion(record.FileName);
        if (filePreferred != null)
            Add(evidence, FileNameSource, filePreferred, 55, "Taken from the installer file name.");

        foreach (var extra in FileNameHints.DottedVersions(record.FileName))
        {
            if (filePreferred != null && Versions.Same(extra, filePreferred))
                continue;
            Add(evidence, FileNameSource, extra, 40, "Another version token in the file name.");
        }

        if (filePreferred == null)
        {
            var token = FileNameHints.TrailingNumberToken(record.FileName);
            if (token != null)
                Add(evidence, FileNameNumberSource, token, 18, "Undotted number in the file name. Often a build or a year, not a confirmed version.");
        }

        var original = FileNameHints.PreferredDottedVersion(record.OriginalFileName);
        if (original != null && (filePreferred == null || !Versions.Same(original, filePreferred)))
            Add(evidence, OriginalFileNameSource, original, 52, "Taken from the PE original file name.");

        var embedded = FileNameHints.PreferredDottedVersion(record.ProductName);
        if (embedded != null)
            Add(evidence, ProductNameSource, embedded, 42, "A version was embedded in the product name.");

        var folderText = string.Join(' ', new[] { record.FolderContext, Path.GetDirectoryName(record.RelativePath) }.Where(value => !string.IsNullOrWhiteSpace(value)));
        var folderVersion = FileNameHints.PreferredDottedVersion(folderText);
        if (folderVersion != null)
            Add(evidence, FolderNameSource, folderVersion, 48, "Taken from a parent folder name.");

        var redundantNumbers = evidence
            .Where(item => item.Source.Contains("number", StringComparison.OrdinalIgnoreCase)
                && evidence.Any(other => !ReferenceEquals(other, item) && other.Score >= item.Score && Versions.Same(other.Value, item.Value)))
            .ToList();
        foreach (var redundant in redundantNumbers)
            evidence.Remove(redundant);

        return evidence;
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

    /// <summary>
    /// The reasons the chosen version is in doubt. A source that merely differs from the file's own
    /// metadata is never one of them. Those go to <see cref="Differences"/>.
    /// </summary>
    private static List<VersionReason> Attention(ProgramRecord record, List<VersionEvidence> evidence, VersionEvidence? best)
    {
        var reasons = new List<VersionReason>();
        var readError = EvidenceText.Clean(record.ReadError);
        if (readError != null)
        {
            reasons.Add(Reason(
                VersionReasonCodes.ReadError,
                "Could not read all of the file",
                "Reading this file failed or was incomplete, so evidence may be missing: " + readError,
                ("Read error", readError)));
        }

        if (best == null)
        {
            reasons.Add(Reason(
                VersionReasonCodes.NoVersion,
                "No version found",
                "No version was found in the file metadata, the file name, or the folder path."));
            return reasons;
        }

        var bestToken = Versions.Token(best.Value) ?? best.Value.Trim();
        if (Versions.IsUnusedDefault(best.Value))
        {
            var placeholders = evidence.Where(item => Versions.Same(item.Value, best.Value)).ToList();
            reasons.Add(new VersionReason
            {
                Code = VersionReasonCodes.PlaceholderVersion,
                Summary = $"Placeholder version {bestToken}",
                Detail = $"The only version found is {bestToken}, from {string.Join(" and ", placeholders.Select(item => item.Source).Distinct())}. That value is a common unused default, so it may not be the real version.",
                Sources = placeholders.Select(item => new VersionReasonSource { Source = item.Source, Value = item.Value }).ToList()
            });
        }
        else if (record.BestVersionConfidence is "low" or "weak")
        {
            reasons.Add(LowConfidence(best, bestToken));
        }

        // With no usable version in the file itself, nothing settles which name is right.
        if (IsNameSource(best.Source) && IsComparable(best))
        {
            var rivals = evidence
                .Where(item => !ReferenceEquals(item, best) && IsNameSource(item.Source) && IsComparable(item) && !Versions.Agree(item.Value, best.Value))
                .ToList();
            if (rivals.Count > 0)
            {
                var all = new List<VersionEvidence> { best };
                all.AddRange(rivals);
                var said = string.Join(", ", all.Select(item => $"{Lower(item.Source)} says {Versions.Token(item.Value)}"));
                reasons.Add(new VersionReason
                {
                    Code = VersionReasonCodes.ConflictingGuesses,
                    Summary = "Names disagree: " + string.Join(" vs ", all.Select(item => Versions.Token(item.Value)).Distinct()),
                    Detail = $"The file has no usable version of its own, and the names around it disagree: {said}. {bestToken} was chosen, but either could be right.",
                    Sources = all.Select(item => new VersionReasonSource { Source = item.Source, Value = item.Value }).ToList()
                });
            }
        }

        return reasons;
    }

    private static VersionReason LowConfidence(VersionEvidence best, string bestToken)
    {
        if (IsMetadataSource(best.Source))
        {
            return Reason(
                VersionReasonCodes.LowConfidence,
                "Metadata is not a version number",
                $"{best.Source} is \"{best.Value}\", which is not a dotted numeric version, and nothing better was found.",
                (best.Source, best.Value));
        }

        var detail = best.Source switch
        {
            FolderNameSource => $"The file has no usable version of its own. {bestToken} comes from a parent folder name, which may describe another product, an SDK, or a framework.",
            FileNameNumberSource => $"The file has no usable version of its own. {bestToken} is an undotted number in the file name, which is often a build number or a year.",
            ProductNameSource => $"The file has no usable version of its own. {bestToken} was found inside the product name.",
            OriginalFileNameSource => $"The file has no usable version of its own. {bestToken} was found inside the PE original file name.",
            _ => $"The file has no usable version of its own. {bestToken} comes from {Lower(best.Source)}."
        };
        return Reason(VersionReasonCodes.LowConfidence, $"Guessed from {Lower(best.Source)}", detail, (best.Source, best.Value));
    }

    /// <summary>
    /// Sources that differ from the chosen version. These are normal: a folder often carries an SDK
    /// version, FileVersion and ProductVersion are numbered separately, and the numeric PE version
    /// often carries a later build. They are kept so a renamed or mislabelled installer can be spotted.
    /// </summary>
    private static List<VersionReason> Differences(List<VersionEvidence> evidence, VersionEvidence? best)
    {
        var reasons = new List<VersionReason>();
        if (best == null)
            return reasons;

        // Name against name with no metadata to settle it is an attention reason, not a note.
        if (IsComparable(best) && !IsNameSource(best.Source))
        {
            var chosen = Versions.Token(best.Value);
            foreach (var item in evidence.OrderBy(item => DifferenceOrder(item.Source)))
            {
                if (ReferenceEquals(item, best) || !IsComparable(item) || Versions.Agree(item.Value, best.Value))
                    continue;
                reasons.Add(Difference(item, best, Versions.Token(item.Value)!, chosen!));
            }
        }

        // When the chosen version is itself a placeholder, the attention reason already says so.
        if (Versions.IsUnusedDefault(best.Value))
            return reasons;

        var placeholders = evidence
            .Where(item => IsMetadataSource(item.Source) && Versions.IsUnusedDefault(item.Value))
            .GroupBy(item => Versions.Token(item.Value)!);
        foreach (var group in placeholders)
        {
            var sources = group.ToList();
            reasons.Add(new VersionReason
            {
                Code = VersionReasonCodes.PlaceholderIgnored,
                Summary = $"Placeholder {group.Key} ignored",
                Detail = $"{string.Join(" and ", sources.Select(item => item.Source))} {(sources.Count == 1 ? "is" : "are")} {group.Key}, a common unused default, so that value was not chosen.",
                Sources = sources.Select(item => new VersionReasonSource { Source = item.Source, Value = item.Value }).ToList()
            });
        }

        return reasons;
    }

    private static VersionReason Difference(VersionEvidence item, VersionEvidence best, string said, string chosen)
    {
        var (code, summary, detail) = item.Source switch
        {
            FileNameSource => (
                VersionReasonCodes.FileNameDiffers,
                $"File name says {said}",
                $"The file name says {said}, but {best.Source} says {chosen}. Worth checking if the file may have been renamed or is not the release its name claims."),
            OriginalFileNameSource => (
                VersionReasonCodes.OriginalFileNameDiffers,
                $"Original file name says {said}",
                $"The PE original file name says {said}, but {best.Source} says {chosen}."),
            ProductNameSource => (
                VersionReasonCodes.ProductNameDiffers,
                $"Product name says {said}",
                $"The product name mentions {said}, but {best.Source} says {chosen}. Some installers number their metadata differently from the product."),
            FolderNameSource => (
                VersionReasonCodes.FolderNameDiffers,
                $"Folder name says {said}",
                $"A parent folder name contains {said}, but {best.Source} says {chosen}. Folder names often carry an SDK, framework, or component version, not this file's."),
            FileVersionSource => (
                VersionReasonCodes.FileVersionDiffers,
                $"FileVersion says {said}",
                $"PE FileVersion says {said}, but {best.Source} says {chosen}. File and product versions are often numbered separately."),
            ProductNumberSource or FileNumberSource => (
                VersionReasonCodes.NumericVersionDiffers,
                $"Numeric version says {said}",
                $"The {item.Source} is {said}, but {best.Source} says {chosen}. The numeric field often carries a later build or revision."),
            _ => (
                VersionReasonCodes.VersionDiffers,
                $"{item.Source} says {said}",
                $"{item.Source} says {said}, but {best.Source} says {chosen}.")
        };
        return Reason(code, summary, detail, (item.Source, item.Value), (best.Source, best.Value));
    }

    private static int DifferenceOrder(string source) => source switch
    {
        FileNameSource => 0,
        OriginalFileNameSource => 1,
        ProductNameSource => 2,
        FolderNameSource => 3,
        FileVersionSource => 4,
        _ => 5
    };

    private static string? Notes(List<VersionReason> attention, List<VersionReason> differences)
    {
        var parts = new List<string>();
        if (attention.Count > 0)
            parts.Add(string.Join("; ", attention.Select(reason => reason.Summary)));
        if (differences.Count > 0)
            parts.Add("Info: " + string.Join("; ", differences.Select(reason => reason.Summary)));
        return parts.Count == 0 ? null : string.Join(". ", parts);
    }

    private static VersionReason Reason(string code, string summary, string detail, params (string Source, string Value)[] sources) => new()
    {
        Code = code,
        Summary = summary,
        Detail = detail,
        Sources = sources.Select(pair => new VersionReasonSource { Source = pair.Source, Value = pair.Value }).ToList()
    };

    /// <summary>A dotted numeric version that is not an unused default.</summary>
    private static bool IsComparable(VersionEvidence item) =>
        Versions.LooksLikeVersion(item.Value) && !Versions.IsUnusedDefault(item.Value);

    private static bool IsNameSource(string source) =>
        source is FileNameSource or OriginalFileNameSource or ProductNameSource or FolderNameSource;

    private static bool IsMetadataSource(string source) =>
        source is "MSI ProductVersion" or "MSIX Identity Version" || source.StartsWith("PE ", StringComparison.Ordinal);

    private static string Lower(string source) =>
        source.StartsWith("PE ", StringComparison.Ordinal) || source.StartsWith("MSI", StringComparison.Ordinal)
            ? source
            : char.ToLowerInvariant(source[0]) + source[1..];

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
