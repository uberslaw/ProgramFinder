using System.Collections.Concurrent;
using ProgramFinder.Core;

namespace ProgramFinder.Tests;

/// <summary>
/// A saved scan that an earlier build wrote, copied into a temporary folder next to a copy of the
/// folder it was scanning.
///
/// The folders under SavedScans each hold the state.json and programs.jsonl an earlier build left
/// when its scan was stopped part way: the number is the build (906735d, 6024dad, f5cea73), then the
/// step it was in, then how it was stopped. The three step1-cancel ones hold totals that are too
/// high, because those builds counted the folder that was still being listed.
///
/// The scanned folder was a small tree of real programs, listed in tree.txt, and every path was
/// rewritten to D:\Software\Installers. Here the same tree is built from small stand-in files and the
/// paths are rewritten to match. So a file read before the stop keeps the product name of the real
/// program, and a file read by a test has none.
/// </summary>
internal sealed class SavedScanFixture : IDisposable
{
    private const string SavedRoot = @"D:\Software\Installers";
    private readonly string _folder;

    private SavedScanFixture(string folder, string root, string store)
    {
        _folder = folder;
        Root = root;
        Store = store;
    }

    public string Root { get; }

    public string Store { get; }

    public string StatePath => Path.Combine(Store, ScanCheckpoint.LegacyStateFileName);

    public string TempStatePath => StatePath + ".tmp";

    public string ProgramsPath => ScanCheckpoint.ProgramsPath(Store);

    /// <param name="name">A folder under SavedScans, or null for the tree with nothing saved.</param>
    public static SavedScanFixture Open(string? name = null)
    {
        var folder = TestSupport.CreateFolder();
        // The scanner saves full paths, and a temporary folder can be given in its short form.
        var root = Path.GetFullPath(Path.Combine(folder, "Installers"));
        var store = Path.Combine(folder, "store");
        Directory.CreateDirectory(store);
        var source = Path.Combine(AppContext.BaseDirectory, "SavedScans");
        foreach (var line in File.ReadAllLines(Path.Combine(source, "tree.txt")))
        {
            var relative = line.Trim();
            if (relative.Length == 0)
                continue;
            var path = Path.Combine(root, relative);
            if (relative.EndsWith('\\'))
            {
                Directory.CreateDirectory(path);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, [0x4D, 0x5A, 0x00, 0x00]);
        }

        if (name != null)
        {
            foreach (var file in new[] { ScanCheckpoint.LegacyStateFileName, ScanCheckpoint.LegacyProgramsFileName })
            {
                var text = File.ReadAllText(Path.Combine(source, name, file));
                Assert.DoesNotContain("Users", text, StringComparison.OrdinalIgnoreCase);
                File.WriteAllText(Path.Combine(store, file), text.Replace(Escaped(SavedRoot), Escaped(root), StringComparison.Ordinal));
            }
        }

        return new SavedScanFixture(folder, root, store);
    }

    public Task<ScanResult> FullScan() =>
        new SoftwareFileScanner().ScanAsync(new ScanRequest
        {
            RootPath = Root,
            ReadSignatures = false,
            MaxDegreeOfParallelism = 2
        }, progress: null, onRecord: null, CancellationToken.None);

    /// <summary>Does what the window does for Resume: load, open for appending, scan, flush.</summary>
    public async Task<ResumedScan> Resume(Action<ScanProgress>? onProgress = null)
    {
        var before = ScanCheckpoint.TryLoad(Store);
        Assert.NotNull(before);
        var checkpoint = ScanCheckpoint.OpenAppending(before, Store);
        var readNow = new ConcurrentQueue<ProgramRecord>();
        var updates = new ConcurrentQueue<ScanProgress>();
        ScanResult result;
        try
        {
            result = await new SoftwareFileScanner().ScanAsync(
                new ScanRequest
                {
                    RootPath = before.State.RootPath,
                    ReadSignatures = before.State.ReadSignatures,
                    Extensions = before.State.Extensions,
                    MaxDegreeOfParallelism = 2
                },
                new InlineProgress(update =>
                {
                    updates.Enqueue(update);
                    onProgress?.Invoke(update);
                }),
                readNow.Enqueue,
                CancellationToken.None,
                resume: checkpoint.ToResume(),
                checkpoint: checkpoint);
            checkpoint.Flush();
        }
        finally
        {
            checkpoint.Dispose();
        }

        var after = ScanCheckpoint.TryLoad(Store);
        Assert.NotNull(after);
        return new ResumedScan(before, result, readNow.ToList(), updates.ToList(), after);
    }

    public void Dispose() => TestSupport.DeleteFolder(_folder);

    private static string Escaped(string path) => path.Replace(@"\", @"\\", StringComparison.Ordinal);
}

/// <param name="Before">The saved scan as it loaded.</param>
/// <param name="ReadNow">The records handed over while the resumed scan ran.</param>
/// <param name="After">The saved scan as it loads once the resumed scan has ended.</param>
internal sealed record ResumedScan(
    ScanCheckpointSnapshot Before,
    ScanResult Result,
    List<ProgramRecord> ReadNow,
    List<ScanProgress> Updates,
    ScanCheckpointSnapshot After)
{
    /// <summary>What the window's list holds: the saved rows, then every row that arrived during the scan.</summary>
    public List<ProgramRecord> Rows => Before.Programs.Concat(ReadNow).ToList();
}

/// <summary>Reports on the thread that made the report, so a test can stop a scan at an exact point.</summary>
internal sealed class InlineProgress(Action<ScanProgress> action) : IProgress<ScanProgress>
{
    public void Report(ScanProgress value) => action(value);
}
