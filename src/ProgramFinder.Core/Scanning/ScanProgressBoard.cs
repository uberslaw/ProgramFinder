namespace ProgramFinder.Core;

/// <summary>The lines the scan screen shows while a scan runs.</summary>
public sealed class ScanProgressLines
{
    /// <summary>Top level folders finished out of the total, and which step the scan is in.</summary>
    public string Folders { get; init; } = "";

    /// <summary>The folder being worked on, shortened in the middle.</summary>
    public string CurrentFolder { get; init; } = "";

    /// <summary>The time estimate, or words saying there is none yet.</summary>
    public string Remaining { get; init; } = "";

    /// <summary>The running count of folders that could not be read.</summary>
    public string Unreadable { get; init; } = "";
}

/// <summary>
/// Turns the scanner's progress numbers into the lines on the scan screen. It holds the time estimate,
/// so one board lasts for one scan.
/// </summary>
public sealed class ScanProgressBoard
{
    /// <summary>The longest folder path shown before the middle is cut out.</summary>
    public const int CurrentFolderLength = 96;

    public const string EstimatingText = "Estimating time remaining…";

    private const int MinimumFoldersListed = 3;
    private const int MinimumFilesRead = 20;

    private readonly ScanEta _eta = new();
    private string _remaining = "";

    public void Reset()
    {
        _eta.Reset();
        _remaining = "";
    }

    /// <param name="activeElapsed">Working time of the scan, with paused time left out.</param>
    /// <param name="paused">While true the estimate is left as it was.</param>
    public ScanProgressLines Update(ScanProgress progress, TimeSpan activeElapsed, bool paused)
    {
        if (!paused)
            _remaining = RemainingLine(progress, activeElapsed);
        return new ScanProgressLines
        {
            Folders = FoldersLine(progress),
            CurrentFolder = CurrentFolderLine(progress),
            Remaining = _remaining,
            Unreadable = UnreadableLine(progress.UnreadableCount, running: true)
        };
    }

    public static string FinishedLine(int finished, int total)
    {
        if (total <= 0)
            return "";
        finished = Math.Clamp(finished, 0, total);
        return total == 1
            ? $"{finished:N0} of 1 top level folder finished"
            : $"{finished:N0} of {total:N0} top level folders finished";
    }

    /// <summary>
    /// Top level folders a saved scan had finished: the ones whose files were all read, and the ones
    /// that were listed and hold nothing to read.
    /// </summary>
    public static int FinishedInSavedScan(ScanCheckpointState state)
    {
        var finished = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in state.CompletedFolderPaths)
        {
            if (!string.IsNullOrWhiteSpace(path))
                finished.Add(path);
        }

        foreach (var folder in state.Folders)
        {
            if (!folder.IsTopLevel || folder.IsRootFiles || string.IsNullOrWhiteSpace(folder.Path))
                continue;
            if (folder.ReadComplete || (folder.EnumerationComplete && folder.Files.Count == 0))
                finished.Add(folder.Path);
        }

        return state.TopLevelFolderCount > 0 ? Math.Min(finished.Count, state.TopLevelFolderCount) : finished.Count;
    }

    public static string FoldersLine(ScanProgress progress)
    {
        var total = progress.TopLevelFolderCount;
        switch (progress.Phase)
        {
            case "Enumerating":
                if (total <= 0)
                    return "Step 1 of 2: listing files";
                var listed = Math.Clamp(progress.TopLevelFoldersListed, 0, total);
                return $"{FinishedLine(progress.TopLevelFoldersFinished, total)} · Step 1 of 2: listing files ({listed:N0} of {total:N0} folders listed)";
            case "Reading":
                var files = progress.Total > 0
                    ? $"{Math.Clamp(progress.Read, 0, progress.Total):N0} of {progress.Total:N0} {(progress.Total == 1 ? "file" : "files")}"
                    : "";
                // No top level folders: the files sit in the scan folder itself, so only the step is shown.
                if (total <= 0)
                    return files.Length == 0 ? "" : $"Step 2 of 2: reading version info ({files})";
                return files.Length == 0
                    ? FinishedLine(progress.TopLevelFoldersFinished, total)
                    : $"{FinishedLine(progress.TopLevelFoldersFinished, total)} · Step 2 of 2: reading version info ({files})";
            case "Finished":
                return FinishedLine(progress.TopLevelFoldersFinished, total);
            default:
                // Still listing the root, so the total is not known yet.
                return "";
        }
    }

    public static string CurrentFolderLine(ScanProgress progress)
    {
        if (progress.Phase == "Finished" || string.IsNullOrWhiteSpace(progress.CurrentFolderPath))
            return "";
        var text = "Scanning now: " + PathText.ShortenMiddle(progress.CurrentFolderPath, CurrentFolderLength);
        if (progress.Phase == "Reading" && progress.CurrentFolderIsRoot && progress.TopLevelFolderCount > 0)
            text += " (files directly in this folder)";
        return text;
    }

    /// <param name="running">True during a scan, when the count can still grow.</param>
    public static string UnreadableLine(int count, bool running)
    {
        if (count <= 0)
            return running ? "No folders have been unreadable so far" : "";
        var text = count == 1 ? "1 folder could not be read" : $"{count:N0} folders could not be read";
        return running ? text + " so far" : text;
    }

    private string RemainingLine(ScanProgress progress, TimeSpan activeElapsed)
    {
        switch (progress.Phase)
        {
            case "Enumerating" when progress.TopLevelFolderCount > 0:
            {
                var left = _eta.Observe("Enumerating", activeElapsed, progress.TopLevelFoldersListed, progress.TopLevelFolderCount, MinimumFoldersListed);
                var words = ScanEta.Describe(left);
                return words == null
                    ? EstimatingText
                    : $"{Capital(words)} to finish listing files. Reading time is not known yet";
            }
            case "Reading" when progress.Total > 0:
            {
                var left = _eta.Observe("Reading", activeElapsed, progress.Read, progress.Total, MinimumFilesRead);
                var words = ScanEta.Describe(left);
                return words == null ? EstimatingText : $"{Capital(words)} remaining";
            }
            case "Finished":
                _eta.Reset();
                return "";
            default:
                return EstimatingText;
        }
    }

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];
}
