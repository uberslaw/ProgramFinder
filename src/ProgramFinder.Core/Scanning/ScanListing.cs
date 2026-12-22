using System.Text;
using System.Text.Json;

namespace ProgramFinder.Core;

/// <summary>A folder still to list, with how many unidentified linked folders lie above it.</summary>
public sealed class ScanListingPending
{
    public string Path { get; set; } = "";
    public int Hops { get; set; }
}

/// <summary>
/// How far listing had got inside one top level folder, or among the files in the scan folder.
/// Built by replaying <c>listing.jsonl</c>.
/// </summary>
public sealed class ScanListingProgress
{
    public string TopLevelPath { get; set; } = "";
    public int RootHops { get; set; }
    public bool IsRootFiles { get; set; }
    public int Subfolders { get; set; }
    public int Exe { get; set; }
    public int Msi { get; set; }
    public int Msp { get; set; }
    public int Packages { get; set; }
    public List<string> Files { get; set; } = [];
    public List<string> ListedDirectories { get; set; } = [];
    public List<ScanListingPending> Pending { get; set; } = [];
    public string? ListingDirectory { get; set; }
    public int ListingHops { get; set; }
    /// <summary>Directories that had been entered and not yet marked listed when the scan stopped.</summary>
    public List<ScanListingPending> ListingDirectories { get; set; } = [];
    public List<string> KnownFolders { get; set; } = [];
    public List<string> EnteredIdentities { get; set; } = [];
}

internal sealed class ScanListingEvent
{
    public string Kind { get; set; } = "";
    public string? Path { get; set; }
    public int Hops { get; set; }
    public bool IsRootFiles { get; set; }
    public List<string>? Files { get; set; }
    public List<ScanListingPending>? Folders { get; set; }
    public int Subfolders { get; set; }
    public string? Identity { get; set; }
    public SkippedEntry? Skipped { get; set; }
    public string? Error { get; set; }
    public int TopLevelFolderCount { get; set; }
    public bool CensusKnown { get; set; }
}

/// <summary>
/// Append-only listing journal. Each line is one event. A torn last line is skipped, the same way a
/// torn program record is skipped.
/// </summary>
internal sealed class ScanListingJournal : IDisposable
{
    public const string FileName = "scan-listing.jsonl";
    public const string LegacyFileName = "listing.jsonl";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions LineOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly string _path;
    private FileStream? _stream;
    private StreamWriter? _writer;
    private bool _disposed;

    public ScanListingJournal(string directory) => _path = Path.Combine(directory, FileName);

    public string PathName => _path;

    public void OpenAppending()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var stream = new FileStream(_path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 4096);
        try
        {
            EndOnLineBoundary(stream);
            stream.Seek(0, SeekOrigin.End);
        }
        catch
        {
            stream.Dispose();
            throw;
        }

