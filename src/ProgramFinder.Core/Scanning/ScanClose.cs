namespace ProgramFinder.Core;

/// <summary>
/// What the window does when it is asked to close during a scan. The window itself cannot be driven
/// from tests, so the wait and the decision live here.
/// </summary>
public static class ScanClose
{
    /// <summary>How long the window waits for the scan to save and stop. The build tool force-kills after about 7.5 seconds.</summary>
    public const int WaitMilliseconds = 5000;

    /// <summary>A close during a scan never asks. The scan is cancelled, saved, and the window exits.</summary>
    public static bool AsksBeforeClosing(bool scanning) => false;

    public static bool WaitForScan(Task? scan, int milliseconds = WaitMilliseconds)
    {
        if (scan == null)
            return true;
        try
        {
            return scan.Wait(milliseconds);
        }
        catch (AggregateException)
        {
            return scan.IsCompleted;
        }
    }
}
