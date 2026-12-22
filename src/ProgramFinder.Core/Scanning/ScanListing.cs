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
        var path = ResolvePath(directory);
        if (!File.Exists(path))
            return null;

        var done = new HashSet<string>(completedTopLevel.Select(Normalize), StringComparer.OrdinalIgnoreCase);
        ScanListingProgress? current = null;
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var identities = new List<string>();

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
                    if (done.Contains(folderPath))
                    {
                        current = null;
                        break;
                    }

                    current = new ScanListingProgress
                    {
                        TopLevelPath = folderPath,
                        RootHops = item.Hops,
                        IsRootFiles = item.IsRootFiles
                    };
                    listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { folderPath };
                    identities = [];
                    current.Pending.Add(new ScanListingPending { Path = folderPath, Hops = item.Hops });
                    break;
                case "enter" when current != null && !string.IsNullOrWhiteSpace(item.Path):
                    current.ListingDirectory = Normalize(item.Path);
                    current.RootHops = item.Kind == "enter" && current.ListingDirectory != current.TopLevelPath ? item.Hops : current.RootHops;
                    current.Pending.RemoveAll(pending => string.Equals(Normalize(pending.Path), current.ListingDirectory, StringComparison.OrdinalIgnoreCase));
                    current.ListingHops = item.Hops;
                    break;
                case "file" when current != null && !string.IsNullOrWhiteSpace(item.Path):
                    if (!current.Files.Contains(item.Path, StringComparer.OrdinalIgnoreCase))
                    {
                        current.Files.Add(item.Path);
                        CountFile(current, item.Path);
                    }
                    break;
                case "child" when current != null && !string.IsNullOrWhiteSpace(item.Path):
                    var child = Normalize(item.Path);
                    if (known.Add(child) && !listed.Contains(child))
                    {
                        current.Subfolders++;
                        current.Pending.Add(new ScanListingPending { Path = item.Path, Hops = item.Hops });
                    }
                    break;
                case "listed" when current != null:
                    ApplyListed(current, item, listed, known);
                    break;
                case "identity" when current != null && !string.IsNullOrWhiteSpace(item.Identity):
                    if (!identities.Contains(item.Identity, StringComparer.Ordinal))
                        identities.Add(item.Identity);
                    break;
                case "done":
                    if (current != null && (string.IsNullOrWhiteSpace(item.Path) || string.Equals(Normalize(item.Path), current.TopLevelPath, StringComparison.OrdinalIgnoreCase)))
                        current = null;
                    break;
            }
        }

        if (current == null)
            return null;
        current.ListedDirectories = listed.ToList();
        current.KnownFolders = known.ToList();
        current.EnteredIdentities = identities;
        current.Pending.RemoveAll(item => listed.Contains(Normalize(item.Path)));
        if (current.ListingDirectory != null && listed.Contains(Normalize(current.ListingDirectory)))
            current.ListingDirectory = null;
        _ = rootPath;
        _ = startedAt;
        return current;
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
}
