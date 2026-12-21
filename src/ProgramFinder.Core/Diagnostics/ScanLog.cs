using System.Text;

namespace ProgramFinder.Core;

public static class ScanLog
{
    /// <summary>The most skipped entries written out one per line.</summary>
    public const int SkippedLinesLimit = 200;

    public static string? TryWrite(ScanResult result)
    {
        try
        {
            Directory.CreateDirectory(ProgramFinderPaths.Logs);
            File.WriteAllText(ProgramFinderPaths.LastScanLog, Format(result), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            return ProgramFinderPaths.LastScanLog;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The text of last-scan.log for one scan.</summary>
    public static string Format(ScanResult result)
    {
        var text = new StringBuilder();
        text.Append("Started: ").AppendLine(result.StartedAt.ToString("u"));
        text.Append("Finished: ").AppendLine(result.FinishedAt.ToString("u"));
        text.Append("Root: ").AppendLine(result.RootPath);
        text.Append("Programs: ").AppendLine(result.Programs.Count.ToString());
        if (result.CensusKnown)
        {
            text.Append("Top level folders: ").AppendLine(result.TopLevelFolderCount.ToString());
            text.Append("Subfolders: ").AppendLine(result.SubfolderCount.ToString());
            text.Append("EXE: ").Append(result.ExeCount.ToString());
            text.Append(" MSI: ").Append(result.MsiCount.ToString());
            text.Append(" MSP: ").Append(result.MspCount.ToString());
            text.Append(" MSIX: ").AppendLine(result.PackageCount.ToString());
        }
        text.Append("Cancelled: ").AppendLine(result.Cancelled ? "yes" : "no");
        text.Append("Discovery errors: ").AppendLine(result.DiscoveryErrors.Count.ToString());
        foreach (var error in result.DiscoveryErrors.Take(50))
            text.AppendLine(error);
        text.Append("Skipped on purpose: ").Append(result.SkippedEntries.Count.ToString());
        if (result.SkippedEntries.Count > 0)
            text.Append(" (").Append(SkipReasonCodes.Summarize(result.SkippedEntries)).Append(')');
        text.AppendLine();
        foreach (var entry in result.SkippedEntries.Take(SkippedLinesLimit))
            text.AppendLine(entry.Describe());
        if (result.SkippedEntries.Count > SkippedLinesLimit)
            text.AppendLine($"{result.SkippedEntries.Count - SkippedLinesLimit:N0} more are not listed here. All of them are in the export.");
        var readErrors = result.Programs.Count(program => !string.IsNullOrWhiteSpace(program.ReadError));
        text.Append("File read errors: ").AppendLine(readErrors.ToString());
        foreach (var warning in result.Warnings)
            text.Append("Warning: ").AppendLine(warning);
        return text.ToString();
    }
}
