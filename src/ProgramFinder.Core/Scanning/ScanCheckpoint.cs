using System.Text;
using System.Text.Json;

namespace ProgramFinder.Core;

public sealed class ScanCensus
{
    public bool Known { get; init; }
    public int TopLevelFolderCount { get; init; }
    public int SubfolderCount { get; init; }
    public int ExeCount { get; init; }
    public int MsiCount { get; init; }
    public int MspCount { get; init; }
    public int PackageCount { get; init; }
}

public sealed class ScanCheckpointFolder
{
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsTopLevel { get; set; }
    public bool IsRootFiles { get; set; }
    public bool EnumerationComplete { get; set; }
    public bool ReadComplete { get; set; }
    public int Subfolders { get; set; }
    public int Exe { get; set; }
    public int Msi { get; set; }
    public int Msp { get; set; }
    public int Packages { get; set; }
    public List<string> Files { get; set; } = [];
}

public sealed class ScanCheckpointState
{
    public int SchemaVersion { get; set; } = 1;
    public string RootPath { get; set; } = "";
    public List<string> Extensions { get; set; } = [];
    public bool ReadSignatures { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public long ActiveElapsedTicks { get; set; }
    public long PausedElapsedTicks { get; set; }
    public bool Complete { get; set; }
    public bool Cancelled { get; set; }
    public bool CensusKnown { get; set; }
    public int TopLevelFolderCount { get; set; }
    public int SubfolderCount { get; set; }
    public int ExeCount { get; set; }
    public int MsiCount { get; set; }
    public int MspCount { get; set; }
    public int PackageCount { get; set; }
    public List<string> CompletedFolderPaths { get; set; } = [];
    public bool RootFilesReadComplete { get; set; }
    public List<ScanCheckpointFolder> Folders { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    public List<string> DiscoveryErrors { get; set; } = [];
    public List<SkippedEntry> SkippedEntries { get; set; } = [];
    public int SavedFileCount { get; set; }
}

public sealed class ScanCheckpointSnapshot
{
    public required ScanCheckpointState State { get; init; }
    public required IReadOnlyList<ProgramRecord> Programs { get; init; }
}

/// <summary>
/// Crash-safe scan progress under a directory (state.json plus programs.jsonl).
/// programs.jsonl is appended a line at a time. state.json is replaced atomically.
/// </summary>
public sealed class ScanCheckpoint : IDisposable
{
    public const string StateFileName = "state.json";
    public const string ProgramsFileName = "programs.jsonl";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions LineOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly string _directory;
    private readonly string _statePath;
    private readonly string _tempStatePath;
    private readonly string _programsPath;
    private readonly object _gate = new();
    private readonly HashSet<string> _readPaths = new(StringComparer.OrdinalIgnoreCase);
    private ScanCheckpointState? _state;
    private FileStream? _programs;
    private StreamWriter? _writer;
    private int _pendingStateFiles;
    private long _lastStateTick;
    private bool _disposed;

    public ScanCheckpoint(string directory)
    {
        _directory = directory;
        _statePath = Path.Combine(directory, StateFileName);
        _tempStatePath = Path.Combine(directory, StateFileName + ".tmp");
        _programsPath = Path.Combine(directory, ProgramsFileName);
    }

    public static ScanCheckpointState? TryReadState(string directory)
    {
        try
        {
            var path = Path.Combine(directory, StateFileName);
            if (!File.Exists(path))
                return null;
            var state = JsonSerializer.Deserialize<ScanCheckpointState>(File.ReadAllText(path), ScanExportWriter.JsonOptions);
            if (state == null || string.IsNullOrWhiteSpace(state.RootPath))
                return null;
            state.CompletedFolderPaths ??= [];
            state.Folders ??= [];
            state.Extensions ??= [];
            state.Warnings ??= [];
            state.DiscoveryErrors ??= [];
            state.SkippedEntries ??= [];
            state.SkippedEntries.RemoveAll(entry => entry == null);
            return state;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static ScanCheckpointSnapshot? TryLoad(string directory)
    {
        var state = TryReadState(directory);
        if (state == null)
            return null;
        var scannedAt = state.FinishedAt ?? (state.StartedAt == default ? null : state.StartedAt);
        var programs = ReadPrograms(Path.Combine(directory, ProgramsFileName), scannedAt);
        return new ScanCheckpointSnapshot { State = state, Programs = programs };
    }

    public static ScanCheckpoint OpenAppending(ScanCheckpointSnapshot snapshot, string directory)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var checkpoint = new ScanCheckpoint(directory);
        checkpoint._state = snapshot.State;
        foreach (var program in snapshot.Programs)
        {
            if (!string.IsNullOrWhiteSpace(program.FullPath))
                checkpoint._readPaths.Add(Normalize(program.FullPath));
        }

        checkpoint.OpenWriter();
        checkpoint._lastStateTick = Environment.TickCount64;
        return checkpoint;
    }

    public void StartNew(string fullRoot, ScanRequest request, DateTimeOffset started)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            CloseWriter();
            _state = new ScanCheckpointState
            {
                RootPath = fullRoot,
                Extensions = request.ResolvedExtensions().OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList(),
                ReadSignatures = request.ReadSignatures,
                StartedAt = started,
                Complete = false,
                Cancelled = false,
                Warnings = ScanWarnings.ForRoot(fullRoot)
            };
            _readPaths.Clear();
            _pendingStateFiles = 0;
            _lastStateTick = Environment.TickCount64;
            Directory.CreateDirectory(_directory);
            // State is replaced first. The previous programs file survives until this write succeeds.
            WriteStateAtomic();
            _programs = new FileStream(_programsPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite, 4096);
            _writer = new StreamWriter(_programs, Utf8);
        }
    }

    public void Append(ProgramRecord record)
    {
        lock (_gate)
        {
            if (_disposed || _writer == null || _state == null || string.IsNullOrWhiteSpace(record.FullPath))
                return;
            var json = JsonSerializer.Serialize(record, LineOptions);
            _writer.WriteLine(json);
            _writer.Flush();
            _programs?.Flush(flushToDisk: true);
            _readPaths.Add(Normalize(record.FullPath));
            _state.SavedFileCount++;
            _pendingStateFiles++;
            if (StateDue())
                WriteStateAtomic();
        }
    }

    /// <param name="skipped">Everything left out on purpose so far. Leave out to keep what is saved.</param>
    public void FolderEnumerated(ScanCheckpointFolder folder, ScanCensus census, IReadOnlyList<string> discoveryErrors, IReadOnlyList<SkippedEntry>? skipped = null)
    {
        lock (_gate)
        {
            if (_disposed || _state == null)
                return;
            folder.Path = string.IsNullOrWhiteSpace(folder.Path) ? folder.Path : Normalize(folder.Path);
            folder.Files ??= [];
            folder.EnumerationComplete = true;
            var index = IndexOfFolder(folder.Path, folder.IsRootFiles);
            if (index >= 0)
                _state.Folders[index] = folder;
            else
                _state.Folders.Add(folder);
            ApplyCensus(census);
            _state.DiscoveryErrors = discoveryErrors.ToList();
            if (skipped != null)
                _state.SkippedEntries = skipped.ToList();
            WriteStateAtomic();
            _pendingStateFiles = 0;
        }
    }

    public void FolderRead(string folderPath, bool isRootFiles)
    {
        lock (_gate)
        {
            if (_disposed || _state == null)
                return;
            if (isRootFiles)
            {
                _state.RootFilesReadComplete = true;
            }
            else if (!string.IsNullOrWhiteSpace(folderPath))
            {
                var full = Normalize(folderPath);
                if (!_state.CompletedFolderPaths.Any(path => string.Equals(Normalize(path), full, StringComparison.OrdinalIgnoreCase)))
                    _state.CompletedFolderPaths.Add(full);
            }

            var index = IndexOfFolder(folderPath, isRootFiles);
            if (index >= 0)
                _state.Folders[index].ReadComplete = true;
            WriteStateAtomic();
            _pendingStateFiles = 0;
        }
    }

    /// <param name="skipped">Everything left out on purpose. Leave out to keep what is saved.</param>
    public void Finish(bool cancelled, ScanCensus census, IReadOnlyList<string> discoveryErrors, DateTimeOffset finishedAt, IReadOnlyList<SkippedEntry>? skipped = null)
    {
        lock (_gate)
        {
            if (_disposed || _state == null)
                return;
            _state.Complete = !cancelled;
            _state.Cancelled = cancelled;
            _state.FinishedAt = finishedAt;
            ApplyCensus(census);
            _state.DiscoveryErrors = discoveryErrors.ToList();
            if (skipped != null)
                _state.SkippedEntries = skipped.ToList();
            _writer?.Flush();
            _programs?.Flush(flushToDisk: true);
            WriteStateAtomic();
            _pendingStateFiles = 0;
        }
    }

    public void UpdateElapsed(TimeSpan active, TimeSpan paused)
    {
        lock (_gate)
        {
            if (_disposed || _state == null)
                return;
            // Disk writes stay on the scan thread (file throttle, folder boundaries, Flush).
            _state.ActiveElapsedTicks = active.Ticks;
            _state.PausedElapsedTicks = paused.Ticks;
        }
    }

    public void Flush()
    {
        lock (_gate)
        {
            if (_disposed || _state == null)
                return;
            _writer?.Flush();
            _programs?.Flush(flushToDisk: true);
            WriteStateAtomic();
            _pendingStateFiles = 0;
        }
    }

    /// <summary>
    /// The folders that could not be read and the entries skipped on purpose, as last saved. During a
    /// scan that is as of the last top level folder listed.
    /// </summary>
    public (List<string> DiscoveryErrors, List<SkippedEntry> SkippedEntries) LeftOutSoFar()
    {
        lock (_gate)
        {
            return _state == null
                ? ([], [])
                : (_state.DiscoveryErrors.ToList(), _state.SkippedEntries.ToList());
        }
    }

    public ScanResume ToResume()
    {
        lock (_gate)
        {
            if (_state == null)
                return new ScanResume();
            var folders = new List<ScanResumeFolder>(_state.Folders.Count);
            foreach (var folder in _state.Folders)
            {
                if (!folder.EnumerationComplete)
                    continue;
                folders.Add(new ScanResumeFolder
                {
                    Path = folder.Path,
                    Name = folder.Name,
                    IsTopLevel = folder.IsTopLevel,
                    IsRootFiles = folder.IsRootFiles,
                    ReadComplete = folder.ReadComplete,
                    Subfolders = folder.Subfolders,
                    Exe = folder.Exe,
                    Msi = folder.Msi,
                    Msp = folder.Msp,
                    Packages = folder.Packages,
                    Files = folder.Files
                });
            }

            return new ScanResume
            {
                CompletedFolderPaths = _state.CompletedFolderPaths.ToList(),
                RootFilesComplete = _state.RootFilesReadComplete,
                ReadFilePaths = _readPaths.ToList(),
                DiscoveredFolders = folders,
                CensusKnown = _state.CensusKnown,
                TopLevelFolderCount = _state.TopLevelFolderCount,
                SubfolderCount = _state.SubfolderCount,
                ExeCount = _state.ExeCount,
                MsiCount = _state.MsiCount,
                MspCount = _state.MspCount,
                PackageCount = _state.PackageCount,
                StartedAt = _state.StartedAt == default ? null : _state.StartedAt,
                DiscoveryErrors = _state.DiscoveryErrors.ToList(),
                SkippedEntries = _state.SkippedEntries.ToList()
            };
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            CloseWriter();
        }
    }

    /// <param name="scannedAt">When the saved scan ran. Used if a record from an older build has to be assessed again.</param>
    public static List<ProgramRecord> ReadPrograms(string path, DateTimeOffset? scannedAt = null)
    {
        var programs = new List<ProgramRecord>();
        if (!File.Exists(path))
            return programs;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            ProgramRecord? record;
            try
            {
                record = JsonSerializer.Deserialize<ProgramRecord>(line, LineOptions);
            }
            catch (JsonException)
            {
                continue;
            }

            if (record == null || string.IsNullOrWhiteSpace(record.FullPath))
                continue;
            if (!seen.Add(record.FullPath))
                continue;
            ProgramRecordFinisher.Refresh(record, scannedAt);
            programs.Add(record);
        }

        return programs;
    }

