namespace ProgramFinder.Core;

internal static class FileFacts
{
    private static readonly HashSet<string> SkipDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin",
        "System Volume Information",
        "node_modules",
        ".git",
        ".svn",
        "@Recycle",
        "#recycle"
    };

    private static readonly HashSet<string> GenericNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "setup", "installer", "install", "installation", "application", "program", "app",
        "windows installer", "installshield", "setup launcher", "bootstrapper", "self-extractor",
        "setup bootstrapper", "installer package"
    };

    public static bool SkipDirectory(string? name) =>
        !string.IsNullOrWhiteSpace(name) && SkipDirectoryNames.Contains(name);

    public static string KindFor(string? extension) => extension?.ToLowerInvariant() switch
    {
        ".exe" => "Executable",
        ".msi" => "Windows Installer",
        ".msp" => "Installer patch",
        ".msix" or ".appx" => "MSIX package",
        ".msixbundle" or ".appxbundle" => "MSIX bundle",
        _ => "File"
    };

    public static string RoleFor(string? fileName, string? extension)
    {
        var name = fileName?.ToLowerInvariant() ?? "";
        var ext = extension?.ToLowerInvariant() ?? "";
        if (ext == ".msp" || name.Contains("hotfix", StringComparison.Ordinal))
            return "Patch";
        if (name.Contains("uninst", StringComparison.Ordinal) || name.Contains("uninstall", StringComparison.Ordinal))
            return "Uninstaller";
        if (name.Contains("redist", StringComparison.Ordinal) || name.Contains("vcredist", StringComparison.Ordinal) || name.Contains("runtime", StringComparison.Ordinal))
            return "Runtime";
        if (name.Contains("update", StringComparison.Ordinal) || name.Contains("patch", StringComparison.Ordinal))
            return "Update";
        if (ext is ".msi" or ".msix" or ".appx" or ".msixbundle" or ".appxbundle")
            return "Installer package";
        if (name.Contains("setup", StringComparison.Ordinal) || name.Contains("install", StringComparison.Ordinal))
            return "Installer";
        return ext == ".exe" ? "Executable" : "Package";
    }

    public static string? FolderContext(string? relativePath)
    {
        var directory = Path.GetDirectoryName(relativePath);
        if (string.IsNullOrWhiteSpace(directory) || directory == ".")
            return null;
        var parts = directory.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? null : string.Join(" / ", parts.TakeLast(4));
    }

    public static string? ArchitectureFromName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return null;
        var name = fileName.ToLowerInvariant();
        if (name.Contains("arm64", StringComparison.Ordinal))
            return "ARM64";
        if (name.Contains("x64", StringComparison.Ordinal) || name.Contains("win64", StringComparison.Ordinal) || name.Contains("amd64", StringComparison.Ordinal) || name.Contains("64-bit", StringComparison.Ordinal))
            return "x64";
        if (name.Contains("x86", StringComparison.Ordinal) || name.Contains("win32", StringComparison.Ordinal) || name.Contains("32-bit", StringComparison.Ordinal))
            return "x86";
        if (name.Contains("arm", StringComparison.Ordinal))
            return "ARM";
        return null;
    }

    public static string ChooseDisplayName(ProgramRecord record)
    {
        foreach (var candidate in new[] { record.ProductName, record.FileDescription, record.PackageIdentity })
        {
            if (!IsGeneric(candidate))
                return candidate!.Trim();
        }
        var stem = Path.GetFileNameWithoutExtension(record.FileName);
        return string.IsNullOrWhiteSpace(stem) ? record.FileName : stem;
    }

    public static bool IsGeneric(string? name)
    {
        var cleaned = CleanName(name);
        return cleaned == null || GenericNames.Contains(cleaned);
    }

    private static string? CleanName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        var filtered = new string(name.Where(character => character is not '®' and not '™').ToArray());
        var collapsed = string.Join(' ', filtered.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        collapsed = collapsed.Trim().TrimEnd('.');
        return collapsed.Length == 0 ? null : collapsed;
    }
}
