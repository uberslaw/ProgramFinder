using System.Text;

namespace ProgramFinder.Core;

public static class ScanLog
{
    public static string? TryWrite(ScanResult result)
    {
        try
        {
            Directory.CreateDirectory(ProgramFinderPaths.Logs);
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
            var readErrors = result.Programs.Count(program => !string.IsNullOrWhiteSpace(program.ReadError));
            text.Append("File read errors: ").AppendLine(readErrors.ToString());
            foreach (var warning in result.Warnings)
                text.Append("Warning: ").AppendLine(warning);
            File.WriteAllText(ProgramFinderPaths.LastScanLog, text.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            return ProgramFinderPaths.LastScanLog;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