    private void OpenWriter()
    {
        Directory.CreateDirectory(_directory);
        _programs = new FileStream(_programsPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 4096);
        _writer = new StreamWriter(_programs, Utf8);
    }

    private bool StateDue()
    {
        var now = Environment.TickCount64;
        if (_pendingStateFiles < 20 && now - _lastStateTick < 5000)
            return false;
        return true;
    }

    private void WriteStateAtomic()
    {
        if (_state == null)
            return;
        Directory.CreateDirectory(_directory);
        var json = JsonSerializer.Serialize(_state, ScanExportWriter.JsonOptions);
        File.WriteAllText(_tempStatePath, json, Utf8);
        if (File.Exists(_statePath))
            File.Replace(_tempStatePath, _statePath, destinationBackupFileName: null, ignoreMetadataErrors: true);
        else
            File.Move(_tempStatePath, _statePath);
        _lastStateTick = Environment.TickCount64;
        _pendingStateFiles = 0;
    }

    private void ApplyCensus(ScanCensus census)
    {
        if (_state == null)
            return;
        _state.CensusKnown = census.Known;
        _state.TopLevelFolderCount = census.TopLevelFolderCount;
        _state.SubfolderCount = census.SubfolderCount;
        _state.ExeCount = census.ExeCount;
        _state.MsiCount = census.MsiCount;
        _state.MspCount = census.MspCount;
        _state.PackageCount = census.PackageCount;
    }

    private int IndexOfFolder(string folderPath, bool isRootFiles)
    {
        if (_state == null)
            return -1;
        var full = string.IsNullOrWhiteSpace(folderPath) ? "" : Normalize(folderPath);
        for (var i = 0; i < _state.Folders.Count; i++)
        {
            var folder = _state.Folders[i];
            if (isRootFiles && folder.IsRootFiles)
                return i;
            if (!isRootFiles && !folder.IsRootFiles && string.Equals(Normalize(folder.Path), full, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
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
        _programs = null;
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
