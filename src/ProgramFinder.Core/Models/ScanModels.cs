namespace ProgramFinder.Core;

public sealed class ScanRequest
{
    public required string RootPath { get; init; }
    public bool ReadSignatures { get; init; } = true;
    public int MaxDegreeOfParallelism { get; init; } = 8;
    /// <summary>How many folders step 1 lists at once. Eight took most of the share listing speed-up.</summary>
    public int ListingDegreeOfParallelism { get; init; } = 8;
    public IReadOnlyCollection<string>? Extensions { get; init; }

    public static IReadOnlyList<string> DefaultExtensions { get; } =
    [
        ".exe", ".msi", ".msp", ".msix", ".appx", ".msixbundle", ".appxbundle"
    ];

    public HashSet<string> ResolvedExtensions()
    {
        var source = Extensions is { Count: > 0 } ? Extensions : DefaultExtensions;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in source)
        {
            if (string.IsNullOrWhiteSpace(item))
                continue;
            set.Add(item.StartsWith('.') ? item.ToLowerInvariant() : "." + item.ToLowerInvariant());
        }
        return set;
    }
}

public sealed class ScanProgress
{
    public string Phase { get; init; } = "";
    public string Message { get; init; } = "";
    public string FolderCountLine { get; init; } = "";
    public string ActivityLine { get; init; } = "";
    public string TotalsLine { get; init; } = "";
    public string ScanLine { get; init; } = "";
    public int Discovered { get; init; }
    public int Read { get; init; }
    public int Total { get; init; }
    public bool Indeterminate { get; init; }
    public double Fraction { get; init; } = -1;
    public bool CensusKnown { get; init; }
    public int TopLevelFolderCount { get; init; }
    public int SubfolderCount { get; init; }
    public int ExeCount { get; init; }
    public int MsiCount { get; init; }
    public int MspCount { get; init; }
    public int PackageCount { get; init; }
    /// <summary>Top level folders whose file list is complete. Files in them may still be unread.</summary>
    public int TopLevelFoldersListed { get; init; }
    /// <summary>
    /// Top level folders with nothing left to do, including ones finished in an earlier session of a
    /// resumed scan and ones that could not be read.
    /// </summary>
    public int TopLevelFoldersFinished { get; init; }
    /// <summary>Listed top level folders a resume has already checked against the scan folder.</summary>
    public int TopLevelFoldersChecked { get; init; }
    /// <summary>Listed top level folders a resume still has to check. Zero when the scan is not checking.</summary>
    public int TopLevelFoldersToCheck { get; init; }
    /// <summary>The folder being listed or read right now. Empty when the scan has ended.</summary>
    public string CurrentFolderPath { get; init; } = "";
    /// <summary>True when <see cref="CurrentFolderPath"/> is the scan folder itself.</summary>
    public bool CurrentFolderIsRoot { get; init; }
    /// <summary>Folders that could not be read so far. It ends equal to the number of discovery errors.</summary>
    public int UnreadableCount { get; init; }
    /// <summary>Files and folders left out on purpose so far. It ends equal to the number of skipped entries.</summary>
    public int SkippedCount { get; init; }
}

public sealed class ScanResult
{
    public string RootPath { get; init; } = "";
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset FinishedAt { get; init; }
    public bool Cancelled { get; init; }
    public bool ReadSignatures { get; init; }
    public List<string> Extensions { get; init; } = [];
    public List<string> Warnings { get; init; } = [];
    public List<string> DiscoveryErrors { get; init; } = [];
    /// <summary>Files and folders that were found and left out on purpose, each with the reason.</summary>
    public List<SkippedEntry> SkippedEntries { get; init; } = [];
    public bool CensusKnown { get; init; }
    public int TopLevelFolderCount { get; init; }
    /// <summary>Top level folders with nothing left to do when the scan ended.</summary>
    public int TopLevelFoldersFinished { get; init; }
    public int SubfolderCount { get; init; }
    public int ExeCount { get; init; }
    public int MsiCount { get; init; }
    public int MspCount { get; init; }
    public int PackageCount { get; init; }
    public IReadOnlyList<ProgramRecord> Programs { get; init; } = [];
}

