namespace ProgramFinder.Core;

/// <summary>A file or folder the scan found and left out on purpose, with the reason.</summary>
public sealed class SkippedEntry
{
    public const string FileKind = "file";
    public const string FolderKind = "folder";

    public string Path { get; set; } = "";

    /// <summary><see cref="FileKind"/> or <see cref="FolderKind"/>.</summary>
    public string Kind { get; set; } = "";

    /// <summary>One of <see cref="SkipReasonCodes"/>.</summary>
    public string Code { get; set; } = "";

    public string Reason { get; set; } = "";

    /// <summary>Where a link points, when that could be read.</summary>
    public string? Target { get; set; }

    /// <summary>One line for the log and the command line: the path, then the reason.</summary>
    public string Describe() =>
        string.IsNullOrWhiteSpace(Target)
            ? $"{Path}: [{Code}] {Reason}"
            : $"{Path}: [{Code}] {Reason} It points to {Target}";
}

/// <summary>Why the scan leaves a file or folder out. Each code appears in the export and the log.</summary>
public static class SkipReasonCodes
{
    /// <summary>A file whose contents are not stored where it is listed. Reading it would download it.</summary>
    public const string OnlineOnly = "online-only";

    /// <summary>An app execution alias: a pointer to a Store app with no program file behind it.</summary>
    public const string AppAlias = "app-alias";

    /// <summary>A junction or symbolic link to another folder.</summary>
    public const string FolderLink = "folder-link";

    /// <summary>A folder that is the same place as one already in the scan.</summary>
    public const string FolderRepeat = "folder-repeat";

    public const string TooManyLinkedFoldersReason =
        "More linked folders sit inside one another here than a real share has, which looks like a loop, so this one was not followed.";

    public static IReadOnlyList<string> All { get; } = [OnlineOnly, AppAlias, FolderLink, FolderRepeat];

    public static string Reason(string code) => code switch
    {
        OnlineOnly => "Online-only file. Its contents are kept in the cloud or in an archive, and reading them would download the file.",
        AppAlias => "App execution alias. It starts a Store app and holds no program of its own to read.",
        FolderLink => "Link to another folder (a junction or a symbolic link). Links are not followed, because one can loop or lead outside the scan folder.",
        FolderRepeat => "This folder is the same place as a folder already in this scan, so it was not read a second time.",
        _ => "Left out of the scan."
    };

    /// <summary>The count of each kind in plain words, such as "3 links to other folders, 1 online-only file".</summary>
    public static string Summarize(IEnumerable<SkippedEntry> entries)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in entries)
            counts[entry.Code] = counts.GetValueOrDefault(entry.Code) + 1;
        var parts = new List<string>();
        foreach (var code in All)
        {
            if (counts.Remove(code, out var count))
                parts.Add(Counted(code, count));
        }

        var other = counts.Values.Sum();
        if (other > 0)
            parts.Add(other == 1 ? "1 other" : $"{other:N0} others");
        return string.Join(", ", parts);
    }

    /// <summary>The words shown for a total, during a scan and after it.</summary>
    public static string CountLine(int count, bool running)
    {
        if (count <= 0)
            return "";
        var text = count == 1 ? "1 file or folder skipped on purpose" : $"{count:N0} files or folders skipped on purpose";
        return running ? text + " so far" : text;
    }

    private static string Counted(string code, int count) => code switch
    {
        OnlineOnly => count == 1 ? "1 online-only file" : $"{count:N0} online-only files",
        AppAlias => count == 1 ? "1 app execution alias" : $"{count:N0} app execution aliases",
        FolderLink => count == 1 ? "1 link to another folder" : $"{count:N0} links to other folders",
        FolderRepeat => count == 1 ? "1 repeated folder" : $"{count:N0} repeated folders",
        _ => count.ToString("N0")
    };
}
