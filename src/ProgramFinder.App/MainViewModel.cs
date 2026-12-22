using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using ProgramFinder.Core;

namespace ProgramFinder.App;

public sealed class FactRow
{
    public required string Label { get; init; }
    public required string Value { get; init; }
}

public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly SoftwareFileScanner _scanner = new();
    private ICollectionView? _view;
    private ScanResult? _result;
    private string _rootPath = "";
    private string _filterText = "";
    private bool _isScanning;
    private bool _includeExe = true;
    private bool _includeMsi = true;
    private bool _includeMsp = true;
    private bool _includePackages = true;
    private bool _readSignatures = true;
    private string _progressMessage = "Choose a software folder and scan.";
    private double _progressValue;
    private bool _progressIndeterminate;
    private bool _showProgress;
    private string? _bannerText;
    private string? _bannerKind;
    private string _summaryText = "0 programs";
    private string _emptyText = "Choose a software folder and scan, or load a scan file to search it.";
    private bool _showEmptyState = true;
    private bool _showStatus;
    private bool _isPaused;
    private string _folderCountLine = "";
    private string _activityLine = "";
    private string _totalsLine = "";
    private string _scanLine = "";
    private string _elapsedLabel = "";
    private string _scanDateLabel = "";
    private string _statusNote = "";
    private bool _hasDiff;
    private string _addedCaption = "Added";
    private string _missingCaption = "Missing";
    private string _changedCaption = "Changed";
    private List<ProgramRecord> _added = [];
    private List<ProgramRecord> _missing = [];
    private List<ProgramRecord> _changed = [];
    private readonly ScanClock _clock = new();
    private readonly ScanProgressBoard _board = new();
    private ScanProgress? _lastProgress;
    private DateTimeOffset? _scanOrigin;
    private string _currentFolderLine = "";
    private string _remainingLabel = "";
    private string _unreadableLine = "";
    private bool _askToLoadLastScan = true;
    private bool _resumeItemAvailable;
    private bool _liveCensusKnown;
    private int _liveTopLevelFolderCount;
    private int _liveSubfolderCount;
    private int _liveExeCount;
    private int _liveMsiCount;
    private int _liveMspCount;
    private int _livePackageCount;
    private bool _liveReadSignatures = true;
    private List<string> _liveExtensions = [];
    private ProgramRecord? _selected;
    private string _selectedTitle = "Select a program";
    private string _selectedVersion = "";
    private string _selectedMeta = "Version evidence and the AI card show up here.";

    public MainViewModel()
    {
        Records = [];
        SelectedFacts = [];
        SelectedEvidence = [];
        SelectedAttention = [];
        SelectedDifferences = [];
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<ProgramRecord> Records { get; }
    public ObservableCollection<FactRow> SelectedFacts { get; }
    public ObservableCollection<string> SelectedEvidence { get; }
    public ObservableCollection<string> SelectedAttention { get; }
    public ObservableCollection<string> SelectedDifferences { get; }
    public bool HasSelectedAttention => SelectedAttention.Count > 0;
    public bool HasSelectedDifferences => SelectedDifferences.Count > 0;

    public string RootPath
    {
        get => _rootPath;
        set
        {
            if (!Set(ref _rootPath, value))
                return;
            Raise(nameof(CanScan));
        }
    }

    public string FilterText
    {
        get => _filterText;
        set
        {
            if (!Set(ref _filterText, value))
                return;
            _view?.Refresh();
            if (Selected != null && !Matches(Selected))
                Selected = null;
            UpdateSummary();
        }
    }

    public bool IncludeExe { get => _includeExe; set => Set(ref _includeExe, value); }
    public bool IncludeMsi { get => _includeMsi; set => Set(ref _includeMsi, value); }
    public bool IncludeMsp { get => _includeMsp; set => Set(ref _includeMsp, value); }
    public bool IncludePackages { get => _includePackages; set => Set(ref _includePackages, value); }
    public bool ReadSignatures { get => _readSignatures; set => Set(ref _readSignatures, value); }

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (!Set(ref _isScanning, value))
                return;
            Raise(nameof(CanScan));
            Raise(nameof(CanCancel));
            Raise(nameof(CanPause));
            Raise(nameof(CanResume));
            Raise(nameof(CanEdit));
            Raise(nameof(CanOpen));
            Raise(nameof(CanExport));
            Raise(nameof(CanResumeSaved));
        }
    }

    public bool CanScan => !IsScanning && !string.IsNullOrWhiteSpace(RootPath);
    public bool CanCancel => IsScanning;
    public bool CanPause => IsScanning && !IsPaused;
    public bool CanResume => IsScanning && IsPaused;
    public bool CanEdit => !IsScanning;
    public bool CanOpen => !IsScanning;
    public bool CanExport => Records.Count > 0;
    public bool CanResumeSaved => !IsScanning && _resumeItemAvailable;
    public bool AskToLoadLastScan => _askToLoadLastScan;
    public bool HasFileType => IncludeExe || IncludeMsi || IncludeMsp || IncludePackages;
    public bool HasSelection => Selected != null;

    public string ProgressMessage { get => _progressMessage; private set => Set(ref _progressMessage, value); }
    public double ProgressValue { get => _progressValue; private set => Set(ref _progressValue, value); }
    public bool ProgressIndeterminate { get => _progressIndeterminate; private set => Set(ref _progressIndeterminate, value); }
    public bool ShowProgress { get => _showProgress; private set => Set(ref _showProgress, value); }
    public bool ShowStatus { get => _showStatus; private set => Set(ref _showStatus, value); }
    public string FolderCountLine { get => _folderCountLine; private set => Set(ref _folderCountLine, value); }
    public string ActivityLine { get => _activityLine; private set => Set(ref _activityLine, value); }
    public string TotalsLine { get => _totalsLine; private set => Set(ref _totalsLine, value); }
    public string ScanLine { get => _scanLine; private set => Set(ref _scanLine, value); }
    public string CurrentFolderLine { get => _currentFolderLine; private set => Set(ref _currentFolderLine, value); }
    public string RemainingLabel { get => _remainingLabel; private set => Set(ref _remainingLabel, value); }
    public string UnreadableLine { get => _unreadableLine; private set => Set(ref _unreadableLine, value); }
    public string ElapsedLabel { get => _elapsedLabel; private set => Set(ref _elapsedLabel, value); }
    public string ScanDateLabel { get => _scanDateLabel; private set => Set(ref _scanDateLabel, value); }
    public string StatusNote { get => _statusNote; private set => Set(ref _statusNote, value); }
    public string EmptyText { get => _emptyText; private set => Set(ref _emptyText, value); }
    public bool HasDiff { get => _hasDiff; private set => Set(ref _hasDiff, value); }
    public string AddedCaption { get => _addedCaption; private set => Set(ref _addedCaption, value); }
    public string MissingCaption { get => _missingCaption; private set => Set(ref _missingCaption, value); }
    public string ChangedCaption { get => _changedCaption; private set => Set(ref _changedCaption, value); }

    public bool IsPaused
    {
        get => _isPaused;
        private set
        {
            if (!Set(ref _isPaused, value))
                return;
            Raise(nameof(CanPause));
            Raise(nameof(CanResume));
        }
    }
    public string? BannerText { get => _bannerText; private set => Set(ref _bannerText, value); }
    public string? BannerKind { get => _bannerKind; private set => Set(ref _bannerKind, value); }
    public string SummaryText { get => _summaryText; private set => Set(ref _summaryText, value); }
    public bool ShowEmptyState { get => _showEmptyState; private set => Set(ref _showEmptyState, value); }
    public string SelectedTitle { get => _selectedTitle; private set => Set(ref _selectedTitle, value); }
    public string SelectedVersion { get => _selectedVersion; private set => Set(ref _selectedVersion, value); }
    public string SelectedMeta { get => _selectedMeta; private set => Set(ref _selectedMeta, value); }
    public string? SelectedBrief => Selected?.AiBrief;
    public string LogFolder => ProgramFinderPaths.Logs;

    public ProgramRecord? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value))
                return;
            RebuildSelection();
            Raise(nameof(HasSelection));
            Raise(nameof(SelectedBrief));
        }
    }

    public void Attach(ICollectionView view)
    {
        _view = view;
        view.Filter = item => item is ProgramRecord record && Matches(record);
    }

    public void LoadSettings()
    {
        var settings = UserSettingsStore.Load();
        if (!string.IsNullOrWhiteSpace(settings.LastRootPath))
            RootPath = settings.LastRootPath;
        IncludeExe = settings.IncludeExe;
        IncludeMsi = settings.IncludeMsi;
        IncludeMsp = settings.IncludeMsp;
        IncludePackages = settings.IncludePackages;
        ReadSignatures = settings.ReadSignatures;
        _askToLoadLastScan = settings.AskToLoadLastScan;
    }

    public string? RememberSettings() => UserSettingsStore.Save(new UserSettings
    {
        LastRootPath = RootPath.Trim(),
        IncludeExe = IncludeExe,
        IncludeMsi = IncludeMsi,
        IncludeMsp = IncludeMsp,
        IncludePackages = IncludePackages,
        ReadSignatures = ReadSignatures,
        AskToLoadLastScan = _askToLoadLastScan
    });

    public string? SetAskToLoadLastScan(bool ask)
    {
        _askToLoadLastScan = ask;
        return RememberSettings();
    }

    public void RefreshSavedScan()
    {
        var saved = ScanCheckpoint.Examine(ProgramFinderPaths.Resume);
        // Files that cannot be read keep the menu item alive, so choosing it can say where they are.
        _resumeItemAvailable = saved.IsUnfinished || SavedScanText.Problem(saved) != null;
        Raise(nameof(CanResumeSaved));
    }

    /// <summary>
    /// The result of a resumed scan holds only the files read in this session. The log and the
    /// finished screen are about the whole scan, so they get every row in the list.
    /// </summary>
    public ScanResult WithEveryRow(ScanResult result) => new()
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
        TopLevelFoldersFinished = result.TopLevelFoldersFinished,
        SubfolderCount = result.SubfolderCount,
        ExeCount = result.ExeCount,
        MsiCount = result.MsiCount,
        MspCount = result.MspCount,
        PackageCount = result.PackageCount,
        Programs = Records.ToList()
    };

    public ScanRequest BuildRequest()
    {
        var extensions = new List<string>();
        if (IncludeExe)
            extensions.Add(".exe");
        if (IncludeMsi)
            extensions.Add(".msi");
        if (IncludeMsp)
            extensions.Add(".msp");
        if (IncludePackages)
        {
            extensions.Add(".msix");
            extensions.Add(".appx");
            extensions.Add(".msixbundle");
            extensions.Add(".appxbundle");
        }

        return new ScanRequest
        {
            RootPath = RootPath.Trim(),
            ReadSignatures = ReadSignatures,
            Extensions = extensions,
            MaxDegreeOfParallelism = 6
        };
    }

    public void BeginScan()
    {
        Records.Clear();
        Selected = null;
        ClearDiff();
        _scanOrigin = DateTimeOffset.Now;
        _clock.Start(_scanOrigin.Value);
        _board.Reset();
        _lastProgress = null;
        _liveCensusKnown = false;
        _liveTopLevelFolderCount = 0;
        _liveSubfolderCount = 0;
        _liveExeCount = 0;
        _liveMsiCount = 0;
        _liveMspCount = 0;
        _livePackageCount = 0;
        CaptureLiveRequest();
        IsPaused = false;
        IsScanning = true;
        ShowProgress = true;
        ShowStatus = true;
        ProgressIndeterminate = true;
        ProgressValue = 0;
        StatusNote = "";
        EmptyText = "Choose a software folder and scan, or load a scan file to search it.";
        FolderCountLine = ScanStatus.FoldersFound(0);
        ActivityLine = "Listing the folders directly inside the scan folder…";
        TotalsLine = "";
        ScanLine = "";
        CurrentFolderLine = "";
        RemainingLabel = ScanProgressBoard.EstimatingText;
        UnreadableLine = ScanProgressBoard.UnreadableLine(0, running: true);
        ProgressMessage = ActivityLine;
        ScanDateLabel = "Scan date " + _scanOrigin.Value.ToLocalTime().ToString("dd/MM/yy");
        ElapsedLabel = "Elapsed 00:00:00";
        ShowEmptyState = false;
        if (BannerKind == "error")
            ShowBanner(null, null);
        UpdateSummary();
    }

    public void ApplyProgress(ScanProgress progress)
    {
        // Updates are posted to this thread, so one can arrive after the scan has ended.
        if (!IsScanning)
            return;
        _lastProgress = progress;
        ProgressMessage = progress.Message;
        FolderCountLine = progress.FolderCountLine;
        ActivityLine = progress.ActivityLine;
        TotalsLine = progress.TotalsLine;
        ShowBoard();
        if (progress.Fraction >= 0)
        {
            ProgressIndeterminate = false;
            ProgressValue = Math.Clamp(progress.Fraction * 100d, 0, 100);
        }
        else
        {
            ProgressIndeterminate = progress.Indeterminate;
        }

        _liveCensusKnown = progress.CensusKnown;
        _liveTopLevelFolderCount = progress.TopLevelFolderCount;
        _liveSubfolderCount = progress.SubfolderCount;
        _liveExeCount = progress.ExeCount;
        _liveMsiCount = progress.MsiCount;
        _liveMspCount = progress.MspCount;
        _livePackageCount = progress.PackageCount;
    }

    public TimeSpan ActiveElapsed => _clock.Active(DateTimeOffset.Now);

    public TimeSpan PausedElapsed => _clock.Paused(DateTimeOffset.Now);

    public void TickClock()
    {
        if (!_clock.IsRunning)
            return;
        ElapsedLabel = "Elapsed " + FormatElapsed(ActiveElapsed);
        // Between updates from the scanner the estimate still has to follow the clock.
        ShowBoard();
    }

    public void SetPaused(bool paused)
    {
        if (paused)
        {
            _clock.Pause(DateTimeOffset.Now);
        }
        else if (_clock.IsPaused)
        {
            _clock.Resume(DateTimeOffset.Now);
            TickClock();
        }

        IsPaused = paused;
    }

    private void ShowBoard()
    {
        if (!IsScanning || _lastProgress == null)
            return;
        var lines = _board.Update(_lastProgress, ActiveElapsed, _clock.IsPaused);
        // While the scan folder is still being listed there is no count yet. Keep what is showing.
        if (lines.Folders.Length > 0)
            ScanLine = lines.Folders;
        if (lines.CurrentFolder.Length > 0)
            CurrentFolderLine = lines.CurrentFolder;
        RemainingLabel = lines.Remaining;
        UnreadableLine = lines.Unreadable;
    }

    public void Complete(ScanResult result)
    {
        _result = result;
        StopClock();
        StatusNote = "";
        IsPaused = false;
        IsScanning = false;
        ShowProgress = false;
        ShowStatus = true;
        ProgressValue = 100;
        var leftOut = ScanProgressBoard.LeftOutBanner(result.DiscoveryErrors.Count, result.SkippedEntries);
        if (leftOut != null)
            ShowBanner("warning", leftOut);

        if (result.CensusKnown)
        {
            FolderCountLine = result.TopLevelFolderCount == 0 && result.Programs.Count > 0
                ? "No top level folders. Files sit directly in the selected folder."
                : ScanStatus.FoldersFound(result.TopLevelFolderCount);
            TotalsLine = ScanStatus.Totals(result.SubfolderCount, result.MsiCount, result.ExeCount, result.MspCount, result.PackageCount, complete: true);
        }

        var ended = result.Cancelled ? "Scan cancelled." : "Scan finished.";
        var finished = result.CensusKnown
            ? ScanProgressBoard.FinishedLine(result.TopLevelFoldersFinished, result.TopLevelFolderCount)
            : "";
        ScanLine = finished.Length == 0 ? ended : $"{ended} {finished}.";
        CurrentFolderLine = "";
        RemainingLabel = "";
        UnreadableLine = ScanProgressBoard.LeftOutLine(result.DiscoveryErrors.Count, result.SkippedEntries.Count, running: false);
        ActivityLine = result.Cancelled
            ? $"{Records.Count:N0} files were read."
            : Records.Count == 0
                ? "No executables or installer packages were found."
                : $"{Records.Count:N0} files read.";
        ProgressMessage = ended + " " + ActivityLine;
        ApplySort();
        UpdateSummary();
    }

    public void Fail(string message)
    {
        StopClock();
        IsPaused = false;
        IsScanning = false;
        ShowProgress = false;
        ScanLine = "Scan stopped.";
        CurrentFolderLine = "";
        RemainingLabel = "";
        UnreadableLine = ScanProgressBoard.LeftOutLine(_lastProgress?.UnreadableCount ?? 0, _lastProgress?.SkippedCount ?? 0, running: false);
        ProgressMessage = "Scan stopped.";
        ShowBanner("error", message);
        UpdateSummary();
    }

    public void Note(string message) => StatusNote = message;

    public void ShowBanner(string? kind, string? text)
    {
        BannerKind = kind;
        BannerText = text;
    }

    public void LoadExport(ScanExport export)
    {
        Records.Clear();
        foreach (var program in export.Programs)
            Records.Add(program);
        _result = new ScanResult
        {
            RootPath = export.RootPath ?? "",
            StartedAt = export.StartedAt,
            FinishedAt = export.FinishedAt,
            Cancelled = export.Cancelled,
            ReadSignatures = export.ReadSignatures,
            Extensions = export.Extensions,
            Warnings = export.Warnings,
            DiscoveryErrors = export.DiscoveryErrors,
            SkippedEntries = export.SkippedEntries,
            CensusKnown = export.CensusKnown,
            TopLevelFolderCount = export.TopLevelFolderCount,
            SubfolderCount = export.SubfolderCount,
            ExeCount = export.ExeCount,
            MsiCount = export.MsiCount,
            MspCount = export.MspCount,
            PackageCount = export.PackageCount,
            Programs = export.Programs
        };
        if (!string.IsNullOrWhiteSpace(export.RootPath))
            RootPath = export.RootPath;
        ClearDiff();
        ShowRememberedScan(export);
        ActivityLine = $"{Records.Count:N0} programs loaded. Use the filter to search this list.";
        ScanLine = "Loaded scan";
        ProgressMessage = ActivityLine;
        StatusNote = "";
        EmptyText = "Choose a software folder and scan, or load a scan file to search it.";
        ApplySort();
        if (export.SchemaVersion > 1)
            ShowBanner("warning", "This pack was written by a newer Program Finder. Some fields may not show.");
        UpdateSummary();
    }

    public void ShowDifference(ScanExport earlier, ScanExport later, string earlierName, string laterName)
    {
        var diff = ScanDiff.Compare(earlier.Programs, later.Programs);
        _added = diff.Added;
        _missing = diff.Missing;
        _changed = diff.Changed;
        AddedCaption = $"Added ({_added.Count:N0})";
        MissingCaption = $"Missing ({_missing.Count:N0})";
        ChangedCaption = $"Changed ({_changed.Count:N0})";
        HasDiff = true;
        _result = new ScanResult
        {
            RootPath = later.RootPath ?? earlier.RootPath ?? "",
            StartedAt = later.StartedAt,
            FinishedAt = later.FinishedAt,
            ReadSignatures = later.ReadSignatures,
            Extensions = later.Extensions,
            Warnings = later.Warnings,
            DiscoveryErrors = later.DiscoveryErrors,
            SkippedEntries = later.SkippedEntries,
            Programs = later.Programs
        };
        ShowRememberedScan(later);
        FolderCountLine = $"Comparing {earlierName} with {laterName}";
        TotalsLine = $"{_added.Count:N0} added, {_missing.Count:N0} missing, {_changed.Count:N0} changed";
        StatusNote = "";
        ShowDiffSlice("Added");
    }

    public void ShowDiffSlice(string kind)
    {
        var records = kind switch
        {
            "Missing" => _missing,
            "Changed" => _changed,
            _ => _added
        };
        ScanLine = kind switch
        {
            "Missing" => "Showing files missing since the earlier scan.",
            "Changed" => "Showing files whose version, size, or modified date changed.",
            _ => "Showing files added since the earlier scan."
        };
        ActivityLine = records.Count == 0
            ? "Nothing in this view."
            : $"{records.Count:N0} files. Use the filter to search this list.";
        EmptyText = "Nothing in this view.";
        ProgressMessage = ScanLine;
        ReplaceRecords(records);
    }

    /// <param name="liveLeftOut">
    /// During a scan, the folders that could not be read and the entries skipped so far. The lists of
    /// the scan shown before this one are never used for a scan that is still running.
    /// </param>
    public ScanExport BuildExport((List<string> DiscoveryErrors, List<SkippedEntry> SkippedEntries)? liveLeftOut = null)
    {
        var visible = VisiblePrograms();
        var result = _result;
        var inProgress = IsScanning;
        var warnings = (result?.Warnings ?? []).ToList();
        if (inProgress)
        {
            warnings.RemoveAll(item => item.Contains("still in progress", StringComparison.OrdinalIgnoreCase));
            warnings.Add(ScanExport.InProgressNote);
        }

        return new ScanExport
        {
            RootPath = result?.RootPath ?? RootPath.Trim(),
            StartedAt = inProgress ? (_scanOrigin ?? DateTimeOffset.Now) : (result?.StartedAt ?? DateTimeOffset.Now),
            FinishedAt = inProgress ? DateTimeOffset.Now : (result?.FinishedAt ?? DateTimeOffset.Now),
            Cancelled = inProgress ? false : (result?.Cancelled ?? false),
            ReadSignatures = inProgress ? _liveReadSignatures : (result?.ReadSignatures ?? ReadSignatures),
            Extensions = inProgress ? _liveExtensions.ToList() : (result?.Extensions?.ToList() ?? []),
            Warnings = warnings,
            DiscoveryErrors = inProgress ? (liveLeftOut?.DiscoveryErrors ?? []) : (result?.DiscoveryErrors?.ToList() ?? []),
            SkippedEntries = inProgress ? (liveLeftOut?.SkippedEntries ?? []) : (result?.SkippedEntries?.ToList() ?? []),
            CensusKnown = inProgress ? _liveCensusKnown : (result?.CensusKnown ?? false),
            TopLevelFolderCount = inProgress ? _liveTopLevelFolderCount : (result?.TopLevelFolderCount ?? 0),
            SubfolderCount = inProgress ? _liveSubfolderCount : (result?.SubfolderCount ?? 0),
            ExeCount = inProgress ? _liveExeCount : (result?.ExeCount ?? 0),
            MsiCount = inProgress ? _liveMsiCount : (result?.MsiCount ?? 0),
            MspCount = inProgress ? _liveMspCount : (result?.MspCount ?? 0),
            PackageCount = inProgress ? _livePackageCount : (result?.PackageCount ?? 0),
            Filter = string.IsNullOrWhiteSpace(FilterText) ? null : FilterText.Trim(),
            TotalScanned = Records.Count,
            InProgress = inProgress,
            HowToUseWithAi = inProgress
                ? ScanExport.InProgressNote + " " + ScanExport.HowToUseText
                : ScanExport.HowToUseText,
            Programs = visible
        };
    }

    /// <summary>Drops rows whose files were gone when the resumed scan re-checked the folders.</summary>
    public void KeepSavedRows(IReadOnlyList<ProgramRecord> programs)
    {
        var keep = new HashSet<string>(programs.Select(program => program.FullPath), StringComparer.OrdinalIgnoreCase);
        for (var i = Records.Count - 1; i >= 0; i--)
        {
            if (!keep.Contains(Records[i].FullPath))
                Records.RemoveAt(i);
        }

        UpdateSummary();
    }

    public void LoadSavedScan(ScanCheckpointSnapshot snapshot)
    {
        var state = snapshot.State;
        Records.Clear();
        Selected = null;
        foreach (var program in snapshot.Programs)
            Records.Add(program);
        _result = ResultFromCheckpoint(snapshot);
        ApplyCheckpointOptions(state);
        ClearDiff();
        _clock.Load(TimeSpan.FromTicks(state.ActiveElapsedTicks));
        _lastProgress = null;
        IsPaused = false;
        IsScanning = false;
        ShowProgress = false;
        ShowStatus = true;
        StatusNote = "";
        var savedFinished = state.Complete || !state.CensusKnown
            ? ""
            : ScanProgressBoard.FinishedLine(ScanProgressBoard.FinishedInSavedScan(state), state.TopLevelFolderCount);
        ScanLine = savedFinished.Length == 0 ? "Loaded scan" : $"Loaded an unfinished scan. {savedFinished}.";
        CurrentFolderLine = "";
        RemainingLabel = "";
        UnreadableLine = ScanProgressBoard.LeftOutLine(state.DiscoveryErrors.Count, state.SkippedEntries.Count, running: false);
        ActivityLine = state.Complete
            ? $"{Records.Count:N0} programs loaded. Use the filter to search this list."
            : SavedScanText.LoadedUnfinished(state, Records.Count);
        ProgressMessage = ActivityLine;
        EmptyText = "Choose a software folder and scan, or load a scan file to search it.";
        ScanDateLabel = state.StartedAt == default
            ? ""
            : "Scan date " + state.StartedAt.ToLocalTime().ToString("dd/MM/yy");
        ElapsedLabel = "Elapsed " + FormatElapsed(ActiveElapsed);
        if (state.CensusKnown)
        {
            FolderCountLine = state.TopLevelFolderCount == 0 && Records.Count > 0
                ? "No top level folders. Files sit directly in the selected folder."
                : ScanStatus.FoldersFound(state.TopLevelFolderCount);
            TotalsLine = ScanStatus.Totals(state.SubfolderCount, state.MsiCount, state.ExeCount, state.MspCount, state.PackageCount, complete: state.Complete);
        }
        else
        {
            FolderCountLine = "";
            TotalsLine = "";
        }

        ApplySort();
        UpdateSummary();
        RefreshSavedScan();
    }

    public void BeginContinuedScan(ScanCheckpointSnapshot snapshot)
    {
        LoadSavedScan(snapshot);
        var state = snapshot.State;
        _scanOrigin = state.StartedAt == default ? DateTimeOffset.Now : state.StartedAt;
        _clock.Start(DateTimeOffset.Now, TimeSpan.FromTicks(state.ActiveElapsedTicks));
        _board.Reset();
        _lastProgress = null;
        IsPaused = false;
        _liveCensusKnown = state.CensusKnown;
        _liveTopLevelFolderCount = state.TopLevelFolderCount;
        _liveSubfolderCount = state.SubfolderCount;
        _liveExeCount = state.ExeCount;
        _liveMsiCount = state.MsiCount;
        _liveMspCount = state.MspCount;
        _livePackageCount = state.PackageCount;
        CaptureLiveRequest();
        IsScanning = true;
        ShowProgress = true;
        ShowStatus = true;
        ProgressIndeterminate = true;
        ProgressValue = 0;
        ShowEmptyState = false;
        StatusNote = "Resumed scan";
        // Shown until the scanner has checked the scan folder and reports its own count.
        var alreadyFinished = state.CensusKnown
            ? ScanProgressBoard.FinishedLine(ScanProgressBoard.FinishedInSavedScan(state), state.TopLevelFolderCount)
            : "";
        ScanLine = alreadyFinished.Length == 0 ? "Resumed scan" : alreadyFinished + " in the saved scan";
        CurrentFolderLine = "";
        RemainingLabel = ScanProgressBoard.EstimatingText;
        UnreadableLine = ScanProgressBoard.LeftOutLine(state.DiscoveryErrors.Count, state.SkippedEntries.Count, running: true);
        ActivityLine = SavedScanText.Continuing(state, Records.Count);
        ProgressMessage = ActivityLine;
        ScanDateLabel = "Scan date " + _scanOrigin.Value.ToLocalTime().ToString("dd/MM/yy");
        ElapsedLabel = "Elapsed " + FormatElapsed(ActiveElapsed);
        if (BannerKind == "error")
            ShowBanner(null, null);
        UpdateSummary();
    }

    public void UpdateSummary()
    {
        var attention = Records.Count(record => record.NeedsAttention);
        var visible = _view?.Cast<object>().Count() ?? Records.Count;
        SummaryText = string.IsNullOrWhiteSpace(FilterText)
            ? $"{Records.Count:N0} programs · {attention:N0} need a closer look"
            : $"{visible:N0} shown of {Records.Count:N0} · {attention:N0} need a closer look";
        ShowEmptyState = !IsScanning && Records.Count == 0;
        Raise(nameof(CanExport));
    }

    public Task<ScanResult> ScanAsync(
        IProgress<ScanProgress> progress,
        Action<ProgramRecord> onRecord,
        CancellationToken cancellationToken,
        ScanControl? control = null,
        ScanResume? resume = null,
        ScanCheckpoint? checkpoint = null) =>
        _scanner.ScanAsync(BuildRequest(), progress, onRecord, cancellationToken, control, resume, checkpoint);

    private void ShowRememberedScan(ScanExport export)
    {
        ShowStatus = true;
        // The working time of the last scan stays in the clock: closing the window saves it again.
        _clock.Stop(DateTimeOffset.Now);
        _lastProgress = null;
        CurrentFolderLine = "";
        RemainingLabel = "";
        UnreadableLine = ScanProgressBoard.LeftOutLine(export.DiscoveryErrors.Count, export.SkippedEntries.Count, running: false);
        if (export.StartedAt != default)
        {
            ScanDateLabel = "Scan date " + export.StartedAt.ToLocalTime().ToString("dd/MM/yy");
            var elapsed = export.FinishedAt - export.StartedAt;
            ElapsedLabel = "Elapsed " + FormatElapsed(elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed);
        }

        if (export.CensusKnown)
        {
            FolderCountLine = ScanStatus.FoldersFound(export.TopLevelFolderCount);
            TotalsLine = ScanStatus.Totals(export.SubfolderCount, export.MsiCount, export.ExeCount, export.MspCount, export.PackageCount, complete: true);
        }
        else
        {
            FolderCountLine = "";
            TotalsLine = "";
        }
    }

    private void ClearDiff()
    {
        HasDiff = false;
        _added = [];
        _missing = [];
        _changed = [];
    }

    private void ReplaceRecords(IReadOnlyList<ProgramRecord> programs)
    {
        Records.Clear();
        Selected = null;
        foreach (var program in programs)
            Records.Add(program);
        ApplySort();
        UpdateSummary();
    }

    private void StopClock()
    {
        var now = DateTimeOffset.Now;
        _clock.Stop(now);
        ElapsedLabel = "Elapsed " + FormatElapsed(_clock.Active(now));
    }

    private void CaptureLiveRequest()
    {
        var request = BuildRequest();
        _liveReadSignatures = request.ReadSignatures;
        _liveExtensions = request.ResolvedExtensions().OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void ApplyCheckpointOptions(ScanCheckpointState state)
    {
        if (!string.IsNullOrWhiteSpace(state.RootPath))
            RootPath = state.RootPath;
        var extensions = new HashSet<string>(state.Extensions, StringComparer.OrdinalIgnoreCase);
        if (extensions.Count > 0)
        {
            IncludeExe = extensions.Contains(".exe");
            IncludeMsi = extensions.Contains(".msi");
            IncludeMsp = extensions.Contains(".msp");
            IncludePackages = extensions.Contains(".msix")
                || extensions.Contains(".appx")
                || extensions.Contains(".msixbundle")
                || extensions.Contains(".appxbundle");
        }

        ReadSignatures = state.ReadSignatures;
    }

    private static ScanResult ResultFromCheckpoint(ScanCheckpointSnapshot snapshot)
    {
        var state = snapshot.State;
        return new ScanResult
        {
            RootPath = state.RootPath,
            StartedAt = state.StartedAt,
            FinishedAt = state.FinishedAt ?? state.StartedAt,
            Cancelled = state.Cancelled,
            ReadSignatures = state.ReadSignatures,
            Extensions = state.Extensions.ToList(),
            Warnings = state.Warnings.ToList(),
            DiscoveryErrors = state.DiscoveryErrors.ToList(),
            SkippedEntries = state.SkippedEntries.ToList(),
            CensusKnown = state.CensusKnown,
            TopLevelFolderCount = state.TopLevelFolderCount,
            SubfolderCount = state.SubfolderCount,
            ExeCount = state.ExeCount,
            MsiCount = state.MsiCount,
            MspCount = state.MspCount,
            PackageCount = state.PackageCount,
            Programs = snapshot.Programs
        };
    }

    private static string FormatElapsed(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
            elapsed = TimeSpan.Zero;
        return $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    }

    private List<ProgramRecord> VisiblePrograms()
    {
        if (_view == null)
            return Records.ToList();
        return _view.Cast<ProgramRecord>().ToList();
    }

    private void ApplySort()
    {
        if (_view is not ListCollectionView list)
            return;
        using (list.DeferRefresh())
        {
            list.SortDescriptions.Clear();
            list.SortDescriptions.Add(new SortDescription(nameof(ProgramRecord.RelativePath), ListSortDirection.Ascending));
        }
    }

    private bool Matches(ProgramRecord record)
    {
        var query = _filterText.Trim();
        if (query.Length == 0)
            return true;
        return Has(record.DisplayName, query)
            || Has(record.FileName, query)
            || Has(record.RelativePath, query)
            || Has(record.FullPath, query)
            || Has(record.Publisher, query)
            || Has(record.BestVersion, query)
            || Has(record.ProductName, query)
            || Has(record.Signer, query)
            || Has(record.VersionNotes, query)
            || HasReasonCode(record.AttentionReasons, query)
            || HasReasonCode(record.VersionDifferences, query)
            || Has(record.ChangeLabel, query);
    }

    private static bool HasReasonCode(List<VersionReason> reasons, string query)
    {
        foreach (var reason in reasons)
        {
            if (Has(reason.Code, query))
                return true;
        }
        return false;
    }

    private static bool Has(string? value, string query) =>
        value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;

    private void RebuildSelection()
    {
        SelectedFacts.Clear();
        SelectedEvidence.Clear();
        SelectedAttention.Clear();
        SelectedDifferences.Clear();
        var record = Selected;
        if (record == null)
        {
            SelectedTitle = "Select a program";
            SelectedVersion = "";
            SelectedMeta = "Version evidence and the AI card show up here.";
            Raise(nameof(HasSelectedAttention));
            Raise(nameof(HasSelectedDifferences));
            return;
        }

        SelectedTitle = string.IsNullOrWhiteSpace(record.DisplayName) ? record.FileName : record.DisplayName;
        SelectedVersion = string.IsNullOrWhiteSpace(record.BestVersion) ? "No version found" : record.BestVersion;
        SelectedMeta = string.Join(" · ", new[] { record.BestVersionConfidence, record.BestVersionSource }.Where(part => !string.IsNullOrWhiteSpace(part)));
        foreach (var reason in record.AttentionReasons)
            SelectedAttention.Add(reason.Detail);
        foreach (var reason in record.VersionDifferences)
            SelectedDifferences.Add(reason.Detail);
        Raise(nameof(HasSelectedAttention));
        Raise(nameof(HasSelectedDifferences));
        AddFact("Path", record.FullPath);
        AddFact("Folder", record.FolderContext);
        AddFact("File", record.FileName);
        AddFact("Kind", record.Kind);
        AddFact("Role", record.Role);
        AddFact("Size", record.SizeDisplay);
        AddFact("Modified", record.ModifiedDisplay);
        AddFact("Product", record.ProductName);
        AddFact("Description", record.FileDescription);
        AddFact("Publisher", record.Publisher);
        AddFact("Company", record.CompanyName);
        AddFact("Signer", record.Signer);
        AddFact("Signed", record.IsSigned switch { true => "Yes", false => "No", _ => null });
        AddFact("Product version", record.ProductVersion);
        AddFact("File version", record.FileVersion);
        AddFact("Architecture", record.Architecture);
        AddFact("Download URL", record.DownloadUrl);
        AddFact("Zone", record.ZoneName);
        AddFact("Product code", record.ProductCode);
        AddFact("Upgrade code", record.UpgradeCode);
        AddFact("Package identity", record.PackageIdentity);
        AddFact("Language", record.Language);
        AddFact("Read error", record.ReadError);
        foreach (var item in record.Evidence.OrderByDescending(item => item.Score))
        {
            var line = $"{item.Source}: {item.Value} ({item.Confidence})";
            if (!string.IsNullOrWhiteSpace(item.Detail))
                line += ". " + item.Detail;
            SelectedEvidence.Add(line);
        }
    }

    private void AddFact(string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            SelectedFacts.Add(new FactRow { Label = label, Value = value.Trim() });
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        Raise(name);
        return true;
    }

    private void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
