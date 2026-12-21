namespace ProgramFinder.Core;

/// <summary>
/// Reparse tags the scan knows by name. A reparse point is a marker Windows puts on a file or folder
/// that is not plain data: a link, a cloud placeholder, a deduplicated file, a DFS folder and so on.
/// </summary>
public static class ReparseTags
{
    /// <summary>A junction, or a drive mounted in a folder.</summary>
    public const uint MountPoint = 0xA0000003;
    public const uint SymbolicLink = 0xA000000C;
    /// <summary>A folder in a DFS namespace that stands for a share on some server.</summary>
    public const uint Dfs = 0x8000000A;
    /// <summary>A file stored by Windows Server Data Deduplication. It reads like any other file.</summary>
    public const uint Dedup = 0x80000013;
    public const uint AppExecutionAlias = 0x8000001B;
    public const uint Cloud = 0x9000001A;

    /// <summary>True for tags that stand for another place (Windows calls these name surrogates).</summary>
    public static bool IsLink(uint tag) => (tag & 0x20000000) != 0;
}

public enum FolderRule
{
    /// <summary>An ordinary folder, or one that is marked but is still part of the tree.</summary>
    Walk,
    /// <summary>Part of what was asked for, but able to lead back on itself, so it is entered once only.</summary>
    WalkOnce,
    /// <summary>A link to another folder. Not followed.</summary>
    SkipLink
}

/// <summary>Decides from attributes alone what the scan does with a file or folder. Nothing is opened here.</summary>
public static class ScanEntryRules
{
    /// <summary>Set on files whose contents arrive from elsewhere when they are opened or read.</summary>
    public const FileAttributes RecallOnOpen = (FileAttributes)0x40000;
    public const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;

    public const string BecameOnlineOnlyMessage =
        "Not read: this file is online-only now, and reading it would download it.";

    /// <summary>
    /// True when reading the file would fetch it from a cloud service or an archive. Windows hides the
    /// reparse point of a cloud file from most programs, so the attributes are what is checked.
    /// </summary>
    public static bool IsOnlineOnly(FileAttributes attributes) =>
        (attributes & (FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) != 0;

    /// <returns>The reason the file is left out, or null when it is read like any other file.</returns>
    public static string? SkipCodeForFile(FileAttributes attributes, uint reparseTag)
    {
        if (IsOnlineOnly(attributes))
            return SkipReasonCodes.OnlineOnly;
        if ((attributes & FileAttributes.ReparsePoint) == 0)
            return null;
        // Deduplicated files, files a cloud service keeps on this drive, file links and anything not
        // known here are read. If one cannot be read it shows in the list with the error.
        return reparseTag == ReparseTags.AppExecutionAlias ? SkipReasonCodes.AppAlias : null;
    }

    /// <param name="linkTarget">Where a junction or symbolic link points, or null when that is not known.</param>
    public static FolderRule ForFolder(FileAttributes attributes, uint reparseTag, string? linkTarget)
    {
        if ((attributes & FileAttributes.ReparsePoint) == 0)
            return FolderRule.Walk;
        if (ReparseTags.IsLink(reparseTag) || (reparseTag == 0 && linkTarget != null))
            return IsMountedDrive(linkTarget) ? FolderRule.WalkOnce : FolderRule.SkipLink;
        // A DFS folder is a link to a share, and one whose kind is unknown might be a link.
        if (reparseTag == ReparseTags.Dfs || reparseTag == 0)
            return FolderRule.WalkOnce;
        return FolderRule.Walk;
    }

    /// <summary>True when a junction's target is a whole drive, which makes it a drive mounted in a folder.</summary>
    public static bool IsMountedDrive(string? linkTarget)
    {
        if (string.IsNullOrWhiteSpace(linkTarget))
            return false;
        var target = linkTarget.Trim();
        foreach (var prefix in new[] { @"\\?\", @"\??\" })
        {
            if (target.StartsWith(prefix, StringComparison.Ordinal))
                target = target[prefix.Length..];
        }

        if (!target.StartsWith("Volume{", StringComparison.OrdinalIgnoreCase))
            return false;
        var end = target.IndexOf('}');
        return end > 0 && target[(end + 1)..].Trim('\\').Length == 0;
    }
}
