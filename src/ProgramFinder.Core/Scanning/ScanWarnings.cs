using System.Security.Principal;

namespace ProgramFinder.Core;

public static class WindowsUser
{
    public static bool IsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }
}

internal static class ScanWarnings
{
    public static List<string> ForRoot(string rootPath)
    {
        var warnings = new List<string>();
        if (WindowsUser.IsElevated() && rootPath.Length >= 2 && char.IsLetter(rootPath[0]) && rootPath[1] == ':')
        {
            warnings.Add("This scan ran elevated. Mapped drives are often hidden from elevated programs. If a drive letter looks empty, run Program Finder as the signed-in user or scan a UNC path \\\\server\\share.");
        }
        return warnings;
    }
}
