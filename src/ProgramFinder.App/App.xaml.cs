using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using ProgramFinder.Core;

namespace ProgramFinder.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += OnDispatcherException;

        if (Cli.IsRequest(e.Args))
        {
            Shutdown(Cli.Run(e.Args));
            return;
        }

        // Double-click should not leave a command window behind.
        FreeConsole();
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        ShutdownMode = ShutdownMode.OnMainWindowClose;
    }

    private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var log = AppLog.Write(e.Exception);
        MessageBox.Show(
            e.Exception.Message + Environment.NewLine + Environment.NewLine + "Log: " + log,
            "Program Finder",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeConsole();
}

internal static class AppLog
{
    public static string Write(Exception exception)
    {
        try
        {
            Directory.CreateDirectory(ProgramFinderPaths.Logs);
            File.AppendAllText(ProgramFinderPaths.AppLog, $"[{DateTimeOffset.Now:u}] {exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return ProgramFinderPaths.AppLog;
    }
}