public sealed class ScanExport
{
    public const string HowToUseText =
        "Each item in programs is one file from the share. aiBrief is a plain-language evidence card. " +
        "searchQueries are suggested lookups, not facts. bestVersion is the best candidate extracted from the file or its path, " +
        "with bestVersionSource and bestVersionConfidence. evidence lists every candidate. " +
        "This file does not prove which version is published. Ask the assistant to search the vendor and confirm or correct the version, " +
        "especially when needsAttention is true. attentionReasons then says why, each with a code, a summary, a detail, and the sources involved: " +
        "read-error, no-version, placeholder-version (1.0.0.0 or 0.0.0.0 style defaults), low-confidence (only a guess from a name or a folder), " +
        "or conflicting-guesses (the file has no usable version of its own and the names around it disagree, which also sets versionDisagreement). " +
        "versionDifferences lists sources that differ from the chosen version, for information only: a folder name, a file name, a product name, " +
        "FileVersion against ProductVersion, or the numeric PE version. Those usually differ by design and do not set needsAttention, " +
        "but file-name-differs can reveal a renamed or mislabelled installer. " +
        "discoveryErrors lists folders that could not be read. skippedEntries lists files and folders that were found and left out on purpose, " +
        "each with a path, a kind, a code and a reason: online-only (reading the file would download it), app-alias, " +
        "folder-link (a junction or symbolic link that was not followed), or folder-repeat (the same folder reached a second time). " +
        "Programs behind either list are not in this pack. " +
        "File system dates are not release dates. A file hash was not calculated. Download URLs come from Mark of the Web and have had query strings removed.";

    public static string CurrentToolVersion { get; } =
        typeof(ScanExport).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    public string Tool { get; set; } = "Program Finder";
    public string ToolVersion { get; set; } = CurrentToolVersion;
    public int SchemaVersion { get; set; } = 1;
    public string? HowToUseWithAi { get; set; } = HowToUseText;
    public string? RootPath { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset FinishedAt { get; set; }
    public bool Cancelled { get; set; }
    public bool ReadSignatures { get; set; }
    public List<string> Extensions { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    public List<string> DiscoveryErrors { get; set; } = [];
    /// <summary>
    /// Files and folders that were found and left out on purpose. Packs written before this existed
    /// omit the field and load with an empty list.
    /// </summary>
    public List<SkippedEntry> SkippedEntries { get; set; } = [];
    public bool CensusKnown { get; set; }
    public int TopLevelFolderCount { get; set; }
    public int SubfolderCount { get; set; }
    public int ExeCount { get; set; }
    public int MsiCount { get; set; }
    public int MspCount { get; set; }
    public int PackageCount { get; set; }
    public string? Filter { get; set; }
    public int TotalScanned { get; set; }
    public int ProgramCount { get; set; }
    /// <summary>
    /// True when this pack was written while a scan was still reading files.
    /// Older packs omit the field and load as false.
    /// </summary>
    public bool InProgress { get; set; }
    public List<ProgramRecord> Programs { get; set; } = [];

    public const string InProgressNote =
        "This pack was exported while the scan was still in progress. It contains the files read so far.";
}

public sealed class ScanResume
{
    public IReadOnlyCollection<string> CompletedFolderPaths { get; init; } = [];
    public bool RootFilesComplete { get; init; }
    public IReadOnlyCollection<string> ReadFilePaths { get; init; } = [];
    public IReadOnlyList<ScanResumeFolder> DiscoveredFolders { get; init; } = [];
    public bool CensusKnown { get; init; }
    public int TopLevelFolderCount { get; init; }
    public IReadOnlyList<string> TopLevelFolderPaths { get; init; } = [];
    public int SubfolderCount { get; init; }
    public int ExeCount { get; init; }
    public int MsiCount { get; init; }
    public int MspCount { get; init; }
    public int PackageCount { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public IReadOnlyList<string> DiscoveryErrors { get; init; } = [];
    public IReadOnlyList<SkippedEntry> SkippedEntries { get; init; } = [];
    /// <summary>Listing inside a top level folder that had not finished when the scan stopped.</summary>
    public ScanListingProgress? PartialListing { get; init; }
    /// <summary>Every unfinished listing. Several folders can be in progress when step 1 lists more than one at a time.</summary>
    public IReadOnlyList<ScanListingProgress> PartialListings { get; init; } = [];
    /// <summary>When the saved scan was last written. Folders older than this are not listed again.</summary>
    public DateTime SavedWriteTimeUtc { get; init; }
    public IReadOnlyDictionary<string, long> DirectoryWriteTicks { get; init; } =
        new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
}

public sealed class ScanResumeFolder
{
    public string Path { get; init; } = "";
    public string Name { get; init; } = "";
    public bool IsTopLevel { get; init; }
    public bool IsRootFiles { get; init; }
    public bool ReadComplete { get; init; }
    public int Subfolders { get; init; }
    public int Exe { get; init; }
    public int Msi { get; init; }
    public int Msp { get; init; }
    public int Packages { get; init; }
    public IReadOnlyList<string> Files { get; init; } = [];
}
