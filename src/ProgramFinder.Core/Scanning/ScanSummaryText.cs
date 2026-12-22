namespace ProgramFinder.Core;

public static class ScanSummaryText
{
    public static string Format(int records, int attention, int visible, string? filterText, bool scanning)
    {
        var running = scanning ? " so far" : "";
        if (string.IsNullOrWhiteSpace(filterText))
            return $"{records:N0} programs{running} · {attention:N0} need a closer look";
        return $"{visible:N0} shown of {records:N0}{running} · {attention:N0} need a closer look";
    }
}
