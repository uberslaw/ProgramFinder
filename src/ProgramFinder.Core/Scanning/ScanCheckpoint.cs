using System.Globalization;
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
    public int SchemaVersion { get; set; } = ScanCheckpoint.CurrentSchemaVersion;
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
    /// <summary>Top level folders found when the scan folder was counted. Resume uses this list and does not count them again.</summary>
    public List<string> TopLevelFolderPaths { get; set; } = [];
    public bool RootFilesReadComplete { get; set; }
    public List<ScanCheckpointFolder> Folders { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    public List<string> DiscoveryErrors { get; set; } = [];
    public List<SkippedEntry> SkippedEntries { get; set; } = [];
    public int SavedFileCount { get; set; }

    /// <summary>Last-write time of each folder that was listed, in UTC ticks. Used to skip a re-check when nothing changed.</summary>
    public Dictionary<string, long> DirectoryWriteTicks { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ScanCheckpointSnapshot
{
    public required ScanCheckpointState State { get; init; }
    public required IReadOnlyList<ProgramRecord> Programs { get; init; }

    /// <summary>True when state.json could not be read and the complete state.json.tmp beside it was used.</summary>
    public bool StateFromTemp { get; init; }
}

public enum SavedScanStatus
{
    /// <summary>Nothing is saved.</summary>
    None,

    /// <summary>A saved scan is there and this version can read it.</summary>
    Ready,

    /// <summary>Files are there, and neither state.json nor state.json.tmp can be read.</summary>
    Unreadable,

    /// <summary>The saved scan was written by a newer version, in a format this one does not know.</summary>
    Newer
}

/// <summary>What is in the saved scan folder, and whether this version can use it.</summary>
public sealed class SavedScanInfo
{
    public required SavedScanStatus Status { get; init; }
    public required string Directory { get; init; }

    /// <summary>Set only when <see cref="Status"/> is <see cref="SavedScanStatus.Ready"/>.</summary>
    public ScanCheckpointState? State { get; init; }

    /// <summary>True when state.json could not be read and the complete state.json.tmp beside it was used.</summary>
    public bool StateFromTemp { get; init; }

    /// <summary>The format number in the files. Zero when it could not be read.</summary>
    public int SchemaVersion { get; init; }

    public bool IsUnfinished => Status == SavedScanStatus.Ready && State is { Complete: false };
}

/// <summary>
/// Crash-safe scan progress under a directory (state.json plus programs.jsonl).
/// programs.jsonl is appended a line at a time. state.json is replaced atomically.
/// </summary>
public sealed class ScanCheckpoint : IDisposable
{
    /// <summary>Names written by this version. Builds before this one never open these files.</summary>
    public const string StateFileName = "scan-state.json";
    public const string ProgramsFileName = "scan-programs.jsonl";
    public const string ListingFileName = ScanListingJournal.FileName;

    /// <summary>Names written by 906735d, 6024dad and f5cea73. Read until that saved scan is resumed.</summary>
    public const string LegacyStateFileName = "state.json";
    public const string LegacyProgramsFileName = "programs.jsonl";
    public const string LegacyListingFileName = ScanListingJournal.LegacyFileName;

    /// <summary>The newest format of state.json this version reads. A file with a higher number is left alone.</summary>
    public const int CurrentSchemaVersion = 2;

    /// <summary>How often listing progress inside a top level folder is written. A hard stop loses at most this much listing, plus one torn line.</summary>
    public static TimeSpan ListingSaveInterval { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>How the name of a folder holding saved scan files that were moved out of the way starts.</summary>
    public const string SetAsidePrefix = "set-aside-";

    public const string InUseMessage =
        "The saved scan files are in use by another Program Finder window. Wait for its scan to end, or close that window, then try again.";

    private const string RecordStart = "{\"fullPath\":";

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
    private ScanListingJournal? _listing;
    private int _pendingStateFiles;
    private long _lastStateTick;
    private long _lastListingTick;
    private bool _disposed;

    public ScanCheckpoint(string directory)
    {
        _directory = directory;
        _statePath = Path.Combine(directory, StateFileName);
        _tempStatePath = Path.Combine(directory, StateFileName + ".tmp");
        _programsPath = Path.Combine(directory, ProgramsFileName);
    }

    /// <summary>
    /// Where <see cref="StartNew"/> moved saved scan files that this version could not read, or null
    /// when it moved nothing.
    /// </summary>
    public string? SetAsideFolder { get; private set; }

    /// <summary>
    /// Says what is saved in a folder without changing anything. A state.json that cannot be read is
    /// replaced by a complete state.json.tmp when there is one: that is the state a crash caught
    /// between being written and being put in place.
    /// </summary>
    public static SavedScanInfo Examine(string directory)
    {
        var current = ExamineNamed(directory, StateFileName, ProgramsFileName);
        if (current.Status != SavedScanStatus.None)
            return current;
        return ExamineNamed(directory, LegacyStateFileName, LegacyProgramsFileName);
    }

    private static SavedScanInfo ExamineNamed(string directory, string stateName, string programsName)
    {
        var statePath = Path.Combine(directory, stateName);
        var main = ReadStateFile(statePath);
        if (main.Outcome == StateFile.Readable)
            return new SavedScanInfo { Status = SavedScanStatus.Ready, Directory = directory, State = main.State, SchemaVersion = main.SchemaVersion };
        if (main.Outcome == StateFile.Newer)
            return new SavedScanInfo { Status = SavedScanStatus.Newer, Directory = directory, SchemaVersion = main.SchemaVersion };

        var temp = ReadStateFile(statePath + ".tmp");
        if (temp.Outcome == StateFile.Readable)
            return new SavedScanInfo { Status = SavedScanStatus.Ready, Directory = directory, State = temp.State, StateFromTemp = true, SchemaVersion = temp.SchemaVersion };
        if (temp.Outcome == StateFile.Newer)
            return new SavedScanInfo { Status = SavedScanStatus.Newer, Directory = directory, SchemaVersion = temp.SchemaVersion };

        // A torn temp file on its own is a scan that never got as far as saving anything.
        var leftBehind = main.Outcome == StateFile.Damaged
            || HasContent(Path.Combine(directory, programsName))
            || (stateName == StateFileName && ScanListingJournal.HasContent(directory));
        return new SavedScanInfo { Status = leftBehind ? SavedScanStatus.Unreadable : SavedScanStatus.None, Directory = directory };
    }

    /// <summary>The state of the saved scan, or null when there is none this version can read.</summary>
    public static ScanCheckpointState? TryReadState(string directory) => Examine(directory).State;

    public static ScanCheckpointSnapshot? TryLoad(string directory) => TryLoad(Examine(directory));

    public static ScanCheckpointSnapshot? TryLoad(SavedScanInfo saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        var state = saved.State;
        if (saved.Status != SavedScanStatus.Ready || state == null)
            return null;
        var scannedAt = state.FinishedAt ?? (state.StartedAt == default ? null : state.StartedAt);
        var programs = ReadPrograms(ProgramsPath(saved.Directory), scannedAt);
        ApplyListing(state, saved.Directory);
        return new ScanCheckpointSnapshot { State = state, Programs = programs, StateFromTemp = saved.StateFromTemp };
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

        checkpoint._state.SavedFileCount = snapshot.Programs.Count;
        try
        {
            checkpoint.AdoptLegacyLayout();
            checkpoint.OpenWriter();
            if (snapshot.StateFromTemp && File.Exists(checkpoint._tempStatePath))
                checkpoint.PromoteTempState();
        }
        catch
        {
            checkpoint.Dispose();
            throw;
        }

        checkpoint._lastStateTick = Environment.TickCount64;
        checkpoint._lastListingTick = Environment.TickCount64;
        checkpoint.OpenListing();
        return checkpoint;
    }

    /// <summary>
    /// Moves the saved scan files into a dated folder beside them and returns that folder, or null
    /// when there was nothing to move. Nothing is deleted.
    /// </summary>
    public static string? SetAside(string directory, DateTimeOffset now)
    {
        string[] names =
        [
            ProgramsFileName, StateFileName, StateFileName + ".tmp", ListingFileName,
            LegacyProgramsFileName, LegacyStateFileName, LegacyStateFileName + ".tmp", LegacyListingFileName
        ];
        var present = names.Where(name => File.Exists(Path.Combine(directory, name))).ToList();
        if (present.Count == 0)
            return null;
        var stamped = Path.Combine(directory, SetAsidePrefix + now.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
        var folder = stamped;
        for (var copy = 2; Directory.Exists(folder); copy++)
            folder = stamped + "-" + copy.ToString(CultureInfo.InvariantCulture);
        Directory.CreateDirectory(folder);
        foreach (var name in present)
            File.Move(Path.Combine(directory, name), Path.Combine(folder, name));
        return folder;
    }

    public void StartNew(string fullRoot, ScanRequest request, DateTimeOffset started)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            CloseWriter();
            _state = null;
            _readPaths.Clear();
            _pendingStateFiles = 0;
            Directory.CreateDirectory(_directory);
            // Files this version cannot read are never written over. They may be all that is left of a long scan.
            if (Examine(_directory).Status is SavedScanStatus.Unreadable or SavedScanStatus.Newer)
                SetAsideFolder = SetAside(_directory, started);
            RemoveLegacyFiles();

            var programs = OpenPrograms();
            try
            {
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
                // State is replaced first. The previous programs file survives until this write succeeds.
                WriteStateAtomic();
                programs.SetLength(0);
            }
            catch
            {
                _state = null;
                programs.Dispose();
                throw;
            }

            _programs = programs;
            _writer = new StreamWriter(programs, Utf8);
            OpenListing();
            _listing!.StartNew();
            _lastListingTick = Environment.TickCount64;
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
            // programs.jsonl already holds the row. Rewriting state.json here grew with every file
            // found so far, so the state is written at folder boundaries, on Flush, and on Finish.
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
            ListingDone(folder.Path, folder.IsRootFiles);
            WriteStateAtomic();
            _pendingStateFiles = 0;
        }
    }

    public void NoteCensus(ScanCensus census, IReadOnlyList<string> discoveryErrors, IReadOnlyList<SkippedEntry>? skipped = null)
    {
        lock (_gate)
        {
            if (_disposed || _state == null)
                return;
            ApplyCensus(census);
            _state.DiscoveryErrors = discoveryErrors.ToList();
            if (skipped != null)
                _state.SkippedEntries = skipped.ToList();
            ListingEvent(new ScanListingEvent { Kind = "census", CensusKnown = census.Known, TopLevelFolderCount = census.TopLevelFolderCount });
            FlushListing(force: true);
            WriteStateAtomic();
        }
    }

    public void NoteTopLevelFolders(IReadOnlyList<string> paths)
    {
        lock (_gate)
        {
            if (_disposed || _state == null)
                return;
            _state.TopLevelFolderPaths = paths.Select(Normalize).ToList();
            WriteStateAtomic();
        }
    }

    public void ListingFolder(string path, int hops, bool isRootFiles)
    {
        lock (_gate)
        {
            ListingEvent(new ScanListingEvent { Kind = "folder", Path = Normalize(path), Hops = hops, IsRootFiles = isRootFiles });
            FlushListing(force: true);
        }
    }

    public void ListingEnter(string path, int hops)
    {
        lock (_gate)
        {
            ListingEvent(new ScanListingEvent { Kind = "enter", Path = Normalize(path), Hops = hops });
            FlushListing(force: false);
        }
    }

    public void ListingFile(string path)
    {
        lock (_gate)
        {
            ListingEvent(new ScanListingEvent { Kind = "file", Path = path });
            FlushListing(force: false);
        }
    }

    public void ListingChild(string path, int hops)
    {
        lock (_gate)
        {
            ListingEvent(new ScanListingEvent { Kind = "child", Path = path, Hops = hops });
            FlushListing(force: false);
        }
    }

    public void ListingIdentity(string identity, string? path = null)
    {
        lock (_gate)
        {
            ListingEvent(new ScanListingEvent { Kind = "identity", Identity = identity, Path = string.IsNullOrWhiteSpace(path) ? null : Normalize(path) });
        }
    }

    public void ListingSkip(SkippedEntry entry)
    {
        lock (_gate)
        {
            ListingEvent(new ScanListingEvent { Kind = "skip", Skipped = entry });
        }
    }

    public void ListingError(string error)
    {
        lock (_gate)
        {
            ListingEvent(new ScanListingEvent { Kind = "error", Error = error });
        }
    }

    public void ListingDirectoryListed(string path)
    {
        lock (_gate)
        {
            ListingEvent(new ScanListingEvent { Kind = "listed", Path = Normalize(path) });
            NoteDirectoryTime(path);
            FlushListing(force: false);
        }
    }

    /// <summary>
    /// Records a folder time that was already read. The state file is written later, with the rest of
    /// the scan, so a resume check is not slowed by a rewrite of scan-state.json for every folder.
    /// </summary>
    public void RememberDirectoryTime(string path, long writeTicks)
    {
        lock (_gate)
        {
            if (_disposed || _state == null || string.IsNullOrWhiteSpace(path))
                return;
            _state.DirectoryWriteTicks[Normalize(path)] = writeTicks;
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
            FlushListing(force: true);
            WriteStateAtomic();
            _pendingStateFiles = 0;
        }
    }

    /// <summary>
    /// The folders that could not be read and the entries skipped on purpose, as last saved. During a
    /// scan that is as of the last listing save.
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
                PartialListings = ScanListingJournal.ReplayAll(_directory, _state.RootPath, _state.StartedAt, ListedPaths(_state)),
                PartialListing = ScanListingJournal.Replay(_directory, _state.RootPath, _state.StartedAt, ListedPaths(_state)),
                CensusKnown = _state.CensusKnown,
                TopLevelFolderCount = _state.TopLevelFolderCount,
                TopLevelFolderPaths = _state.TopLevelFolderPaths.ToList(),
                SubfolderCount = _state.SubfolderCount,
                ExeCount = _state.ExeCount,
                MsiCount = _state.MsiCount,
                MspCount = _state.MspCount,
                PackageCount = _state.PackageCount,
                StartedAt = _state.StartedAt == default ? null : _state.StartedAt,
                DiscoveryErrors = _state.DiscoveryErrors.ToList(),
                SkippedEntries = _state.SkippedEntries.ToList(),
                SavedWriteTimeUtc = SavedWriteTimeUtc(_directory),
                DirectoryWriteTicks = new Dictionary<string, long>(_state.DirectoryWriteTicks, StringComparer.OrdinalIgnoreCase)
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
            _listing?.Dispose();
            _listing = null;
        }
    }

    /// <param name="scannedAt">When the saved scan ran. Used if a record from an older build has to be assessed again.</param>
    public static List<ProgramRecord> ReadPrograms(string path, DateTimeOffset? scannedAt = null)
    {
        var programs = new List<ProgramRecord>();
        if (!File.Exists(path))
            return programs;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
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
                record = RecordAfterTornOne(line);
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

    /// <summary>
    /// Builds before this one wrote the next record straight after a record a crash had cut short, so
    /// one line can hold a torn record with a whole one after it. The whole one is returned. A line
    /// that is only a torn record gives null: that file was read again when the scan was resumed.
    /// </summary>
    private static ProgramRecord? RecordAfterTornOne(string line)
    {
        var start = line.LastIndexOf(RecordStart, StringComparison.Ordinal);
        if (start <= 0)
            return null;
        try
        {
            return JsonSerializer.Deserialize<ProgramRecord>(line[start..], LineOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string ProgramsPath(string directory)
    {
        var current = Path.Combine(directory, ProgramsFileName);
        if (File.Exists(current))
            return current;
        var legacy = Path.Combine(directory, LegacyProgramsFileName);
        return File.Exists(legacy) ? legacy : current;
    }

    public void DropPrograms(IEnumerable<string> paths)
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            var drop = new HashSet<string>(paths.Select(Normalize), StringComparer.OrdinalIgnoreCase);
            if (drop.Count == 0)
                return;
            foreach (var path in drop)
                _readPaths.Remove(path);
            if (_state != null)
                _state.SavedFileCount = _readPaths.Count;
            CloseWriter();
            var kept = ReadPrograms(_programsPath).Where(record => !drop.Contains(Normalize(record.FullPath))).ToList();
            using (var stream = new FileStream(_programsPath, FileMode.Create, FileAccess.Write, FileShare.Read, 4096))
            using (var writer = new StreamWriter(stream, Utf8))
            {
                foreach (var record in kept)
                    writer.WriteLine(JsonSerializer.Serialize(record, LineOptions));
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            OpenWriter();
        }
    }

    private void AdoptLegacyLayout()
    {
        if (File.Exists(_statePath) || File.Exists(_tempStatePath))
            return;
        var legacyState = Path.Combine(_directory, LegacyStateFileName);
        var legacyTemp = legacyState + ".tmp";
        if (!File.Exists(legacyState) && !File.Exists(legacyTemp))
            return;
        var legacyPrograms = Path.Combine(_directory, LegacyProgramsFileName);
        if (File.Exists(legacyPrograms) && !File.Exists(_programsPath))
            File.Copy(legacyPrograms, _programsPath);
        var legacyListing = Path.Combine(_directory, LegacyListingFileName);
        var listing = Path.Combine(_directory, ListingFileName);
        if (File.Exists(legacyListing) && !File.Exists(listing))
            File.Copy(legacyListing, listing);
        WriteStateAtomic();
        RemoveLegacyFiles();
    }

    private void RemoveLegacyFiles()
    {
        foreach (var name in new[] { LegacyStateFileName, LegacyStateFileName + ".tmp", LegacyProgramsFileName, LegacyListingFileName })
        {
            var path = Path.Combine(_directory, name);
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private void NoteDirectoryTime(string path)
    {
        if (_state == null)
            return;
        try
        {
            _state.DirectoryWriteTicks[Normalize(path)] = Directory.GetLastWriteTimeUtc(path).Ticks;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
    }

    private static DateTime SavedWriteTimeUtc(string directory)
    {
        foreach (var name in new[] { StateFileName, StateFileName + ".tmp", LegacyStateFileName, LegacyStateFileName + ".tmp" })
        {
            var path = Path.Combine(directory, name);
            try
            {
                if (File.Exists(path))
                    return File.GetLastWriteTimeUtc(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return DateTime.MinValue;
    }

    private void OpenListing()
    {
        _listing ??= new ScanListingJournal(_directory);
        _listing.OpenAppending();
    }

    private void ListingEvent(ScanListingEvent item) => _listing?.Append(item);

    private void ListingDone(string path, bool isRootFiles)
    {
        ListingEvent(new ScanListingEvent { Kind = "done", Path = isRootFiles ? path : Normalize(path), IsRootFiles = isRootFiles });
        FlushListing(force: true);
    }

    private void FlushListing(bool force)
    {
        if (_listing == null)
            return;
        var now = Environment.TickCount64;
        if (!force && now - _lastListingTick < ListingSaveInterval.TotalMilliseconds)
            return;
        _listing.Flush();
        _lastListingTick = now;
    }

    private static void ApplyListing(ScanCheckpointState state, string directory)
    {
        var added = false;
        foreach (var progress in ScanListingJournal.ReplayAll(directory, state.RootPath, state.StartedAt, ListedPaths(state)))
        {
            if (progress.IsRootFiles)
            {
                if (state.Folders.Any(folder => folder.IsRootFiles && folder.EnumerationComplete))
                    continue;
            }
            else if (state.Folders.Any(folder => folder.IsTopLevel && folder.EnumerationComplete
                && string.Equals(Normalize(folder.Path), Normalize(progress.TopLevelPath), StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            added = true;
            state.SubfolderCount += progress.Subfolders;
            state.ExeCount += progress.Exe;
            state.MsiCount += progress.Msi;
            state.MspCount += progress.Msp;
            state.PackageCount += progress.Packages;
        }

        if (!added && ScanListingJournal.ReplayAll(directory, state.RootPath, state.StartedAt, ListedPaths(state)).Count == 0)
            return;

        foreach (var item in ScanListingJournal.ReadEvents(ScanListingJournal.ResolvePath(directory)))
        {
            if (item.Kind == "error" && !string.IsNullOrWhiteSpace(item.Error) && !state.DiscoveryErrors.Contains(item.Error))
                state.DiscoveryErrors.Add(item.Error);
            if (item.Kind == "skip" && item.Skipped != null
                && !state.SkippedEntries.Any(entry => string.Equals(entry.Path, item.Skipped.Path, StringComparison.OrdinalIgnoreCase)))
                state.SkippedEntries.Add(item.Skipped);
            if (item.Kind == "census" && item.CensusKnown)
            {
                state.CensusKnown = true;
                state.TopLevelFolderCount = item.TopLevelFolderCount;
            }
        }
    }

    private static List<string> ListedPaths(ScanCheckpointState state) =>
        state.Folders.Where(folder => folder.EnumerationComplete && !folder.IsRootFiles).Select(folder => folder.Path).ToList();

    private void OpenWriter()
    {
        Directory.CreateDirectory(_directory);
        var programs = OpenPrograms();
        try
        {
            EndOnLineBoundary(programs);
            programs.Seek(0, SeekOrigin.End);
        }
        catch
        {
            programs.Dispose();
            throw;
        }

        _programs = programs;
        _writer = new StreamWriter(programs, Utf8);
    }

    private FileStream OpenPrograms()
    {
        try
        {
            // Others may read the file while it grows. A second writer would mix its lines into this one's.
            return new FileStream(_programsPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 4096);
        }
        catch (IOException ex) when ((ex.HResult & 0xFFFF) is 32 or 33)
        {
            throw new IOException(InUseMessage, ex);
        }
    }

    /// <summary>
    /// A crash can leave the last record cut short with no line ending. The cut record is closed off
    /// with a line ending so the next record starts on a line of its own. It is not removed: the
    /// loader skips it, and its file is read again because it has no whole record.
    /// </summary>
    private static void EndOnLineBoundary(FileStream programs)
    {
        if (programs.Length == 0)
            return;
        programs.Seek(-1, SeekOrigin.End);
        if (programs.ReadByte() == '\n')
            return;
        programs.Seek(0, SeekOrigin.End);
        programs.WriteByte((byte)'\n');
        programs.Flush(flushToDisk: true);
    }

    private void PromoteTempState()
    {
        if (File.Exists(_statePath))
            File.Replace(_tempStatePath, _statePath, destinationBackupFileName: null, ignoreMetadataErrors: true);
        else
            File.Move(_tempStatePath, _statePath);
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
        using (var temp = new FileStream(_tempStatePath, FileMode.Create, FileAccess.Write, FileShare.None, 4096))
        {
            temp.Write(Utf8.GetBytes(json));
            // On disk before it takes the place of the last good state, so a power cut cannot leave an empty file there.
            temp.Flush(flushToDisk: true);
        }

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

    private enum StateFile
    {
        Missing,
        Readable,
        Damaged,
        Newer
    }

    private static (StateFile Outcome, ScanCheckpointState? State, int SchemaVersion) ReadStateFile(string path)
    {
        string json;
        try
        {
            if (!File.Exists(path))
                return (StateFile.Missing, null, 0);
            // A running scan puts a new file in this one's place. A reader that shares everything cannot get in its way.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            json = reader.ReadToEnd();
        }
        catch (FileNotFoundException)
        {
            return (StateFile.Missing, null, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (StateFile.Damaged, null, 0);
        }

        try
        {
            // The number is read on its own first: the rest of a newer format may not fit this version's fields.
            var version = 0;
            using (var document = JsonDocument.Parse(json))
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    return (StateFile.Damaged, null, 0);
                if (document.RootElement.TryGetProperty("schemaVersion", out var number)
                    && number.ValueKind == JsonValueKind.Number
                    && number.TryGetInt32(out var value))
                {
                    version = value;
                }
            }

            if (version > CurrentSchemaVersion)
                return (StateFile.Newer, null, version);
            var state = JsonSerializer.Deserialize<ScanCheckpointState>(json, ScanExportWriter.JsonOptions);
            if (state == null || string.IsNullOrWhiteSpace(state.RootPath))
                return (StateFile.Damaged, null, version);
            Repair(state);
            // Whatever is saved from here on is written by this version, in its format.
            state.SchemaVersion = CurrentSchemaVersion;
            return (StateFile.Readable, state, version);
        }
        catch (JsonException)
        {
            return (StateFile.Damaged, null, 0);
        }
    }

    /// <summary>Fills in what an older build did not write, so the rest of the app never meets a null.</summary>
    private static void Repair(ScanCheckpointState state)
    {
        state.CompletedFolderPaths ??= [];
        state.CompletedFolderPaths.RemoveAll(string.IsNullOrWhiteSpace);
        state.TopLevelFolderPaths ??= [];
        state.TopLevelFolderPaths.RemoveAll(string.IsNullOrWhiteSpace);
        state.Folders ??= [];
        state.Folders.RemoveAll(folder => folder == null);
        foreach (var folder in state.Folders)
        {
            folder.Path ??= "";
            folder.Name ??= "";
            folder.Files ??= [];
            folder.Files.RemoveAll(string.IsNullOrWhiteSpace);
        }

        state.Extensions ??= [];
        state.Extensions.RemoveAll(string.IsNullOrWhiteSpace);
        state.Warnings ??= [];
        state.Warnings.RemoveAll(item => item == null);
        state.DiscoveryErrors ??= [];
        state.DiscoveryErrors.RemoveAll(item => item == null);
        state.SkippedEntries ??= [];
        state.SkippedEntries.RemoveAll(entry => entry == null);
        state.DirectoryWriteTicks ??= new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        TotalsFromFolders(state);
    }

    /// <summary>
    /// The totals are the sum of the folders that were listed. A build that saved them after Cancel in
    /// step 1 also counted the folder it was part way through, which is listed again on resume and
    /// was then counted twice. So the saved totals are not used when the folder entries can give them.
    /// </summary>
    private static void TotalsFromFolders(ScanCheckpointState state)
    {
        if (!state.CensusKnown)
            return;
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rootListed = false;
        foreach (var folder in state.Folders)
        {
            if (!folder.EnumerationComplete)
                continue;
            if (folder.IsRootFiles)
                rootListed = true;
            else
                listed.Add(Normalize(folder.Path));
        }

        // A folder marked finished with no entry of its own has counts that exist only in the totals.
        if (state.RootFilesReadComplete && !rootListed)
            return;
        foreach (var path in state.CompletedFolderPaths)
        {
            if (!listed.Contains(Normalize(path)))
                return;
        }

        var subfolders = 0;
        var exe = 0;
        var msi = 0;
        var msp = 0;
        var packages = 0;
        foreach (var folder in state.Folders)
        {
            if (!folder.EnumerationComplete)
                continue;
            subfolders += folder.Subfolders;
            exe += folder.Exe;
            msi += folder.Msi;
            msp += folder.Msp;
            packages += folder.Packages;
        }

        state.SubfolderCount = subfolders;
        state.ExeCount = exe;
        state.MsiCount = msi;
        state.MspCount = msp;
        state.PackageCount = packages;
    }

    private static bool HasContent(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists && file.Length > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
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
