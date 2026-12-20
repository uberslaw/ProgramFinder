namespace ProgramFinder.Core;

public static class ProgramFinderPaths
{
    public static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ProgramFinder");

    public static string Logs => Path.Combine(Root, "logs");
    public static string Resume => Path.Combine(Root, "resume");
    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string AppLog => Path.Combine(Logs, "app.log");
    public static string LastScanLog => Path.Combine(Logs, "last-scan.log");
}
