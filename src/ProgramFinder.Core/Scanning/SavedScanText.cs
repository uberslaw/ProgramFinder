namespace ProgramFinder.Core;

/// <summary>What has to happen before a new scan starts while a saved scan is on disk.</summary>
public sealed class NewScanCheck
{
    /// <summary>False when the new scan can start without asking: nothing is saved, or the saved scan finished.</summary>
    public bool NeedsConfirmation { get; init; }

    /// <summary>True when the saved scan is unfinished and can be carried on instead of replaced.</summary>
    public bool CanResumeInstead { get; init; }

    /// <summary>What to tell the user. Empty when nothing needs asking.</summary>
    public string Message { get; init; } = "";
}

/// <summary>
/// The words the window uses about the saved scan, and the decision on whether a new scan has to ask
/// first. They are here, not in the window, so tests can reach them.
/// </summary>
public static class SavedScanText
{
    public const string ResumeInsteadCaption = "Resume saved scan";
    public const string StartNewCaption = "Start new scan";

    /// <summary>Top level folders whose file list is saved.</summary>
    public static int ListedTopLevelFolders(ScanCheckpointState state) =>
        state.Folders.Count(folder => folder.IsTopLevel && !folder.IsRootFiles && folder.EnumerationComplete);

    /// <summary>True when the scan stopped while top level folders were still being listed.</summary>
    public static bool StoppedInStepOne(ScanCheckpointState state) =>
        state.CensusKnown && ListedTopLevelFolders(state) < state.TopLevelFolderCount;

    /// <summary>One or two sentences saying which step an unfinished scan stopped in and what it had saved.</summary>
    public static string HowFar(ScanCheckpointState state, int filesSaved)
    {
        var files = Math.Max(0, filesSaved);
        if (!state.CensusKnown)
        {
            return files == 0
                ? "It stopped before the top level folders had been counted, so nothing has been read yet."
                : $"It stopped before the top level folders had been counted. {FilesRead(files)}.";
        }

        var total = Math.Max(0, state.TopLevelFolderCount);
        var listed = Math.Min(ListedTopLevelFolders(state), total);
        if (listed < total)
        {
            var folders = total == 1
                ? "0 of 1 top level folder is already listed"
                : $"{listed:N0} of {total:N0} top level folders are already listed";
            var read = files == 0 ? "no files have been read yet" : FilesRead(files);
            return $"It stopped in step 1 of 2, listing files. {folders} and {read}.";
        }

        var all = Math.Max(state.Folders.Where(folder => folder.EnumerationComplete).Sum(folder => folder.Files.Count), files);
        var readOf = all == 1 ? $"{files:N0} of 1 file is already read" : $"{files:N0} of {all:N0} files are already read";
        if (total == 0)
            return $"It stopped in step 2 of 2, reading version info. {readOf}.";
        var finished = ScanProgressBoard.FinishedLine(ScanProgressBoard.FinishedInSavedScan(state), total);
        return $"It stopped in step 2 of 2, reading version info. {readOf} and {finished}.";
    }

    /// <summary>The question asked at start-up when the last scan did not finish.</summary>
    public static string InterruptedPrompt(ScanCheckpointState state, int filesSaved) =>
        $"A scan of {state.RootPath} was interrupted. {HowFar(state, filesSaved)} Resume it?";

    /// <summary>The question asked at start-up when the last scan finished.</summary>
    public static string FinishedPrompt(ScanCheckpointState state, int filesSaved)
    {
        var files = filesSaved == 1 ? "1 file" : $"{filesSaved:N0} files";
        var date = state.StartedAt == default ? "unknown" : state.StartedAt.ToLocalTime().ToString("dd/MM/yy");
        return $"Load the last scan of {state.RootPath}? {files}, scan date {date}.";
    }

    /// <summary>
    /// What to tell the user when saved scan files are there and this version cannot use them, or
    /// null when there is no such problem. It always says where the files are and that they are kept.
    /// </summary>
    public static string? Problem(SavedScanInfo saved) => saved.Status switch
    {
        SavedScanStatus.Unreadable =>
            "The saved scan on this PC could not be read, so it cannot be loaded or resumed. " + Kept(saved.Directory),
        SavedScanStatus.Newer =>
            $"The saved scan on this PC was written by a newer Program Finder, in saved scan format {saved.SchemaVersion:N0}. "
            + $"This version reads up to format {ScanCheckpoint.CurrentSchemaVersion:N0}, so it cannot load or resume it. Use the newer version to carry it on. "
            + Kept(saved.Directory),
        _ => null
    };

    /// <summary>Decides whether pressing Scan has to ask first, and what it asks.</summary>
    /// <param name="filesSaved">How many files the saved scan has read. Only used when it is unfinished.</param>
    public static NewScanCheck BeforeNewScan(SavedScanInfo saved, int filesSaved)
    {
        var problem = Problem(saved);
        if (problem != null)
            return new NewScanCheck { NeedsConfirmation = true, Message = problem + " Start a new scan now?" };
        if (saved.Status != SavedScanStatus.Ready || saved.State is not { Complete: false } state)
            return new NewScanCheck();
        return new NewScanCheck
        {
            NeedsConfirmation = true,
            CanResumeInstead = true,
            Message = $"An unfinished scan of {state.RootPath} is saved on this PC. {HowFar(state, filesSaved)} "
                + "A new scan replaces it, and what it saved cannot be brought back. "
                + $"To carry it on instead, choose {ResumeInsteadCaption}."
        };
    }

    /// <summary>Shown after a new scan moved unreadable saved scan files out of its way.</summary>
    public static string SetAsideNote(string folder) =>
        $"The saved scan files that could not be read were moved to {folder}. Nothing was deleted.";

    /// <summary>The activity line when a resumed scan starts, before the scanner reports anything.</summary>
    public static string Continuing(ScanCheckpointState state, int filesSaved)
    {
        var files = filesSaved == 1 ? "1 file already saved" : $"{filesSaved:N0} files already saved";
        return StoppedInStepOne(state)
            ? $"{ListedTopLevelFolders(state):N0} of {state.TopLevelFolderCount:N0} top level folders already listed, {files}. Continuing the scan."
            : $"{files}. Continuing the scan.";
    }

    /// <summary>The activity line for an unfinished saved scan that was loaded to look at.</summary>
    public static string LoadedUnfinished(ScanCheckpointState state, int filesSaved)
    {
        var files = filesSaved == 1 ? "1 file" : $"{filesSaved:N0} files";
        return StoppedInStepOne(state)
            ? $"{files} loaded from an unfinished scan that had listed {ListedTopLevelFolders(state):N0} of {state.TopLevelFolderCount:N0} top level folders. Resume it from the File menu to continue."
            : $"{files} loaded from an unfinished scan. Resume it from the File menu to continue.";
    }

    private static string FilesRead(int files) =>
        files == 1 ? "1 file is already read" : $"{files:N0} files are already read";

    private static string Kept(string directory) =>
        $"Its files have been left as they are, in {directory}. A new scan does not write over them. "
        + $"It first moves them into a new folder there, with a name that starts with {ScanCheckpoint.SetAsidePrefix.TrimEnd('-')} and ends with the date and time.";
}
