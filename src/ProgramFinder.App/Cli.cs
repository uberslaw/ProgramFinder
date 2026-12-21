using System.IO;
using ProgramFinder.Core;

namespace ProgramFinder.App;

internal static class Cli
{
    public static bool IsRequest(string[] args)
    {
        if (args.Length == 0)
            return false;
        return args[0] is "--scan" or "-scan" or "/scan" or "--help" or "-h" or "/?" or "-?";
    }

    public static int Run(string[] args)
    {
            if (args.Any(arg => arg is "--help" or "-h" or "/?" or "-?"))
            {
                WriteLine(Help);
                return 0;
            }

            var scanAt = IndexOf(args, "--scan", "-scan", "/scan");
            if (scanAt < 0 || scanAt + 1 >= args.Length || args[scanAt + 1].StartsWith('-'))
            {
                WriteLine("Tell Program Finder which folder to scan.");
                WriteLine("ProgramFinder --scan \\\\server\\share\\Software --out C:\\Temp\\programs.json");
                return 2;
            }

            var outAt = IndexOf(args, "--out", "-out", "/out");
            if (outAt < 0 || outAt + 1 >= args.Length || args[outAt + 1].StartsWith('-'))
            {
                WriteLine("Tell Program Finder where to write the JSON pack with --out.");
                return 2;
            }

            var root = args[scanAt + 1];
            var outPath = args[outAt + 1];
            if (Directory.Exists(outPath))
            {
                WriteLine("--out needs a file name, not a folder.");
                return 2;
            }

            var extensions = ScanRequest.DefaultExtensions.ToList();
            var extensionsAt = IndexOf(args, "--extensions", "-extensions");
            if (extensionsAt >= 0)
            {
                if (extensionsAt + 1 >= args.Length)
                {
                    WriteLine("--extensions needs a list such as exe,msi,msp,msix.");
                    return 2;
                }
                if (!TryParseExtensions(args[extensionsAt + 1], out extensions, out var error))
                {
                    WriteLine(error ?? "Could not read --extensions.");
                    return 2;
                }
            }

            using var cancel = new CancellationTokenSource();
            try
            {
                Console.CancelKeyPress += (_, eventArgs) =>
                {
                    eventArgs.Cancel = true;
                    cancel.Cancel();
                };
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException)
            {
            }

            WriteLine($"Scanning {root}");
            WriteLine("This stays running until the JSON file is written. A large share can take a long time.");
            WriteLine($"Output: {Path.GetFullPath(outPath)}");

            var scanner = new SoftwareFileScanner();
            var progress = new LiveProgress();
            ScanResult result;
            try
            {
                result = scanner.ScanAsync(new ScanRequest
                {
                    RootPath = root,
                    ReadSignatures = !args.Any(arg => arg.Equals("--no-signatures", StringComparison.OrdinalIgnoreCase)),
                    Extensions = extensions
                }, progress, onRecord: null, cancel.Token).GetAwaiter().GetResult();
            }
            catch (Exception ex) when (ex is ArgumentException or DirectoryNotFoundException or IOException or InvalidOperationException)
            {
                WriteLine(ex.Message);
                return 2;
            }
            catch (Exception ex)
            {
                var log = AppLog.Write(ex);
                WriteLine(ex.Message);
                WriteLine("Log: " + log);
                return 1;
            }

            var export = new ScanExport
            {
                RootPath = result.RootPath,
                StartedAt = result.StartedAt,
                FinishedAt = result.FinishedAt,
                Cancelled = result.Cancelled,
                ReadSignatures = result.ReadSignatures,
                Extensions = result.Extensions,
                Warnings = result.Warnings,
                DiscoveryErrors = result.DiscoveryErrors,
                SkippedEntries = result.SkippedEntries,
                CensusKnown = result.CensusKnown,
                TopLevelFolderCount = result.TopLevelFolderCount,
                SubfolderCount = result.SubfolderCount,
                ExeCount = result.ExeCount,
                MsiCount = result.MsiCount,
                MspCount = result.MspCount,
                PackageCount = result.PackageCount,
                TotalScanned = result.Programs.Count,
                Programs = result.Programs.ToList()
            };

            try
            {
                ScanExportWriter.WriteVerified(outPath, export);
            }
            catch (Exception ex)
            {
                var log = AppLog.Write(ex);
                WriteLine(ex.Message);
                WriteLine("Log: " + log);
                return 1;
            }

            ScanLog.TryWrite(result);
            if (result.CensusKnown)
            {
                WriteLine(ScanStatus.FoldersFound(result.TopLevelFolderCount));
                WriteLine(ScanStatus.Totals(result.SubfolderCount, result.MsiCount, result.ExeCount, result.MspCount, result.PackageCount, complete: true));
            }
            WriteLine($"Wrote {export.ProgramCount} programs to {Path.GetFullPath(outPath)}");
            var leftOut = ScanProgressBoard.LeftOutBanner(result.DiscoveryErrors.Count, result.SkippedEntries);
            if (leftOut != null)
                WriteLine(leftOut);
            if (result.Cancelled)
                return 3;
            return 0;
    }

    private static bool TryParseExtensions(string text, out List<string> extensions, out string? error)
    {
        extensions = [];
        foreach (var token in text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (token.Trim().TrimStart('.').ToLowerInvariant())
            {
                case "exe":
                    extensions.Add(".exe");
                    break;
                case "msi":
                    extensions.Add(".msi");
                    break;
                case "msp":
                    extensions.Add(".msp");
                    break;
                case "msix":
                case "appx":
                case "package":
                case "packages":
                    extensions.Add(".msix");
                    extensions.Add(".appx");
                    extensions.Add(".msixbundle");
                    extensions.Add(".appxbundle");
                    break;
                default:
                    error = $"Unknown file type '{token}'. Use exe, msi, msp, or msix.";
                    return false;
            }
        }

        error = extensions.Count == 0 ? "Choose at least one file type." : null;
        return error == null;
    }

    private static int IndexOf(string[] args, params string[] names)
    {
        for (var index = 0; index < args.Length; index++)
        {
            if (names.Any(name => args[index].Equals(name, StringComparison.OrdinalIgnoreCase)))
                return index;
        }
        return -1;
    }

    private sealed class LiveProgress : IProgress<ScanProgress>
    {
        private string? _last;

        public void Report(ScanProgress value)
        {
            if (string.IsNullOrWhiteSpace(value.Message) || value.Message == _last)
                return;
            _last = value.Message;
            WriteLine(value.Message);
        }
    }

    private static void WriteLine(string? text)
    {
        try
        {
            Console.WriteLine(text);
            Console.Out.Flush();
        }
        catch (IOException) { }
    }

    private const string Help =
        """
        Program Finder

        Scan a folder for executables and installer packages, read version evidence, and write an AI lookup pack.

        ProgramFinder --scan \\server\share\Software --out C:\Temp\programs.json
        ProgramFinder --scan D:\Software --out programs.json --no-signatures
        ProgramFinder --scan D:\Software --out programs.json --extensions exe,msi

        --scan <folder>     Folder or a single file to read
        --out <file>        JSON pack to write
        --no-signatures     Skip Authenticode signer reads
        --extensions <list> exe, msi, msp, msix (default is all of these)
        --help              Show this help

        The app only reads files. It does not install or launch them.
        Run it as the user who can see the share. An elevated window often cannot see mapped drives.
        Logs: %LOCALAPPDATA%\ProgramFinder\logs
        """;
}
