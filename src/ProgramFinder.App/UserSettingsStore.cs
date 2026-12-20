using System.IO;
using System.Text;
using System.Text.Json;
using ProgramFinder.Core;

namespace ProgramFinder.App;

public sealed class UserSettings
{
    public string? LastRootPath { get; set; }
    public bool IncludeExe { get; set; } = true;
    public bool IncludeMsi { get; set; } = true;
    public bool IncludeMsp { get; set; } = true;
    public bool IncludePackages { get; set; } = true;
    public bool ReadSignatures { get; set; } = true;
    public bool AskToLoadLastScan { get; set; } = true;
}

internal static class UserSettingsStore
{
    public static UserSettings Load()
    {
        try
        {
            if (!File.Exists(ProgramFinderPaths.SettingsFile))
                return new UserSettings();
            return JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(ProgramFinderPaths.SettingsFile), ScanExportWriter.JsonOptions)
                ?? new UserSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLog.Write(ex);
            return new UserSettings();
        }
    }

    public static string? Save(UserSettings settings)
    {
        try
        {
            Directory.CreateDirectory(ProgramFinderPaths.Root);
            var json = JsonSerializer.Serialize(settings, ScanExportWriter.JsonOptions);
            File.WriteAllText(ProgramFinderPaths.SettingsFile, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            var back = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(ProgramFinderPaths.SettingsFile), ScanExportWriter.JsonOptions);
            if (back == null || !string.Equals(back.LastRootPath, settings.LastRootPath, StringComparison.Ordinal))
                return "Program Finder could not confirm the saved settings on disk.";
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write(ex);
            return "Program Finder could not save settings. " + ex.Message;
        }
    }
}
