namespace ProgramFinder.Core;

public static class ProgramRecordFinisher
{
    /// <param name="scannedAt">
    /// When the file was scanned, for a record that is being finished again later. Leave null during a scan.
    /// </param>
    public static void Finish(ProgramRecord record, DateTimeOffset? scannedAt = null)
    {
        record.Publisher = First(record.Manufacturer, record.PublisherDisplayName, record.CompanyName, record.Signer);
        VersionAssessment.Apply(record);
        record.DisplayName = FileFacts.ChooseDisplayName(record);
        record.SearchQueries = AiBriefBuilder.Queries(record);
        record.AiBrief = AiBriefBuilder.Build(record, scannedAt);
    }

    /// <summary>
    /// Makes a record read from a pack or a saved scan safe to use. Lists that were missing or null
    /// become empty. A record assessed under older flagging rules is assessed again from the raw values
    /// it carries, so it gets reasons and the current meaning of NeedsAttention.
    /// </summary>
    public static void Refresh(ProgramRecord record, DateTimeOffset? scannedAt = null)
    {
        record.FullPath ??= "";
        record.RelativePath ??= "";
        record.FileName ??= "";
        record.Extension ??= "";
        record.Evidence = Clean(record.Evidence);
        record.SearchQueries = Clean(record.SearchQueries);
        record.AttentionReasons = Clean(record.AttentionReasons);
        record.VersionDifferences = Clean(record.VersionDifferences);
        foreach (var reason in record.AttentionReasons.Concat(record.VersionDifferences))
        {
            reason.Code ??= "";
            reason.Summary ??= "";
            reason.Detail ??= "";
            reason.Sources = Clean(reason.Sources);
        }

        if (record.AssessmentVersion < VersionAssessment.CurrentRules)
            Reassess(record, scannedAt);
    }

    private static void Reassess(ProgramRecord record, DateTimeOffset? scannedAt)
    {
        var before = new
        {
            record.Publisher,
            record.DisplayName,
            record.BestVersion,
            record.BestVersionSource,
            record.BestVersionConfidence,
            record.VersionDisagreement,
            record.VersionNotes,
            record.NeedsAttention,
            record.Evidence,
            record.SearchQueries,
            record.AiBrief
        };

        Finish(record, scannedAt);
        if (string.Equals(before.BestVersion ?? "", record.BestVersion ?? "", StringComparison.OrdinalIgnoreCase))
            return;

        // The record does not carry the values its version came from, so the saved result stands.
        record.Publisher = before.Publisher;
        record.DisplayName = before.DisplayName;
        record.BestVersion = before.BestVersion;
        record.BestVersionSource = before.BestVersionSource;
        record.BestVersionConfidence = before.BestVersionConfidence;
        record.VersionDisagreement = before.VersionDisagreement;
        record.VersionNotes = before.VersionNotes;
        record.NeedsAttention = before.NeedsAttention;
        record.Evidence = before.Evidence;
        record.SearchQueries = before.SearchQueries;
        record.AiBrief = before.AiBrief;
        record.AssessmentVersion = 0;
        record.VersionDifferences = [];
        record.AttentionReasons = [];
        if (!before.NeedsAttention)
            return;
        var notes = EvidenceText.Clean(before.VersionNotes);
        record.AttentionReasons.Add(new VersionReason
        {
            Code = VersionReasonCodes.FlaggedByOlderVersion,
            Summary = notes ?? "Flagged by an older version",
            Detail = "An older version of Program Finder flagged this file, and the saved record does not hold enough to work out why again."
                + (notes == null ? "" : " Its note was: " + notes)
        });
    }

    private static List<T> Clean<T>(List<T>? items) where T : class
    {
        if (items == null)
            return [];
        items.RemoveAll(item => item == null);
        return items;
    }

    private static string? First(params string?[] values) =>
        values.Select(EvidenceText.Clean).FirstOrDefault(value => value != null);
}
