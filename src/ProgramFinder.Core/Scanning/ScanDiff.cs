namespace ProgramFinder.Core;

public sealed class ScanDifference
{
    public List<ProgramRecord> Added { get; init; } = [];
    public List<ProgramRecord> Missing { get; init; } = [];
    public List<ProgramRecord> Changed { get; init; } = [];
}

public static class ScanDiff
{
    public static ScanDifference Compare(IReadOnlyList<ProgramRecord>? earlier, IReadOnlyList<ProgramRecord>? later)
    {
        var before = Index(earlier);
        var after = Index(later);
        var added = new List<ProgramRecord>();
        var missing = new List<ProgramRecord>();
        var changed = new List<ProgramRecord>();

        foreach (var (key, record) in after)
        {
            if (!before.TryGetValue(key, out var previous))
            {
                record.ChangeLabel = "Added";
                added.Add(record);
                continue;
            }

            if (IsSame(previous, record))
                continue;

            record.ChangeLabel = DescribeChange(previous, record);
            changed.Add(record);
        }

        foreach (var (key, record) in before)
        {
            if (after.ContainsKey(key))
                continue;
            record.ChangeLabel = "Missing";
            missing.Add(record);
        }

        added.Sort(ComparePath);
        missing.Sort(ComparePath);
        changed.Sort(ComparePath);
        return new ScanDifference
        {
            Added = added,
            Missing = missing,
            Changed = changed
        };
    }

    private static Dictionary<string, ProgramRecord> Index(IReadOnlyList<ProgramRecord>? programs)
    {
        var map = new Dictionary<string, ProgramRecord>(StringComparer.OrdinalIgnoreCase);
        if (programs == null)
            return map;
        foreach (var record in programs)
        {
            var key = Key(record);
            if (key.Length == 0 || map.ContainsKey(key))
                continue;
            map.Add(key, record);
        }
        return map;
    }

    private static string Key(ProgramRecord record)
    {
        if (!string.IsNullOrWhiteSpace(record.FullPath))
            return record.FullPath.Trim();
        return record.RelativePath?.Trim() ?? "";
    }

    private static bool IsSame(ProgramRecord earlier, ProgramRecord later) =>
        earlier.SizeBytes == later.SizeBytes
        && earlier.ModifiedUtc == later.ModifiedUtc
        && string.Equals(Norm(earlier.BestVersion), Norm(later.BestVersion), StringComparison.OrdinalIgnoreCase);

    private static string DescribeChange(ProgramRecord earlier, ProgramRecord later)
    {
        var from = Norm(earlier.BestVersion);
        var to = Norm(later.BestVersion);
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
            return "Changed";
        var fromText = from.Length == 0 ? "no version" : from;
        var toText = to.Length == 0 ? "no version" : to;
        return $"Changed {fromText} to {toText}";
    }

    private static string Norm(string? value) => value?.Trim() ?? "";

    private static int ComparePath(ProgramRecord left, ProgramRecord right) =>
        string.Compare(left.RelativePath, right.RelativePath, StringComparison.OrdinalIgnoreCase);
}