        _stream = stream;
        _writer = new StreamWriter(stream, Utf8);
    }

    public void StartNew()
    {
        CloseWriter();
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        if (File.Exists(_path))
            File.Delete(_path);
        OpenAppending();
    }

    public void Append(ScanListingEvent item)
    {
        if (_writer == null)
            return;
        _writer.WriteLine(JsonSerializer.Serialize(item, LineOptions));
    }

    public void Flush()
    {
        _writer?.Flush();
        _stream?.Flush(flushToDisk: true);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        CloseWriter();
    }

    public static ScanListingProgress? Replay(string directory, string? rootPath, DateTimeOffset startedAt, IReadOnlyCollection<string> completedTopLevel)
    {
        var open = ReplayAll(directory, rootPath, startedAt, completedTopLevel);
        return open.Count == 0 ? null : open[0];
    }

    /// <summary>Every top level folder, or the root file list, that listing had started and not finished.</summary>
    public static List<ScanListingProgress> ReplayAll(string directory, string? rootPath, DateTimeOffset startedAt, IReadOnlyCollection<string> completedTopLevel)
    {
        var path = ResolvePath(directory);
        if (!File.Exists(path))
            return [];

        var done = new HashSet<string>(completedTopLevel.Select(Normalize), StringComparer.OrdinalIgnoreCase);
        var open = new Dictionary<string, ReplayState>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in ReadEvents(path))
        {
            switch (item.Kind)
            {
                case "census":
                    break;
                case "folder":
                    if (string.IsNullOrWhiteSpace(item.Path))
                        break;
                    var folderPath = Normalize(item.Path);
                    if (done.Contains(folderPath) && !item.IsRootFiles)
                    {
                        open.Remove(folderPath);
                        break;
                    }

                    var started = new ReplayState(folderPath, item.Hops, item.IsRootFiles);
                    open[folderPath] = started;
                    break;
                case "done":
                    if (string.IsNullOrWhiteSpace(item.Path))
                    {
                        if (open.Count == 1)
                        {
                            foreach (var finished in open.Keys)
                                done.Add(finished);
                            open.Clear();
                        }
                        break;
                    }

                    var finishedPath = Normalize(item.Path);
                    open.Remove(finishedPath);
                    done.Add(finishedPath);
                    break;
                default:
                    if (BelongsToFinished(done, item, rootPath))
                        break;
                    var current = FindOpen(open, item);
                    if (current == null)
                        break;
                    ApplyEvent(current, item);
                    break;
            }
        }

        var result = new List<ScanListingProgress>();
        foreach (var state in open.Values)
            result.Add(state.Finish());
        _ = rootPath;
        _ = startedAt;
        return result;
    }

    public static List<ScanListingEvent> ReadEvents(string path)
    {
        var events = new List<ScanListingEvent>();
        if (!File.Exists(path))
            return events;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            ScanListingEvent? item;
            try
            {
                item = JsonSerializer.Deserialize<ScanListingEvent>(line, LineOptions);
            }
            catch (JsonException)
            {
                item = EventAfterTornOne(line);
            }

            if (item == null || string.IsNullOrWhiteSpace(item.Kind))
                continue;
            events.Add(item);
        }

        return events;
    }

    public static bool HasContent(string directory)
    {
        try
        {
            var file = new FileInfo(ResolvePath(directory));
            if (file.Exists && file.Length > 0)
                return true;
            var legacy = new FileInfo(Path.Combine(directory, LegacyFileName));
            return legacy.Exists && legacy.Length > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static ReplayState? FindOpen(Dictionary<string, ReplayState> open, ScanListingEvent item)
    {
        var path = item.Path;
        if (string.IsNullOrWhiteSpace(path) && item.Skipped != null)
            path = item.Skipped.Path;
        if (string.IsNullOrWhiteSpace(path) && !string.IsNullOrWhiteSpace(item.Error))
        {
            var split = item.Error.IndexOf(": ", StringComparison.Ordinal);
            path = split > 0 ? item.Error[..split] : item.Error;
        }

        if (!string.IsNullOrWhiteSpace(path))
        {
            var full = Normalize(path);
            ReplayState? best = null;
            foreach (var state in open.Values)
            {
                if (!state.Owns(full))
                    continue;
                if (best == null || state.Progress.TopLevelPath.Length > best.Progress.TopLevelPath.Length)
                    best = state;
            }

            if (best != null)
                return best;
            return null;
        }

        return open.Count == 1 ? open.Values.First() : null;
    }

    private static bool BelongsToFinished(HashSet<string> done, ScanListingEvent item, string? rootPath)
    {
        var path = item.Path;
        if (string.IsNullOrWhiteSpace(path) && item.Skipped != null)
            path = item.Skipped.Path;
        if (string.IsNullOrWhiteSpace(path) && !string.IsNullOrWhiteSpace(item.Error))
        {
            var split = item.Error.IndexOf(": ", StringComparison.Ordinal);
            path = split > 0 ? item.Error[..split] : item.Error;
        }

        if (string.IsNullOrWhiteSpace(path))
            return false;
        var full = Normalize(path);
        var root = string.IsNullOrWhiteSpace(rootPath) ? null : Normalize(rootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        foreach (var finished in done)
        {
            var top = finished.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (root != null && string.Equals(top, root, StringComparison.OrdinalIgnoreCase))
            {
                var parent = Path.GetDirectoryName(full);
                if (string.Equals(full, top, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(parent, top, StringComparison.OrdinalIgnoreCase))
                    return true;
                continue;
            }

            if (string.Equals(full, top, StringComparison.OrdinalIgnoreCase)
                || full.StartsWith(top + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || full.StartsWith(top + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static void ApplyEvent(ReplayState current, ScanListingEvent item)
    {
        switch (item.Kind)
        {
            case "enter" when !string.IsNullOrWhiteSpace(item.Path):
                var entered = Normalize(item.Path);
                current.Progress.ListingDirectory = entered;
                current.Progress.ListingHops = item.Hops;
                current.Progress.Pending.RemoveAll(pending => string.Equals(Normalize(pending.Path), entered, StringComparison.OrdinalIgnoreCase));
                current.Open[entered] = item.Hops;
                break;
            case "file" when !string.IsNullOrWhiteSpace(item.Path):
                if (!current.Progress.Files.Contains(item.Path, StringComparer.OrdinalIgnoreCase))
                {
                    current.Progress.Files.Add(item.Path);
                    CountFile(current.Progress, item.Path);
                }
                break;
            case "child" when !string.IsNullOrWhiteSpace(item.Path):
                var child = Normalize(item.Path);
                if (current.Known.Add(child) && !current.Listed.Contains(child))
                {
                    current.Progress.Subfolders++;
                    current.Progress.Pending.Add(new ScanListingPending { Path = item.Path, Hops = item.Hops });
                }
                break;
            case "listed":
                if (!string.IsNullOrWhiteSpace(item.Path))
                    current.Open.Remove(Normalize(item.Path));
                ApplyListed(current.Progress, item, current.Listed, current.Known);
                break;
            case "identity" when !string.IsNullOrWhiteSpace(item.Identity):
                if (!current.Identities.Contains(item.Identity, StringComparer.Ordinal))
                    current.Identities.Add(item.Identity);
                break;
        }
    }

    private static void ApplyListed(ScanListingProgress current, ScanListingEvent item, HashSet<string> listed, HashSet<string> known)
    {
        if (string.IsNullOrWhiteSpace(item.Path))
            return;
        var path = Normalize(item.Path);
        listed.Add(path);
        current.ListingDirectory = null;
        current.Pending.RemoveAll(pending => string.Equals(Normalize(pending.Path), path, StringComparison.OrdinalIgnoreCase));
        // Older lines may carry the files and child folders of the directory in one record.
        // Lines written as they are found are already in the lists, so each path is added once.
        if (item.Files != null)
        {
            foreach (var file in item.Files)
            {
                if (string.IsNullOrWhiteSpace(file) || current.Files.Contains(file, StringComparer.OrdinalIgnoreCase))
                    continue;
                current.Files.Add(file);
                CountFile(current, file);
            }
        }

        if (item.Folders == null)
            return;
        foreach (var folder in item.Folders)
        {
            if (folder == null || string.IsNullOrWhiteSpace(folder.Path))
                continue;
            var child = Normalize(folder.Path);
            if (!known.Add(child) || listed.Contains(child))
                continue;
            current.Subfolders++;
            current.Pending.Add(new ScanListingPending { Path = folder.Path, Hops = folder.Hops });
        }
    }

    private static void CountFile(ScanListingProgress current, string path)
    {
        var extension = Path.GetExtension(path);
        if (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
            current.Exe++;
        else if (extension.Equals(".msi", StringComparison.OrdinalIgnoreCase))
            current.Msi++;
        else if (extension.Equals(".msp", StringComparison.OrdinalIgnoreCase))
            current.Msp++;
        else
            current.Packages++;
    }

    private static ScanListingEvent? EventAfterTornOne(string line)
    {
        var start = line.LastIndexOf("{\"kind\":", StringComparison.Ordinal);
        if (start <= 0)
            return null;
        try
        {
            return JsonSerializer.Deserialize<ScanListingEvent>(line[start..], LineOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void EndOnLineBoundary(FileStream stream)
    {
        if (stream.Length == 0)
            return;
        stream.Seek(-1, SeekOrigin.End);
        if (stream.ReadByte() == '\n')
            return;
        stream.Seek(0, SeekOrigin.End);
        stream.WriteByte((byte)'\n');
        stream.Flush(flushToDisk: true);
    }

    private void CloseWriter()
    {
        try
        {
            _writer?.Flush();
            _writer?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
        }

        _writer = null;
        _stream = null;
    }

    public static string ResolvePath(string directory)
    {
        var current = Path.Combine(directory, FileName);
        if (File.Exists(current))
            return current;
        var legacy = Path.Combine(directory, LegacyFileName);
        return File.Exists(legacy) ? legacy : current;
    }

    private static string Normalize(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            return path;
        }
    }

    private sealed class ReplayState
    {
        public ReplayState(string folderPath, int hops, bool isRootFiles)
        {
            Progress = new ScanListingProgress
            {
                TopLevelPath = folderPath,
                RootHops = hops,
                IsRootFiles = isRootFiles
            };
            Known.Add(folderPath);
            Progress.Pending.Add(new ScanListingPending { Path = folderPath, Hops = hops });
        }

        public ScanListingProgress Progress { get; }
        public HashSet<string> Listed { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Known { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Identities { get; } = [];
        public Dictionary<string, int> Open { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool Owns(string path)
        {
            var top = Progress.TopLevelPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (Progress.IsRootFiles)
            {
                var parent = Path.GetDirectoryName(path);
                return string.Equals(path, top, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(parent, top, StringComparison.OrdinalIgnoreCase);
            }

            return string.Equals(path, top, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(top + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(top + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        public ScanListingProgress Finish()
        {
            Progress.ListedDirectories = Listed.ToList();
            Progress.KnownFolders = Known.ToList();
            Progress.EnteredIdentities = Identities;
            Progress.Pending.RemoveAll(item => Listed.Contains(Normalize(item.Path)));
            foreach (var pair in Open)
            {
                if (Listed.Contains(pair.Key))
                    continue;
                Progress.ListingDirectories.Add(new ScanListingPending { Path = pair.Key, Hops = pair.Value });
                if (!Progress.Pending.Any(pending => string.Equals(Normalize(pending.Path), pair.Key, StringComparison.OrdinalIgnoreCase)))
                    Progress.Pending.Add(new ScanListingPending { Path = pair.Key, Hops = pair.Value });
            }

            if (Progress.ListingDirectory != null && Listed.Contains(Normalize(Progress.ListingDirectory)))
                Progress.ListingDirectory = null;
            return Progress;
        }
    }
}
