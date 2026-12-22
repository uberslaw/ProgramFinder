namespace ProgramFinder.Core;

public static class ProgramRecordFilter
{
    public static bool Matches(ProgramRecord record, string? filterText)
    {
        var query = filterText?.Trim() ?? "";
        if (query.Length == 0)
            return true;
        return Has(record.DisplayName, query)
            || Has(record.FileName, query)
            || Has(record.RelativePath, query)
            || Has(record.FullPath, query)
            || Has(record.Publisher, query)
            || Has(record.BestVersion, query)
            || Has(record.ProductName, query)
            || Has(record.Signer, query)
            || Has(record.VersionNotes, query)
            || HasReasonCode(record.AttentionReasons, query)
            || HasReasonCode(record.VersionDifferences, query)
            || Has(record.ChangeLabel, query);
    }

    private static bool HasReasonCode(List<VersionReason>? reasons, string query)
    {
        if (reasons == null)
            return false;
        foreach (var reason in reasons)
        {
            if (Has(reason.Code, query))
                return true;
        }

        return false;
    }

    private static bool Has(string? value, string query) =>
        value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
}
