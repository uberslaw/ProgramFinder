namespace ProgramFinder.Core;

/// <summary>
/// The programs read so far. Incoming rows are appended unless that path is already in the list,
/// so a resumed scan can show the saved rows first and then keep adding without duplicates.
/// </summary>
public sealed class LiveScanList
{
    private readonly List<ProgramRecord> _records = [];
    private readonly HashSet<string> _paths = new(StringComparer.OrdinalIgnoreCase);
    private string _filter = "";
    private int _attention;
    private int _visibleMatches;

    public IReadOnlyList<ProgramRecord> Records => _records;
    public int Count => _records.Count;
    public int AttentionCount => _attention;
    public bool Scanning { get; set; }
    public string Filter
    {
        get => _filter;
        set
        {
            _filter = value ?? "";
            RecountVisible();
        }
    }

    public int VisibleCount => string.IsNullOrWhiteSpace(_filter) ? _records.Count : _visibleMatches;

    public string Summary => ScanSummaryText.Format(Count, AttentionCount, VisibleCount, _filter, Scanning);

    public void Clear()
    {
        _records.Clear();
        _paths.Clear();
        _attention = 0;
        _visibleMatches = 0;
    }

    public List<ProgramRecord> AddNew(IEnumerable<ProgramRecord> incoming)
    {
        var added = new List<ProgramRecord>();
        foreach (var record in incoming)
        {
            if (!TryAdd(record))
                continue;
            added.Add(record);
        }

        return added;
    }

    public bool TryAdd(ProgramRecord record)
    {
        var path = record.FullPath ?? "";
        if (path.Length > 0 && !_paths.Add(path))
            return false;

        _records.Add(record);
        if (record.NeedsAttention)
            _attention++;
        if (ProgramRecordFilter.Matches(record, _filter))
            _visibleMatches++;
        return true;
    }

    public void ReplaceAll(IEnumerable<ProgramRecord> records)
    {
        Clear();
        foreach (var record in records)
            TryAdd(record);
    }

    public void KeepOnly(IReadOnlyCollection<string> paths)
    {
        var keep = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
        for (var i = _records.Count - 1; i >= 0; i--)
        {
            var path = _records[i].FullPath ?? "";
            if (keep.Contains(path))
                continue;
            _records.RemoveAt(i);
            _paths.Remove(path);
        }

        RecountAttention();
        RecountVisible();
    }

    public List<ProgramRecord> Visible()
    {
        if (string.IsNullOrWhiteSpace(_filter))
            return _records.ToList();
        return _records.Where(record => ProgramRecordFilter.Matches(record, _filter)).ToList();
    }

    public static List<ProgramRecord> OrderedByRelativePath(IEnumerable<ProgramRecord> records) =>
        records.OrderBy(record => record.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();

    private void RecountAttention() =>
        _attention = _records.Count(record => record.NeedsAttention);

    private void RecountVisible()
    {
        if (string.IsNullOrWhiteSpace(_filter))
        {
            _visibleMatches = _records.Count;
            return;
        }

        _visibleMatches = _records.Count(record => ProgramRecordFilter.Matches(record, _filter));
    }
}
