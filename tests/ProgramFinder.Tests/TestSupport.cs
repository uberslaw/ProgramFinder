using ProgramFinder.Core;

namespace ProgramFinder.Tests;

internal static class TestSupport
{
    public static string CreateFolder()
    {
        var path = Path.Combine(Path.GetTempPath(), "program-finder-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    public static void DeleteFolder(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static Task<ScanResult> Scan(string root) =>
        new SoftwareFileScanner().ScanAsync(new ScanRequest
        {
            RootPath = root,
            ReadSignatures = false,
            MaxDegreeOfParallelism = 2
        }, progress: null, onRecord: null, CancellationToken.None);
}
