namespace ProgramFinder.Core;

public static class ProgramRecordFinisher
{
    public static void Finish(ProgramRecord record)
    {
        record.Publisher = First(record.Manufacturer, record.PublisherDisplayName, record.CompanyName, record.Signer);
        VersionAssessment.Apply(record);
        record.DisplayName = FileFacts.ChooseDisplayName(record);
        record.SearchQueries = AiBriefBuilder.Queries(record);
        record.AiBrief = AiBriefBuilder.Build(record);
    }

    private static string? First(params string?[] values) =>
        values.Select(EvidenceText.Clean).FirstOrDefault(value => value != null);
}
