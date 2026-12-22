namespace ProgramFinder.Core;

public sealed class SoftwareFileScanner
{
    private readonly EntryProbe _probe;

    /// <param name="probe">How attributes are read. Leave out to ask Windows.</param>
    public SoftwareFileScanner(EntryProbe? probe = null) => _probe = probe ?? new EntryProbe();

    public async Task<ScanResult> ScanAsync(
        ScanRequest request,
        IProgress<ScanProgress>? progress,
        Action<ProgramRecord>? onRecord,
        CancellationToken cancellationToken,
        ScanControl? control = null,
        ScanResume? resume = null,
        ScanCheckpoint? checkpoint = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.RootPath))
            throw new ArgumentException("Choose a folder to scan.", nameof(request));

        var extensions = request.ResolvedExtensions();
        if (extensions.Count == 0)
            throw new InvalidOperationException("Choose at least one file type to scan.");

        var started = resume?.StartedAt is DateTimeOffset origin && origin != default
            ? origin
            : DateTimeOffset.Now;
        var warnings = ScanWarnings.ForRoot(request.RootPath);
        var discoveryErrors = new List<string>();
        if (resume != null)
        {
            foreach (var error in resume.DiscoveryErrors)
                discoveryErrors.Add(error);
        }

        var census = new Census { Errors = discoveryErrors };
        var entries = new EntryGate(_probe, census.Skipped);
        if (resume != null)
        {
            entries.Restore(resume.SkippedEntries);
            entries.RestoreIdentities(resume.PartialListing?.EnteredIdentities);
            if (resume.CensusKnown)
            {
                census.Known = true;
                census.TopLevelFolderCount = resume.TopLevelFolderCount;
                census.SubfolderCount = resume.SubfolderCount;
                census.Exe = resume.ExeCount;
                census.Msi = resume.MsiCount;
                census.Msp = resume.MspCount;
                census.Packages = resume.PackageCount;
            }
        }
        var status = new Status();
        var pace = new ProgressPace(progress);
        if (resume != null && resume.CensusKnown)
        {
            status.Phase = "Checking";
            status.FolderCount = ScanStatus.FoldersFound(resume.TopLevelFolderCount);
            status.Activity = "Checking the scan folder for folders that were not finished…";
            status.CurrentFolder = request.RootPath;
            status.CurrentIsRoot = true;
            status.TopLevelToCheck = resume.TopLevelFolderCount;
        }
        else
        {
            status.Phase = "Listing";
            status.FolderCount = ScanStatus.FoldersFound(0);
            status.Activity = resume == null
                ? "Listing the folders directly inside the scan folder…"
                : "Checking the scan folder for folders that were not finished…";
        }
        status.Indeterminate = true;
        status.Fraction = -1;
        Publish(pace, status, census, force: true);

        var already = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (resume != null)
        {
            foreach (var path in resume.ReadFilePaths)
            {
                if (!string.IsNullOrWhiteSpace(path))
                    already.Add(Normalize(path));
            }
        }

        try
        {
            await Task.Run(() =>
            {
                if (resume == null)
                    Discover(request.RootPath, extensions, discoveryErrors, census, entries, status, pace, control, cancellationToken, checkpoint, request, started);
                else
                    DiscoverResume(request.RootPath, extensions, discoveryErrors, census, entries, status, pace, control, cancellationToken, resume, already, checkpoint);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (census.CountingTopLevel || census.Listing == null)
                census.DropUnfinishedListing();
            else
                checkpoint?.Flush();
            checkpoint?.Finish(true, CensusOf(census), discoveryErrors, DateTimeOffset.Now, census.Skipped);
            return Build(request, started, warnings, discoveryErrors, census, [], cancelled: true);
        }

        var folders = census.Folders;
        var workFiles = 0;
        var alreadyInWork = 0;
        foreach (var folder in folders)
        {
            workFiles += folder.Files.Count;
            if (already.Count == 0)
                continue;
            foreach (var file in folder.Files)
            {
                if (already.Contains(Normalize(file)))
                    alreadyInWork++;
            }
        }

        var discoveredTotal = census.Exe + census.Msi + census.Msp + census.Packages;
        var totalFiles = Math.Max(discoveredTotal, workFiles);
        // Files in folders that already finished are not in the work list. Count them as done
        // so the progress bar continues instead of starting over.
        var read = alreadyInWork + Math.Max(0, totalFiles - workFiles);
        if (totalFiles == 0)
        {
            status.CurrentFolder = "";
            status.CurrentIsRoot = false;
            status.Phase = "Finished";
            status.Activity = "No executables or installer packages were found.";
            status.Totals = ScanStatus.Totals(census.SubfolderCount, census.Msi, census.Exe, census.Msp, census.Packages, complete: true);
            status.Indeterminate = false;
            status.Fraction = 1;
            Publish(pace, status, census, force: true);
            checkpoint?.Finish(false, CensusOf(census), discoveryErrors, DateTimeOffset.Now, census.Skipped);
            return Build(request, started, warnings, discoveryErrors, census, [], cancelled: false);
        }

        var records = new List<ProgramRecord>(Math.Max(0, totalFiles - read));
        var gate = new object();
        var cancelled = false;
        var parallel = Math.Clamp(request.MaxDegreeOfParallelism, 1, 16);
        var topIndex = census.FinishedEarlier;

        // MSI and MSP reads stay on one STA thread. The reader must not wait on this same thread.
        using var installerThread = new StaThread();
        try
        {
            foreach (var folder in folders)
            {
                cancellationToken.ThrowIfCancellationRequested();
                control?.Wait(cancellationToken);
                if (folder.IsTopLevel)
                    topIndex++;

                var databases = new List<string>();
                var others = new List<string>();
                var skipped = 0;
                foreach (var file in folder.Files)
                {
                    if (already.Count > 0 && already.Contains(Normalize(file)))
                    {
                        skipped++;
                        continue;
                    }

                    if (IsDatabase(file))
                        databases.Add(file);
                    else
                        others.Add(file);
                }

                var folderRead = skipped;
                var readingRoot = folder.IsRootFiles && !census.SingleFile;
                status.CurrentFolder = census.SingleFile ? census.RelativeRoot : folder.Path;
                status.CurrentIsRoot = readingRoot;
                status.Phase = "Reading";
                status.Indeterminate = false;
                status.Discovered = totalFiles;
                status.Total = totalFiles;
                status.Read = read;
                if (folder.IsTopLevel)
                {
                    status.Scan = ScanStatus.Scanning(topIndex, census.TopLevelFolderCount);
                    status.Activity = ScanStatus.FolderSubfolders(folder.Name, folder.Subfolders);
                    if (skipped > 0 && folder.Files.Count > 0)
                        status.Activity += ". " + ScanStatus.Reading(skipped, folder.Files.Count);
                }
                else if (census.SingleFile)
                {
                    status.Scan = "";
                    status.Activity = "Reading 1 file.";
                }
                else
                {
                    status.Scan = "Scanning files in the selected folder";
                    status.Activity = skipped > 0 && folder.Files.Count > 0
                        ? ScanStatus.Reading(skipped, folder.Files.Count)
                        : ScanStatus.FolderSubfolders("This folder", 0);
                }

                status.MessageActivity = status.Activity;
                status.Fraction = ReadFraction(read, totalFiles);
                Publish(pace, status, census, force: false);
                if (folder.Files.Count == 0 || (databases.Count == 0 && others.Count == 0))
                {
                    checkpoint?.FolderRead(folder.Path, folder.IsRootFiles);
                    MarkFinished(census, folder);
                    continue;
                }

                var packageTask = Task.Run(async () =>
                {
                    foreach (var file in databases)
                    {
                        control?.Wait(cancellationToken);
                        cancellationToken.ThrowIfCancellationRequested();
                        var record = await installerThread.RunAsync(
                            () => ReadSafe(file, census.RelativeRoot, request.ReadSignatures),
                            cancellationToken).ConfigureAwait(false);
                        Accept(record);
                    }
                }, cancellationToken);

                var otherTask = Parallel.ForEachAsync(others, new ParallelOptions
                {
                    MaxDegreeOfParallelism = parallel,
                    CancellationToken = cancellationToken
                }, (file, token) =>
                {
                    control?.Wait(token);
                    Accept(ReadSafe(file, census.RelativeRoot, request.ReadSignatures));
                    return ValueTask.CompletedTask;
                });

                await Task.WhenAll(packageTask, otherTask).ConfigureAwait(false);
                checkpoint?.FolderRead(folder.Path, folder.IsRootFiles);
                MarkFinished(census, folder);

                void Accept(ProgramRecord record)
                {
                    checkpoint?.Append(record);
                    ScanProgress? update = null;
                    lock (gate)
                    {
                        records.Add(record);
                        var count = ++read;
                        var inFolder = ++folderRead;
                        // On a slow share 20 files can take minutes, so an update also goes out whenever one is due.
                        var milestone = count == totalFiles || inFolder == folder.Files.Count || inFolder % 20 == 0;
                        if (milestone || pace.IsDue())
                        {
                            // Several files are read at once, all inside this top level folder.
                            // The folder of the file that finished last is the one shown.
                            status.CurrentFolder = census.SingleFile
                                ? census.RelativeRoot
                                : Path.GetDirectoryName(record.FullPath) ?? folder.Path;
                            status.CurrentIsRoot = readingRoot;
                            if (folder.IsTopLevel)
                            {
                                status.Scan = ScanStatus.Scanning(topIndex, census.TopLevelFolderCount);
                                status.Activity = ScanStatus.FolderSubfolders(folder.Name, folder.Subfolders)
                                    + ". " + ScanStatus.Reading(inFolder, folder.Files.Count);
                            }
                            else if (census.SingleFile)
                            {
                                status.Activity = "Reading 1 file.";
                            }
                            else
                            {
                                status.Scan = "Scanning files in the selected folder";
                                status.Activity = ScanStatus.Reading(inFolder, folder.Files.Count);
                            }

                            // The message, which the command line prints, keeps changing every 20 files only.
                            if (milestone)
                                status.MessageActivity = status.Activity;
                            status.Phase = "Reading";
                            status.Read = count;
                            status.Total = totalFiles;
                            status.Discovered = totalFiles;
                            status.Indeterminate = false;
                            status.Fraction = ReadFraction(count, totalFiles);
                            if (pace.Due(count == totalFiles))
                                update = status.Snapshot();
                        }
                    }

                    onRecord?.Invoke(record);
                    if (update != null)
                        pace.Send(update);
                }
            }
        }
        catch (Exception ex) when (IsCancellation(ex))
        {
            cancelled = true;
        }

        var ordered = records
            .OrderBy(record => record.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToList();
        status.CurrentFolder = "";
        status.CurrentIsRoot = false;
        status.Phase = "Finished";
        status.Scan = cancelled ? "Scan cancelled." : "Scan finished.";
        status.Activity = cancelled
            ? $"{ordered.Count:N0} files were read."
            : $"{ordered.Count:N0} files read.";
        status.Totals = ScanStatus.Totals(census.SubfolderCount, census.Msi, census.Exe, census.Msp, census.Packages, complete: true);
        status.Read = cancelled ? read : totalFiles;
        status.Total = totalFiles;
        status.Discovered = totalFiles;
        status.Indeterminate = false;
        status.Fraction = 1;
        Publish(pace, status, census, force: true);
        checkpoint?.Finish(cancelled, CensusOf(census), discoveryErrors, DateTimeOffset.Now, census.Skipped);

        return Build(request, started, warnings, discoveryErrors, census, ordered, cancelled);
    }

    private void Discover(
        string rootPath,
        HashSet<string> extensions,
        List<string> discoveryErrors,
        Census census,
        EntryGate entries,
        Status status,
        ProgressPace pace,
        ScanControl? control,
        CancellationToken cancellationToken,
        ScanCheckpoint? checkpoint,
        ScanRequest request,
        DateTimeOffset started)
    {
        control?.Wait(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var fullRoot = Path.GetFullPath(rootPath);
        census.Known = true;
        census.ResultRoot = fullRoot;
        status.CurrentFolder = fullRoot;
        status.CurrentIsRoot = true;

        if (File.Exists(fullRoot))
        {
            checkpoint?.StartNew(fullRoot, request, started);
            var directory = Path.GetDirectoryName(fullRoot) ?? fullRoot;
            census.RelativeRoot = directory;
            census.SingleFile = true;
            status.CurrentFolder = directory;
            status.CurrentIsRoot = false;
            status.FolderCount = "";
            status.Activity = "Reading 1 file.";
            status.Phase = "Reading";
            if (!extensions.Contains(Path.GetExtension(fullRoot))
                || !TryGetAttributes(fullRoot, discoveryErrors, out var fileAttributes)
                || !entries.TakeFile(fullRoot, fileAttributes))
            {
                Publish(pace, status, census, force: true);
                return;
            }

            var one = new FolderWork { Name = Path.GetFileName(fullRoot), IsRootFiles = true, Path = fullRoot };
            AddFile(census, one, fullRoot);
            census.Folders.Add(one);
            SaveFolder(checkpoint, one, census, discoveryErrors);
            status.Totals = ScanStatus.Totals(0, census.Msi, census.Exe, census.Msp, census.Packages, complete: true);
            Publish(pace, status, census, force: true);
            return;
        }

        if (!Directory.Exists(fullRoot))
            throw new DirectoryNotFoundException($"Folder not found: {fullRoot}");

        checkpoint?.StartNew(fullRoot, request, started);
        census.RelativeRoot = fullRoot;
        entries.Root = fullRoot;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var topLevel = new List<string>();
        // How many linked folders lie between the scan folder and each top level folder: 0 or 1.
        var topLevelHops = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var rootFiles = new FolderWork { Name = "files in this folder", IsRootFiles = true, Path = fullRoot };
        census.Listing = rootFiles;
        census.CountingTopLevel = true;

        IEnumerable<string> rootEntries;
        try
        {
            rootEntries = Directory.EnumerateFileSystemEntries(fullRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"Cannot read {fullRoot}. {ex.Message}", ex);
        }

        foreach (var entry in rootEntries)
        {
            control?.Wait(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryGetAttributes(entry, discoveryErrors, out var attributes))
                continue;

            if ((attributes & FileAttributes.Directory) != 0)
            {
                if (FileFacts.SkipDirectory(Path.GetFileName(entry)))
                    continue;
                if (!entries.TakeFolder(entry, attributes, 0, out var hops))
                    continue;
                topLevel.Add(entry);
                topLevelHops[entry] = hops;
                census.TopLevelFolderCount = topLevel.Count;
                status.Phase = "Listing";
                status.FolderCount = ScanStatus.FoldersFound(topLevel.Count);
                status.Activity = "Listing the folders directly inside the scan folder…";
                status.Indeterminate = true;
                status.Fraction = -1;
                Publish(pace, status, census, force: topLevel.Count == 1);
                continue;
            }

            if (!extensions.Contains(Path.GetExtension(entry)) || !entries.TakeFile(entry, attributes) || !seen.Add(entry))
                continue;
            AddFile(census, rootFiles, entry);
        }

        census.Listing = null;
        census.CountingTopLevel = false;
        checkpoint?.NoteCensus(CensusOf(census), discoveryErrors, census.Skipped);
        status.FolderCount = census.TopLevelFolderCount == 0 && rootFiles.Files.Count > 0
            ? "No top level folders. Files sit directly in the selected folder."
            : ScanStatus.FoldersFound(census.TopLevelFolderCount);
        status.Indeterminate = false;
        Publish(pace, status, census, force: true);

        topLevel.Sort(StringComparer.OrdinalIgnoreCase);
        if (rootFiles.Files.Count > 0)
        {
            census.Folders.Add(rootFiles);
            SaveFolder(checkpoint, rootFiles, census, discoveryErrors);
            status.Phase = "Enumerating";
            status.Activity = "Files in the selected folder: " + ScanStatus.FileCounts(rootFiles.Msi, rootFiles.Exe, rootFiles.Msp, rootFiles.Packages);
            status.Totals = ScanStatus.Totals(census.SubfolderCount, census.Msi, census.Exe, census.Msp, census.Packages, complete: false);
            status.Fraction = 0;
            Publish(pace, status, census, force: true);
        }

        var index = 0;
        foreach (var directory in topLevel)
        {
            control?.Wait(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            index++;
            var folder = new FolderWork
            {
                Name = Path.GetFileName(directory),
                IsTopLevel = true,
                Path = directory
            };
            census.Listing = folder;
            Walk(directory, topLevelHops.GetValueOrDefault(directory), folder, census, entries, seen, extensions, discoveryErrors, status, pace, control, cancellationToken, index, topLevel.Count, checkpoint, listing: null);
            census.Listing = null;
            census.Folders.Add(folder);
            MarkListed(census, folder);
            SaveFolder(checkpoint, folder, census, discoveryErrors);
            status.Phase = "Enumerating";
            status.FolderCount = ScanStatus.FoldersFound(census.TopLevelFolderCount);
            status.Activity = ScanStatus.Enumerating(folder.Name, index, topLevel.Count, folder.Subfolders, folder.Msi, folder.Exe, folder.Msp, folder.Packages);
            status.Totals = ScanStatus.Totals(census.SubfolderCount, census.Msi, census.Exe, census.Msp, census.Packages, complete: index == topLevel.Count);
            status.Scan = "";
            status.Indeterminate = false;
            status.Fraction = EnumFraction(index, topLevel.Count);
            status.Discovered = census.Exe + census.Msi + census.Msp + census.Packages;
            Publish(pace, status, census, force: index == topLevel.Count);
        }

        if (topLevel.Count == 0)
        {
            status.Totals = ScanStatus.Totals(census.SubfolderCount, census.Msi, census.Exe, census.Msp, census.Packages, complete: true);
            status.Fraction = 0.5;
            status.Indeterminate = false;
            Publish(pace, status, census, force: true);
        }
    }

    private void Walk(
        string rootDirectory,
        int rootHops,
        FolderWork folder,
        Census census,
        EntryGate entries,
        HashSet<string> seen,
        HashSet<string> extensions,
        List<string> discoveryErrors,
        Status status,
        ProgressPace pace,
        ScanControl? control,
        CancellationToken cancellationToken,
        int index,
        int total,
        ScanCheckpoint? checkpoint,
        ScanListingProgress? listing)
    {
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<(string Path, int Hops)>();
        if (listing != null)
        {
            foreach (var path in listing.ListedDirectories)
                listed.Add(Normalize(path));
            foreach (var path in listing.KnownFolders)
                known.Add(Normalize(path));
            foreach (var file in listing.Files)
                seen.Add(Normalize(file));
            foreach (var item in listing.Pending)
                pending.Push((item.Path, item.Hops));
            if (!string.IsNullOrWhiteSpace(listing.ListingDirectory) && !listed.Contains(Normalize(listing.ListingDirectory)))
                pending.Push((listing.ListingDirectory, listing.ListingHops));
        }
        else
        {
            pending.Push((rootDirectory, rootHops));
            known.Add(Normalize(rootDirectory));
        }

        if (listing == null)
            checkpoint?.ListingFolder(rootDirectory, rootHops, folder.IsRootFiles);
        while (pending.Count > 0)
        {
            control?.Wait(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var (directory, hops) = pending.Pop();
            var directoryKey = Normalize(directory);
            status.CurrentFolder = directory;
            status.CurrentIsRoot = false;
            // A folder holding nothing of interest reports nothing below, so report on entering it.
            ReportWalk();
            if (listed.Contains(directoryKey))
            {
                if (!Directory.Exists(directory))
                    DropMissing(folder, census, directory);
                continue;
            }
            if (!Directory.Exists(directory))
            {
                AddError(discoveryErrors, $"{directory}: The folder is no longer there.");
                checkpoint?.ListingError($"{directory}: The folder is no longer there.");
                listed.Add(directoryKey);
                checkpoint?.ListingDirectoryListed(directory);
                continue;
            }

            checkpoint?.ListingEnter(directory, hops);
            IEnumerable<string> entriesInFolder;
            try
            {
                entriesInFolder = Directory.EnumerateFileSystemEntries(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AddError(discoveryErrors, $"{directory}: {ex.Message}");
                checkpoint?.ListingError($"{directory}: {ex.Message}");
                listed.Add(directoryKey);
                checkpoint?.ListingDirectoryListed(directory);
                continue;
            }

            foreach (var entry in entriesInFolder)
            {
                control?.Wait(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (!TryGetAttributes(entry, discoveryErrors, out var attributes))
                    continue;

                if ((attributes & FileAttributes.Directory) != 0)
                {
                    if (FileFacts.SkipDirectory(Path.GetFileName(entry)))
                        continue;
                    var childKey = Normalize(entry);
                    if (known.Contains(childKey) || listed.Contains(childKey))
                    {
                        if (!listed.Contains(childKey))
                            pending.Push((entry, hops));
                        ReportWalk();
                        continue;
                    }

                    if (!entries.TakeFolder(entry, attributes, hops, out var entryHops))
                    {
                        if (entries.LastSkipped is { } skipped)
                            checkpoint?.ListingSkip(skipped);
                        ReportWalk();
                        continue;
                    }

                    if (entries.LastIdentity is { } identity)
                        checkpoint?.ListingIdentity(identity);
                    known.Add(childKey);
                    folder.Subfolders++;
                    census.SubfolderCount++;
                    pending.Push((entry, entryHops));
                    checkpoint?.ListingChild(entry, entryHops);
                    ReportWalk();
                    continue;
                }

                if (!extensions.Contains(Path.GetExtension(entry)) || !entries.TakeFile(entry, attributes) || !seen.Add(Normalize(entry)))
                {
                    if (entries.LastSkipped is { } skippedFile)
                        checkpoint?.ListingSkip(skippedFile);
                    continue;
                }
                AddFile(census, folder, entry);
                checkpoint?.ListingFile(entry);
                ReportWalk();
            }

            listed.Add(directoryKey);
            checkpoint?.ListingDirectoryListed(directory);
        }

        void ReportWalk()
        {
            // Called for every entry found. Build the text only when an update will be sent.
            if (!pace.Due(force: false))
                return;
            status.Phase = "Enumerating";
            status.FolderCount = ScanStatus.FoldersFound(census.TopLevelFolderCount);
            status.Activity = ScanStatus.Enumerating(folder.Name, index, total, folder.Subfolders, folder.Msi, folder.Exe, folder.Msp, folder.Packages);
            status.Totals = ScanStatus.Totals(census.SubfolderCount, census.Msi, census.Exe, census.Msp, census.Packages, complete: false);
            status.Indeterminate = false;
            status.Fraction = EnumFraction(census.TopLevelListed + 1, census.TopLevelFolderCount);
            status.Discovered = census.Exe + census.Msi + census.Msp + census.Packages;
            Fill(status, census);
            pace.Send(status.Snapshot());
        }
    }

    private void DiscoverResume(
        string rootPath,
        HashSet<string> extensions,
        List<string> discoveryErrors,
        Census census,
        EntryGate entries,
        Status status,
        ProgressPace pace,
        ScanControl? control,
        CancellationToken cancellationToken,
        ScanResume resume,
        HashSet<string> already,
        ScanCheckpoint? checkpoint)
    {
        control?.Wait(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var fullRoot = Path.GetFullPath(rootPath);
        census.Known = true;
        census.ResultRoot = fullRoot;
        if (resume.CensusKnown)
        {
            census.TopLevelFolderCount = resume.TopLevelFolderCount;
            census.SubfolderCount = resume.SubfolderCount;
            census.Exe = resume.ExeCount;
            census.Msi = resume.MsiCount;
            census.Msp = resume.MspCount;
            census.Packages = resume.PackageCount;
        }

        if (File.Exists(fullRoot))
        {
            var directory = Path.GetDirectoryName(fullRoot) ?? fullRoot;
            census.RelativeRoot = directory;
            census.SingleFile = true;
            status.CurrentFolder = directory;
            status.CurrentIsRoot = false;
            status.FolderCount = "";
            status.Activity = "Reading 1 file.";
            status.Phase = "Reading";
            if (!extensions.Contains(Path.GetExtension(fullRoot))
                || !TryGetAttributes(fullRoot, discoveryErrors, out var fileAttributes)
                || !entries.TakeFile(fullRoot, fileAttributes))
            {
                Publish(pace, status, census, force: true);
                return;
            }

            var one = new FolderWork { Name = Path.GetFileName(fullRoot), IsRootFiles = true, Path = fullRoot };
            AddFile(census, one, fullRoot);
            census.Folders.Add(one);
            SaveFolder(checkpoint, one, census, discoveryErrors);
            status.Totals = ScanStatus.Totals(0, census.Msi, census.Exe, census.Msp, census.Packages, complete: true);
            Publish(pace, status, census, force: true);
            return;
        }

        if (!Directory.Exists(fullRoot))
            throw new DirectoryNotFoundException($"Folder not found: {fullRoot}");

        census.RelativeRoot = fullRoot;
        entries.Root = fullRoot;
        status.CurrentFolder = fullRoot;
        status.CurrentIsRoot = true;
        status.Phase = resume.CensusKnown ? "Checking" : "Listing";
        status.Activity = "Checking the scan folder for folders that were not finished…";
        if (resume.CensusKnown)
            status.FolderCount = ScanStatus.FoldersFound(census.TopLevelFolderCount);
        status.Indeterminate = true;
        status.Fraction = -1;
        Publish(pace, status, census, force: true);

        var completed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in resume.CompletedFolderPaths)
        {
            if (!string.IsNullOrWhiteSpace(path))
                completed.Add(Normalize(path));
        }

        var discovered = new Dictionary<string, ScanResumeFolder>(StringComparer.OrdinalIgnoreCase);
        ScanResumeFolder? rootSaved = null;
        foreach (var folder in resume.DiscoveredFolders)
        {
            if (folder.IsRootFiles)
            {
                rootSaved ??= folder;
                continue;
            }

            if (string.IsNullOrWhiteSpace(folder.Path))
                continue;
            discovered[Normalize(folder.Path)] = folder;
        }

        var writeTicks = new Dictionary<string, long>(resume.DirectoryWriteTicks, StringComparer.OrdinalIgnoreCase);
        var droppedFiles = new List<string>();
        var skipUnchanged = IsNetworkRoot(fullRoot);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pendingWalk = new List<string>();
        var pendingHops = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var restored = new List<FolderWork>();
        var seenTop = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var finishedEarlier = 0;
        FolderWork? rootFiles = null;
        var enumerateRootFiles = false;
        var rootFilesDone = resume.RootFilesComplete && (rootSaved == null || AllRead(rootSaved, already));
        if (!rootFilesDone && rootSaved != null)
        {
            rootFiles = FromResume(rootSaved, fullRoot);
            foreach (var file in rootFiles.Files)
                seen.Add(Normalize(file));
        }
        else if (!rootFilesDone)
        {
            rootFiles = new FolderWork { Name = "files in this folder", IsRootFiles = true, Path = fullRoot };
            enumerateRootFiles = true;
            census.Listing = rootFiles;
        }

        census.CountingTopLevel = !resume.CensusKnown;

        IEnumerable<string> rootEntries;
        try
        {
            rootEntries = Directory.EnumerateFileSystemEntries(fullRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"Cannot read {fullRoot}. {ex.Message}", ex);
        }

        foreach (var entry in rootEntries)
        {
            control?.Wait(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryGetAttributes(entry, discoveryErrors, out var attributes))
                continue;

            if ((attributes & FileAttributes.Directory) != 0)
            {
                if (FileFacts.SkipDirectory(Path.GetFileName(entry)))
                    continue;
                // Asked for every folder, finished ones too, so the same ones are left out as the first time.
                if (!entries.TakeFolder(entry, attributes, 0, out var hops))
                    continue;
                var full = Normalize(entry);
                if (!seenTop.Add(full))
                    continue;
                pendingHops[full] = hops;
                var isSaved = discovered.TryGetValue(full, out var saved);
                // A folder marked finished is believed only while every file listed in it has a saved
                // record. Whatever is missing is read again from the saved list.
                if (isSaved)
                    restored.Add(FromResume(saved!, full));
                else if (completed.Contains(full))
                    restored.Add(new FolderWork { Path = full, Name = Path.GetFileName(entry), IsTopLevel = true });
                else
                    pendingWalk.Add(full);
                continue;
            }

            if (!enumerateRootFiles || rootFiles == null)
                continue;
            if (!extensions.Contains(Path.GetExtension(entry)) || !entries.TakeFile(entry, attributes) || !seen.Add(Normalize(entry)))
                continue;
            AddFile(census, rootFiles, entry);
        }

        census.Listing = null;
        census.CountingTopLevel = false;
        if (resume.PartialListing is { IsRootFiles: false } leftover
            && !seenTop.Contains(Normalize(leftover.TopLevelPath)))
        {
            census.SubfolderCount = Math.Max(0, census.SubfolderCount - leftover.Subfolders);
            census.Exe = Math.Max(0, census.Exe - leftover.Exe);
            census.Msi = Math.Max(0, census.Msi - leftover.Msi);
            census.Msp = Math.Max(0, census.Msp - leftover.Msp);
            census.Packages = Math.Max(0, census.Packages - leftover.Packages);
            foreach (var file in leftover.Files)
                droppedFiles.Add(file);
        }

        foreach (var saved in discovered.Values)
        {
            var path = Normalize(saved.Path);
            if (seenTop.Contains(path))
                continue;
            census.SubfolderCount = Math.Max(0, census.SubfolderCount - saved.Subfolders);
            census.Exe = Math.Max(0, census.Exe - saved.Exe);
            census.Msi = Math.Max(0, census.Msi - saved.Msi);
            census.Msp = Math.Max(0, census.Msp - saved.Msp);
            census.Packages = Math.Max(0, census.Packages - saved.Packages);
            droppedFiles.AddRange(saved.Files);
        }

        census.TopLevelFolderCount = seenTop.Count;
        var checkTotal = restored.Count;
        if (resume.PartialListing is { IsRootFiles: false } partialCount
            && seenTop.Contains(Normalize(partialCount.TopLevelPath)))
            checkTotal++;
        status.Phase = "Checking";
        status.FolderCount = census.TopLevelFolderCount == 0 && (rootFiles?.Files.Count ?? 0) > 0
            ? "No top level folders. Files sit directly in the selected folder."
            : ScanStatus.FoldersFound(census.TopLevelFolderCount);
        status.TopLevelChecked = 0;
        status.TopLevelToCheck = checkTotal;
        status.Activity = "Checking the scan folder for folders that were not finished…";
        Publish(pace, status, census, force: true);

        if (rootFiles != null)
            RecheckListedFolder(rootFiles, census, entries, seen, extensions, discoveryErrors, droppedFiles, writeTicks, resume.SavedWriteTimeUtc, hops: 0, checkpoint, status, pace, control, cancellationToken, skipUnchanged, checkTotal);

        var checkedFolders = 0;
        foreach (var folder in restored)
        {
            RecheckListedFolder(folder, census, entries, seen, extensions, discoveryErrors, droppedFiles, writeTicks, resume.SavedWriteTimeUtc, pendingHops.GetValueOrDefault(folder.Path), checkpoint, status, pace, control, cancellationToken, skipUnchanged, checkTotal);
            checkedFolders++;
            status.TopLevelChecked = checkedFolders;
            ReportChecking(folder.Path, status, pace, census, checkTotal, force: checkedFolders == checkTotal);
        }

        if (resume.PartialListing is { IsRootFiles: false } partialStill
            && seenTop.Contains(Normalize(partialStill.TopLevelPath)))
        {
            RecheckPartial(partialStill, census, entries, seen, extensions, discoveryErrors, droppedFiles, writeTicks, resume.SavedWriteTimeUtc, checkpoint, status, pace, control, cancellationToken, skipUnchanged, checkTotal);
            checkedFolders++;
            status.TopLevelChecked = checkedFolders;
            ReportChecking(partialStill.TopLevelPath, status, pace, census, checkTotal, force: true);
        }

        checkpoint?.Flush();

        foreach (var path in droppedFiles)
            already.Remove(Normalize(path));
        if (droppedFiles.Count > 0)
            checkpoint?.DropPrograms(droppedFiles);

        restored.RemoveAll(folder =>
        {
            var full = Normalize(folder.Path);
            if (completed.Contains(full) && folder.Files.All(file => already.Contains(Normalize(file))))
            {
                finishedEarlier++;
                return true;
            }

            return false;
        });

        // Folders finished in an earlier session are both listed and finished. Only ones still in the
        // scan folder count, so the figure can never pass the total.
        census.TopLevelListed = finishedEarlier;
        census.TopLevelFinished = finishedEarlier;
        census.FinishedEarlier = finishedEarlier;
        foreach (var folder in restored)
            MarkListed(census, folder);
        status.FolderCount = census.TopLevelFolderCount == 0 && (rootFiles?.Files.Count ?? 0) > 0
            ? "No top level folders. Files sit directly in the selected folder."
            : ScanStatus.FoldersFound(census.TopLevelFolderCount);
        status.Indeterminate = false;
        Publish(pace, status, census, force: true);

        if (rootFiles != null && rootFiles.Files.Count > 0)
        {
            census.Folders.Add(rootFiles);
            if (enumerateRootFiles)
                SaveFolder(checkpoint, rootFiles, census, discoveryErrors);
            status.Phase = "Enumerating";
            status.Activity = "Files in the selected folder: " + ScanStatus.FileCounts(rootFiles.Msi, rootFiles.Exe, rootFiles.Msp, rootFiles.Packages);
            status.Totals = ScanStatus.Totals(census.SubfolderCount, census.Msi, census.Exe, census.Msp, census.Packages, complete: false);
            // Folders listed in the earlier session keep their share of the bar.
            status.Fraction = EnumFraction(census.TopLevelListed, census.TopLevelFolderCount);
            Publish(pace, status, census, force: true);
        }

        var ordered = new List<(string Name, FolderWork? Restored, string? WalkPath)>(restored.Count + pendingWalk.Count);
        foreach (var folder in restored)
            ordered.Add((folder.Name, folder, null));
        foreach (var directory in pendingWalk)
            ordered.Add((Path.GetFileName(directory), null, directory));
        ordered.Sort((left, right) => string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase));

        var walked = 0;
        foreach (var item in ordered)
        {
            control?.Wait(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (item.Restored != null)
            {
                foreach (var file in item.Restored.Files)
                    seen.Add(Normalize(file));
                census.Folders.Add(item.Restored);
                SaveFolder(checkpoint, item.Restored, census, discoveryErrors);
                continue;
            }

            walked++;
            var folder = new FolderWork
            {
                Name = item.Name,
                IsTopLevel = true,
                Path = item.WalkPath!
            };
            census.Listing = folder;
            ScanListingProgress? partial = null;
            if (resume.PartialListing is { IsRootFiles: false } savedPartial
                && string.Equals(Normalize(savedPartial.TopLevelPath), Normalize(item.WalkPath!), StringComparison.OrdinalIgnoreCase)
                && Directory.Exists(item.WalkPath!))
            {
                partial = savedPartial;
                RestorePartial(folder, census, savedPartial);
            }
            else if (resume.PartialListing is { IsRootFiles: false } gone
                && string.Equals(Normalize(gone.TopLevelPath), Normalize(item.WalkPath!), StringComparison.OrdinalIgnoreCase))
            {
                census.SubfolderCount -= gone.Subfolders;
                census.Exe -= gone.Exe;
                census.Msi -= gone.Msi;
                census.Msp -= gone.Msp;
                census.Packages -= gone.Packages;
            }

            Walk(item.WalkPath!, pendingHops.GetValueOrDefault(item.WalkPath!), folder, census, entries, seen, extensions, discoveryErrors, status, pace, control, cancellationToken, walked, pendingWalk.Count, checkpoint, partial);
            census.Listing = null;
            census.Folders.Add(folder);
            MarkListed(census, folder);
            SaveFolder(checkpoint, folder, census, discoveryErrors);
            status.Phase = "Enumerating";
            status.FolderCount = ScanStatus.FoldersFound(census.TopLevelFolderCount);
            status.Activity = ScanStatus.Enumerating(folder.Name, walked, pendingWalk.Count, folder.Subfolders, folder.Msi, folder.Exe, folder.Msp, folder.Packages);
            status.Totals = ScanStatus.Totals(census.SubfolderCount, census.Msi, census.Exe, census.Msp, census.Packages, complete: walked == pendingWalk.Count);
            status.Scan = "";
            status.Indeterminate = false;
            status.Fraction = EnumFraction(census.TopLevelListed, census.TopLevelFolderCount);
            status.Discovered = census.Exe + census.Msi + census.Msp + census.Packages;
            Publish(pace, status, census, force: walked == pendingWalk.Count);
        }
    }

    private void RecheckListedFolder(
        FolderWork folder,
        Census census,
        EntryGate entries,
        HashSet<string> seen,
        HashSet<string> extensions,
        List<string> discoveryErrors,
        List<string> droppedFiles,
        Dictionary<string, long> writeTicks,
        DateTime savedWriteTimeUtc,
        int hops,
        ScanCheckpoint? checkpoint,
        Status status,
        ProgressPace pace,
        ScanControl? control,
        CancellationToken cancellationToken,
        bool skipUnchanged,
        int checkTotal)
    {
        var known = KnownDirectories(folder);
        // KnownDirectories only follows program files, so an empty subfolder, or one that held
        // only other file types, would never be visited. DirectoryWriteTicks is written for every
        // directory that was listed, including those. An older saved scan has no such list, so
        // the directories that are there now are found by a names listing.
        var recorded = !folder.IsRootFiles && RememberListedDirectories(folder.Path, writeTicks, known);
        ReportChecking(folder.Path, status, pace, census, checkTotal, force: true);
        if (!folder.IsRootFiles && !recorded)
            AddExistingDirectories(folder.Path, known, directory => ReportChecking(directory, status, pace, census, checkTotal, force: false));
        var pendingNew = new List<(string Path, int Hops)>();
        var queue = new Queue<string>(known);
        var seenDirs = new HashSet<string>(known, StringComparer.OrdinalIgnoreCase);
        while (queue.Count > 0)
        {
            control?.Wait(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var directory = queue.Dequeue();
            ReportChecking(directory, status, pace, census, checkTotal, force: false);
            RecheckDirectory(directory, hops, folder, census, entries, seen, extensions, discoveryErrors, droppedFiles, writeTicks, savedWriteTimeUtc, known, pendingNew, checkpoint, skipUnchanged);
            foreach (var child in known)
            {
                if (seenDirs.Add(child))
                    queue.Enqueue(child);
            }
        }

        if (pendingNew.Count > 0)
        {
            var pendingKeys = new HashSet<string>(pendingNew.Select(item => Normalize(item.Path)), StringComparer.OrdinalIgnoreCase);
            var listing = new ScanListingProgress
            {
                TopLevelPath = folder.Path,
                ListedDirectories = known.Where(path => !pendingKeys.Contains(path)).ToList(),
                KnownFolders = known.ToList()
            };
            foreach (var item in pendingNew)
                listing.Pending.Add(new ScanListingPending { Path = item.Path, Hops = item.Hops });
            Walk(folder.Path, hops, folder, census, entries, seen, extensions, discoveryErrors, status, pace, control, cancellationToken, 1, 1, checkpoint, listing);
        }

        // On a network share an unchanged directory is not listed again, so a removed empty
        // subfolder is noticed only when that directory was recorded. Without the list, recount.
        if (!skipUnchanged || (!folder.IsRootFiles && !recorded))
            RecountSubfolders(folder, census);
    }

    private void RecheckPartial(
        ScanListingProgress partial,
        Census census,
        EntryGate entries,
        HashSet<string> seen,
        HashSet<string> extensions,
        List<string> discoveryErrors,
        List<string> droppedFiles,
        Dictionary<string, long> writeTicks,
        DateTime savedWriteTimeUtc,
        ScanCheckpoint? checkpoint,
        Status status,
        ProgressPace pace,
        ScanControl? control,
        CancellationToken cancellationToken,
        bool skipUnchanged,
        int checkTotal)
    {
        var folder = new FolderWork
        {
            Path = partial.TopLevelPath,
            Name = Path.GetFileName(partial.TopLevelPath),
            IsTopLevel = true,
            Subfolders = partial.Subfolders,
            Exe = partial.Exe,
            Msi = partial.Msi,
            Msp = partial.Msp,
            Packages = partial.Packages
        };
        foreach (var file in partial.Files)
            folder.Files.Add(file);
        var known = new HashSet<string>(partial.KnownFolders.Select(Normalize), StringComparer.OrdinalIgnoreCase);
        foreach (var path in partial.ListedDirectories)
            known.Add(Normalize(path));
        // The journal already names every directory that was listed, including empty ones.
        // Ticks cover the same directories when the journal and the state were both written.
        RememberListedDirectories(partial.TopLevelPath, writeTicks, known);
        ReportChecking(partial.TopLevelPath, status, pace, census, checkTotal, force: true);
        var listed = new HashSet<string>(partial.ListedDirectories.Select(Normalize), StringComparer.OrdinalIgnoreCase);
        foreach (var path in writeTicks.Keys)
        {
            var key = Normalize(path);
            if (IsUnder(partial.TopLevelPath, key))
                listed.Add(key);
        }

        var pendingNew = new List<(string Path, int Hops)>();
        var queue = new Queue<string>(listed);
        var seenDirs = new HashSet<string>(listed, StringComparer.OrdinalIgnoreCase);
        while (queue.Count > 0)
        {
            control?.Wait(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var directory = queue.Dequeue();
            ReportChecking(directory, status, pace, census, checkTotal, force: false);
            RecheckDirectory(directory, partial.RootHops, folder, census, entries, seen, extensions, discoveryErrors, droppedFiles, writeTicks, savedWriteTimeUtc, known, pendingNew, checkpoint, skipUnchanged);
            foreach (var child in known)
            {
                // A directory that was found but not yet listed stays with the walk that follows.
                if (listed.Contains(child) && seenDirs.Add(child))
                    queue.Enqueue(child);
            }
        }

        partial.Files = folder.Files.ToList();
        partial.Subfolders = folder.Subfolders;
        partial.Exe = folder.Exe;
        partial.Msi = folder.Msi;
        partial.Msp = folder.Msp;
        partial.Packages = folder.Packages;
        partial.KnownFolders = known.ToList();
        foreach (var item in pendingNew)
        {
            partial.Pending.Add(new ScanListingPending { Path = item.Path, Hops = item.Hops });
            partial.ListedDirectories.RemoveAll(path => string.Equals(Normalize(path), Normalize(item.Path), StringComparison.OrdinalIgnoreCase));
        }
    }

    private void RecheckDirectory(
        string directory,
        int hops,
        FolderWork folder,
        Census census,
        EntryGate entries,
        HashSet<string> seen,
        HashSet<string> extensions,
        List<string> discoveryErrors,
        List<string> droppedFiles,
        Dictionary<string, long> writeTicks,
        DateTime savedWriteTimeUtc,
        HashSet<string> known,
        List<(string Path, int Hops)> pendingNew,
        ScanCheckpoint? checkpoint,
        bool skipUnchanged)
    {
        var key = Normalize(directory);
        if (!Directory.Exists(directory))
        {
            DropTree(folder, census, directory, droppedFiles, known);
            return;
        }

        if (TryGetWriteTicks(directory, out var currentTicks))
        {
            // Compare with the stored time before replacing it, or every folder would look unchanged.
            var unchanged = skipUnchanged && !NeedsRecheck(currentTicks, directory, writeTicks, savedWriteTimeUtc);
            RememberWriteTime(directory, currentTicks, writeTicks, checkpoint);
            if (unchanged)
                return;
        }
        else if (skipUnchanged && !NeedsRecheck(directory, writeTicks, savedWriteTimeUtc))
        {
            return;
        }

        IEnumerable<string> entriesInFolder;
        try
        {
            entriesInFolder = Directory.EnumerateFileSystemEntries(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AddError(discoveryErrors, $"{directory}: {ex.Message}");
            checkpoint?.ListingError($"{directory}: {ex.Message}");
            DropFilesUnder(folder, census, directory, droppedFiles);
            return;
        }

        var presentFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var presentDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entriesInFolder)
        {
            if (!TryGetAttributes(entry, discoveryErrors, out var attributes))
                continue;
            if ((attributes & FileAttributes.Directory) != 0)
            {
                if (FileFacts.SkipDirectory(Path.GetFileName(entry)))
                    continue;
                if (!entries.TakeFolder(entry, attributes, hops, out var entryHops))
                {
                    if (entries.LastSkipped is { } skipped)
                        checkpoint?.ListingSkip(skipped);
                    continue;
                }

                presentDirs.Add(Normalize(entry));
                if (folder.IsRootFiles)
                    continue;
                if (!known.Contains(Normalize(entry)))
                {
                    known.Add(Normalize(entry));
                    if (IsNewDirectory(entry, savedWriteTimeUtc))
                    {
                        folder.Subfolders++;
                        census.SubfolderCount++;
                        pendingNew.Add((entry, entryHops));
                    }
                }

                continue;
            }

            if (!extensions.Contains(Path.GetExtension(entry)) || !entries.TakeFile(entry, attributes))
            {
                if (entries.LastSkipped is { } skippedFile)
                    checkpoint?.ListingSkip(skippedFile);
                continue;
            }

            presentFiles.Add(Normalize(entry));
            if (seen.Add(Normalize(entry)) && !folder.Files.Any(file => string.Equals(Normalize(file), Normalize(entry), StringComparison.OrdinalIgnoreCase)))
            {
                AddFile(census, folder, entry);
                checkpoint?.ListingFile(entry);
            }
        }

        foreach (var file in folder.Files.ToList())
        {
            var parent = Path.GetDirectoryName(file);
            if (parent == null || !string.Equals(Normalize(parent), key, StringComparison.OrdinalIgnoreCase))
                continue;
            if (presentFiles.Contains(Normalize(file)))
                continue;
            DropFile(folder, census, file, droppedFiles);
        }

        foreach (var child in known.ToList())
        {
            if (!string.Equals(Normalize(Path.GetDirectoryName(child) ?? ""), key, StringComparison.OrdinalIgnoreCase))
                continue;
            if (presentDirs.Contains(child) || Directory.Exists(child))
                continue;
            DropTree(folder, census, child, droppedFiles, known);
            known.Remove(child);
        }

        if (TryGetWriteTicks(directory, out var listedTicks))
            RememberWriteTime(directory, listedTicks, writeTicks, checkpoint);
    }

    private static bool RememberListedDirectories(string folderPath, Dictionary<string, long> writeTicks, HashSet<string> known)
    {
        var recorded = false;
        foreach (var path in writeTicks.Keys)
        {
            var key = Normalize(path);
            if (!IsUnder(folderPath, key))
                continue;
            known.Add(key);
            recorded = true;
        }

        return recorded;
    }

    private static bool IsUnder(string folderPath, string path)
    {
        var root = Normalize(folderPath);
        var key = Normalize(path);
        if (string.Equals(key, root, StringComparison.OrdinalIgnoreCase))
            return true;
        var prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private void AddExistingDirectories(string root, HashSet<string> known, Action<string>? visited = null)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        known.Add(Normalize(root));
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            visited?.Invoke(directory);
            IEnumerable<string> children;
            try
            {
                children = Directory.EnumerateDirectories(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var child in children)
            {
                if (FileFacts.SkipDirectory(Path.GetFileName(child)))
                    continue;
                FileAttributes attributes;
                try
                {
                    attributes = _probe.Attributes(child);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    var tag = _probe.ReparseTag(child);
                    var target = ReparseTags.IsLink(tag) || tag == 0 ? _probe.LinkTarget(child) : null;
                    if (ScanEntryRules.ForFolder(attributes, tag, target) == FolderRule.SkipLink)
                        continue;
                }

                if (known.Add(Normalize(child)))
                    pending.Push(child);
            }
        }
    }

    private static HashSet<string> KnownDirectories(FolderWork folder)
    {
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Normalize(folder.Path) };
        foreach (var file in folder.Files)
        {
            var parent = Path.GetDirectoryName(file);
            while (!string.IsNullOrEmpty(parent))
            {
                if (!known.Add(Normalize(parent)))
                    break;
                if (string.Equals(Normalize(parent), Normalize(folder.Path), StringComparison.OrdinalIgnoreCase))
                    break;
                parent = Path.GetDirectoryName(parent);
            }
        }

        return known;
    }

    private void RecountSubfolders(FolderWork folder, Census census)
    {
        if (folder.IsRootFiles)
            return;
        var counted = 0;
        var pending = new Stack<string>();
        pending.Push(folder.Path);
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            IEnumerable<string> children;
            try
            {
                children = Directory.EnumerateDirectories(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var child in children)
            {
                if (FileFacts.SkipDirectory(Path.GetFileName(child)))
                    continue;
                FileAttributes attributes;
                try
                {
                    attributes = _probe.Attributes(child);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    var tag = _probe.ReparseTag(child);
                    var target = ReparseTags.IsLink(tag) || tag == 0 ? _probe.LinkTarget(child) : null;
                    if (ScanEntryRules.ForFolder(attributes, tag, target) == FolderRule.SkipLink)
                        continue;
                }

                counted++;
                pending.Push(child);
            }
        }

        census.SubfolderCount += counted - folder.Subfolders;
        folder.Subfolders = counted;
    }

    private static bool IsNewDirectory(string path, DateTime savedWriteTimeUtc)
    {
        if (savedWriteTimeUtc == DateTime.MinValue)
            return true;
        try
        {
            return Directory.GetCreationTimeUtc(path) > savedWriteTimeUtc;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return true;
        }
    }

    private static bool IsNetworkRoot(string root)
    {
        try
        {
            if (root.StartsWith(@"\\", StringComparison.Ordinal))
                return true;
            var drive = Path.GetPathRoot(root);
            return !string.IsNullOrEmpty(drive) && new DriveInfo(drive).DriveType == DriveType.Network;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return root.StartsWith(@"\\", StringComparison.Ordinal);
        }
    }

    private static bool NeedsRecheck(string directory, Dictionary<string, long> writeTicks, DateTime savedWriteTimeUtc)
    {
        return !TryGetWriteTicks(directory, out var current) || NeedsRecheck(current, directory, writeTicks, savedWriteTimeUtc);
    }

    private static bool NeedsRecheck(long current, string directory, Dictionary<string, long> writeTicks, DateTime savedWriteTimeUtc)
    {
        if (writeTicks.TryGetValue(Normalize(directory), out var stored))
            return current > stored;
        if (savedWriteTimeUtc != DateTime.MinValue)
            return current > savedWriteTimeUtc.Ticks;
        return true;
    }

    private static bool TryGetWriteTicks(string directory, out long ticks)
    {
        try
        {
            ticks = Directory.GetLastWriteTimeUtc(directory).Ticks;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ticks = 0;
            return false;
        }
    }

    private static void RememberWriteTime(string directory, long ticks, Dictionary<string, long> writeTicks, ScanCheckpoint? checkpoint)
    {
        writeTicks[Normalize(directory)] = ticks;
        checkpoint?.RememberDirectoryTime(directory, ticks);
    }

    private static void ReportChecking(string directory, Status status, ProgressPace pace, Census census, int checkTotal, bool force)
    {
        status.Phase = "Checking";
        status.CurrentFolder = directory;
        status.CurrentIsRoot = string.Equals(Normalize(directory), census.RelativeRoot, StringComparison.OrdinalIgnoreCase);
        status.Activity = "Checking the scan folder for folders that were not finished…";
        status.FolderCount = census.TopLevelFolderCount == 0
            ? status.FolderCount
            : ScanStatus.FoldersFound(census.TopLevelFolderCount);
        status.TopLevelToCheck = checkTotal;
        status.Indeterminate = true;
        status.Fraction = -1;
        Publish(pace, status, census, force);
    }

    private static void DropFile(FolderWork folder, Census census, string file, List<string> droppedFiles)
    {
        var index = folder.Files.FindIndex(item => string.Equals(Normalize(item), Normalize(file), StringComparison.OrdinalIgnoreCase));
        if (index < 0)
            return;
        folder.Files.RemoveAt(index);
        droppedFiles.Add(file);
        CountRemoved(folder, census, file);
    }

    private static void DropFilesUnder(FolderWork folder, Census census, string directory, List<string> droppedFiles)
    {
        var key = Normalize(directory);
        var prefix = key.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        for (var i = folder.Files.Count - 1; i >= 0; i--)
        {
            var file = folder.Files[i];
            var full = Normalize(file);
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !string.Equals(full, key, StringComparison.OrdinalIgnoreCase))
                continue;
            folder.Files.RemoveAt(i);
            droppedFiles.Add(file);
            CountRemoved(folder, census, file);
        }
    }

    private static void DropTree(FolderWork folder, Census census, string directory, List<string> droppedFiles, HashSet<string> known)
    {
        var key = Normalize(directory);
        var prefix = key.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        for (var i = folder.Files.Count - 1; i >= 0; i--)
        {
            var file = folder.Files[i];
            var full = Normalize(file);
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !string.Equals(full, key, StringComparison.OrdinalIgnoreCase))
                continue;
            folder.Files.RemoveAt(i);
            droppedFiles.Add(file);
            CountRemoved(folder, census, file);
        }

        var lost = known.Count(path => string.Equals(path, key, StringComparison.OrdinalIgnoreCase) || path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        if (lost == 0)
            return;
        folder.Subfolders = Math.Max(0, folder.Subfolders - lost);
        census.SubfolderCount = Math.Max(0, census.SubfolderCount - lost);
        known.RemoveWhere(path => string.Equals(path, key, StringComparison.OrdinalIgnoreCase) || path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    private static void CountRemoved(FolderWork folder, Census census, string file)
    {
        var extension = Path.GetExtension(file);
        if (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            folder.Exe--;
            census.Exe--;
        }
        else if (extension.Equals(".msi", StringComparison.OrdinalIgnoreCase))
        {
            folder.Msi--;
            census.Msi--;
        }
        else if (extension.Equals(".msp", StringComparison.OrdinalIgnoreCase))
        {
            folder.Msp--;
            census.Msp--;
        }
        else
        {
            folder.Packages--;
            census.Packages--;
        }
    }

    private static bool AllRead(ScanResumeFolder saved, HashSet<string> already)
    {
        foreach (var file in saved.Files)
        {
            if (!string.IsNullOrWhiteSpace(file) && !already.Contains(Normalize(file)))
                return false;
        }

        return true;
    }

    private static void DropMissing(FolderWork folder, Census census, string directory)
    {
        var prefix = Normalize(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        for (var i = folder.Files.Count - 1; i >= 0; i--)
        {
            var file = folder.Files[i];
            if (!Normalize(file).StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !string.Equals(Normalize(file), Normalize(directory), StringComparison.OrdinalIgnoreCase))
                continue;
            folder.Files.RemoveAt(i);
            var extension = Path.GetExtension(file);
            if (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
            {
                folder.Exe--;
                census.Exe--;
            }
            else if (extension.Equals(".msi", StringComparison.OrdinalIgnoreCase))
            {
                folder.Msi--;
                census.Msi--;
            }
            else if (extension.Equals(".msp", StringComparison.OrdinalIgnoreCase))
            {
                folder.Msp--;
                census.Msp--;
            }
            else
            {
                folder.Packages--;
                census.Packages--;
            }
        }
    }

    private static void RestorePartial(FolderWork folder, Census census, ScanListingProgress partial)
    {
        folder.Subfolders = partial.Subfolders;
        folder.Exe = partial.Exe;
        folder.Msi = partial.Msi;
        folder.Msp = partial.Msp;
        folder.Packages = partial.Packages;
        foreach (var file in partial.Files)
        {
            if (!string.IsNullOrWhiteSpace(file))
                folder.Files.Add(file);
        }
    }

    private static FolderWork FromResume(ScanResumeFolder saved, string path)
    {
        var name = saved.Name;
        if (string.IsNullOrWhiteSpace(name))
            name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var folder = new FolderWork
        {
            Path = path,
            Name = string.IsNullOrWhiteSpace(name) ? path : name,
            IsTopLevel = saved.IsTopLevel,
            IsRootFiles = saved.IsRootFiles,
            Subfolders = saved.Subfolders,
            Exe = saved.Exe,
            Msi = saved.Msi,
            Msp = saved.Msp,
            Packages = saved.Packages
        };
        foreach (var file in saved.Files)
        {
            if (!string.IsNullOrWhiteSpace(file))
                folder.Files.Add(file);
        }

        return folder;
    }

    private static void SaveFolder(ScanCheckpoint? checkpoint, FolderWork folder, Census census, List<string> discoveryErrors)
    {
        if (checkpoint == null || string.IsNullOrWhiteSpace(folder.Path))
            return;
        checkpoint.FolderEnumerated(new ScanCheckpointFolder
        {
            Path = folder.Path,
            Name = folder.Name,
            IsTopLevel = folder.IsTopLevel,
            IsRootFiles = folder.IsRootFiles,
            EnumerationComplete = true,
            Subfolders = folder.Subfolders,
            Exe = folder.Exe,
            Msi = folder.Msi,
            Msp = folder.Msp,
            Packages = folder.Packages,
            Files = folder.Files.ToList()
        }, CensusOf(census), discoveryErrors, census.Skipped);
    }

    private static ScanCensus CensusOf(Census census) => new()
    {
        Known = census.Known,
        TopLevelFolderCount = census.TopLevelFolderCount,
        SubfolderCount = census.SubfolderCount,
        ExeCount = census.Exe,
        MsiCount = census.Msi,
        MspCount = census.Msp,
        PackageCount = census.Packages
    };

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

    private static void Publish(ProgressPace pace, Status status, Census census, bool force)
    {
        Fill(status, census);
        if (!pace.Due(force))
            return;
        pace.Send(status.Snapshot());
    }

    private static void Fill(Status status, Census census)
    {
        status.CensusKnown = census.Known;
        status.TopLevelFolderCount = census.TopLevelFolderCount;
        status.SubfolderCount = census.SubfolderCount;
        status.Exe = census.Exe;
        status.Msi = census.Msi;
        status.Msp = census.Msp;
        status.Packages = census.Packages;
        status.TopLevelListed = census.TopLevelListed;
        status.TopLevelFinished = census.TopLevelFinished;
        status.Unreadable = census.Errors.Count;
        status.Skipped = census.Skipped.Count;
    }

    /// <summary>
    /// Counts a top level folder whose file list is complete. One with nothing to read, which includes
    /// one that could not be opened, is finished at the same moment.
    /// </summary>
    private static void MarkListed(Census census, FolderWork folder)
    {
        if (!folder.IsTopLevel)
            return;
        census.TopLevelListed++;
        if (folder.Files.Count == 0)
            MarkFinished(census, folder);
    }

    private static void MarkFinished(Census census, FolderWork folder)
    {
        if (!folder.IsTopLevel || folder.Finished)
            return;
        folder.Finished = true;
        census.TopLevelFinished++;
    }

    /// <summary>A resumed scan walks an unfinished folder again, so the same error can come up twice.</summary>
    private static void AddError(List<string> discoveryErrors, string error)
    {
        if (!discoveryErrors.Contains(error))
            discoveryErrors.Add(error);
    }

    private static double EnumFraction(int index, int total) =>
        total <= 0 ? 0 : 0.5 * index / total;

    private static double ReadFraction(int read, int total) =>
        total <= 0 ? 1 : 0.5 + (0.5 * read / total);

    private static void AddFile(Census census, FolderWork folder, string path)
    {
        folder.Files.Add(path);
        var extension = Path.GetExtension(path);
        if (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            folder.Exe++;
            census.Exe++;
        }
        else if (extension.Equals(".msi", StringComparison.OrdinalIgnoreCase))
        {
            folder.Msi++;
            census.Msi++;
        }
        else if (extension.Equals(".msp", StringComparison.OrdinalIgnoreCase))
        {
            folder.Msp++;
            census.Msp++;
        }
        else
        {
            folder.Packages++;
            census.Packages++;
        }
    }

    private bool TryGetAttributes(string path, List<string> discoveryErrors, out FileAttributes attributes)
    {
        try
        {
            attributes = _probe.Attributes(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AddError(discoveryErrors, $"{path}: {ex.Message}");
            attributes = default;
            return false;
        }
    }

    private ProgramRecord ReadSafe(string path, string relativeRoot, bool readSignatures)
    {
        try
        {
            // The file was listed earlier, perhaps in an earlier session, and may have gone online-only since.
            if (ScanEntryRules.IsOnlineOnly(_probe.Attributes(path)))
                return FileMetadataReader.Failed(path, relativeRoot, ScanEntryRules.BecameOnlineOnlyMessage);
            return FileMetadataReader.Read(path, relativeRoot, readSignatures);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return FileMetadataReader.Failed(path, relativeRoot, ex.Message);
        }
    }

    private static ScanResult Build(
        ScanRequest request,
        DateTimeOffset started,
        List<string> warnings,
        List<string> discoveryErrors,
        Census census,
        List<ProgramRecord> programs,
        bool cancelled)
    {
        return new ScanResult
        {
            RootPath = census.ResultRoot,
            StartedAt = started,
            FinishedAt = DateTimeOffset.Now,
            Cancelled = cancelled,
            ReadSignatures = request.ReadSignatures,
            Extensions = request.ResolvedExtensions().OrderBy(extension => extension, StringComparer.OrdinalIgnoreCase).ToList(),
            Warnings = warnings,
            DiscoveryErrors = discoveryErrors,
            SkippedEntries = census.Skipped,
            CensusKnown = census.Known,
            TopLevelFolderCount = census.TopLevelFolderCount,
            TopLevelFoldersFinished = census.TopLevelFinished,
            SubfolderCount = census.SubfolderCount,
            ExeCount = census.Exe,
            MsiCount = census.Msi,
            MspCount = census.Msp,
            PackageCount = census.Packages,
            Programs = programs
        };
    }

    private static bool IsDatabase(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".msi", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".msp", StringComparison.OrdinalIgnoreCase);
    }


    private static bool IsCancellation(Exception exception)
    {
        if (exception is OperationCanceledException)
            return true;
        if (exception is AggregateException aggregate)
            return aggregate.Flatten().InnerExceptions.All(item => item is OperationCanceledException);
        return false;
    }

    private sealed class Census
    {
        public bool Known;
        public bool SingleFile;
        public string ResultRoot = "";
        public string RelativeRoot = "";
        public int TopLevelFolderCount;
        public int TopLevelListed;
        public int TopLevelFinished;
        /// <summary>Top level folders an earlier session finished that are still in the scan folder.</summary>
        public int FinishedEarlier;
        public int SubfolderCount;
        public int Exe;
        public int Msi;
        public int Msp;
        public int Packages;
        /// <summary>The folder whose files are being listed now. Its counts are already in the totals above.</summary>
        public FolderWork? Listing;
        /// <summary>True while a new scan is still finding the top level folders, so their count is not final.</summary>
        public bool CountingTopLevel;
        public List<string> Errors = [];
        public List<SkippedEntry> Skipped { get; } = [];
        public List<FolderWork> Folders { get; } = [];

        /// <summary>
        /// Takes back what a listing that was cut short had counted. That folder is listed again from
        /// the start when the scan is resumed, so a total that kept its half count would end too high.
        /// </summary>
        public void DropUnfinishedListing()
        {
            if (Listing is { } folder)
            {
                SubfolderCount -= folder.Subfolders;
                Exe -= folder.Exe;
                Msi -= folder.Msi;
                Msp -= folder.Msp;
                Packages -= folder.Packages;
                Listing = null;
            }

            if (CountingTopLevel)
            {
                Known = false;
                TopLevelFolderCount = 0;
                CountingTopLevel = false;
            }
        }
    }

    /// <summary>
    /// Decides whether a listed file is read and a listed folder is entered, and records each one
    /// that is left out, so nothing is dropped without a trace.
    /// </summary>
    private sealed class EntryGate
    {
        /// <summary>How many linked folders in a row are entered when Windows cannot say which folder each one is.</summary>
        private const int MaxUnidentifiedHops = 8;

        private readonly EntryProbe _probe;
        private readonly List<SkippedEntry> _skipped;
        private readonly HashSet<string> _skippedPaths = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _entered = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string?> _identities = new(StringComparer.OrdinalIgnoreCase);

        public EntryGate(EntryProbe probe, List<SkippedEntry> skipped)
        {
            _probe = probe;
            _skipped = skipped;
        }

        /// <summary>The scan folder. Folders above it are not looked at.</summary>
        public string Root { get; set; } = "";

        public SkippedEntry? LastSkipped { get; private set; }

        public string? LastIdentity { get; private set; }

        public void RestoreIdentities(IEnumerable<string>? identities)
        {
            if (identities == null)
                return;
            foreach (var identity in identities)
            {
                if (!string.IsNullOrWhiteSpace(identity))
                    _entered.Add(identity);
            }
        }

        /// <summary>A resumed scan starts with what the earlier session left out. Anything found again is not added twice.</summary>
        public void Restore(IEnumerable<SkippedEntry> earlier)
        {
            foreach (var entry in earlier)
            {
                if (entry != null && !string.IsNullOrWhiteSpace(entry.Path) && _skippedPaths.Add(Normalize(entry.Path)))
                    _skipped.Add(entry);
            }
        }

        public bool TakeFile(string path, FileAttributes attributes)
        {
            LastSkipped = null;
            var tag = (attributes & FileAttributes.ReparsePoint) != 0 ? _probe.ReparseTag(path) : 0;
            var code = ScanEntryRules.SkipCodeForFile(attributes, tag);
            if (code == null)
                return true;
            Skip(path, SkippedEntry.FileKind, code);
            return false;
        }

        /// <param name="hops">Linked folders between the scan folder and this one that Windows could not identify.</param>
        public bool TakeFolder(string path, FileAttributes attributes, int hops, out int nextHops)
        {
            nextHops = hops;
            LastSkipped = null;
            LastIdentity = null;
            if ((attributes & FileAttributes.ReparsePoint) == 0)
                return true;
            var tag = _probe.ReparseTag(path);
            var target = ReparseTags.IsLink(tag) || tag == 0 ? _probe.LinkTarget(path) : null;
            switch (ScanEntryRules.ForFolder(attributes, tag, target))
            {
                case FolderRule.Walk:
                    return true;
                case FolderRule.SkipLink:
                    Skip(path, SkippedEntry.FolderKind, SkipReasonCodes.FolderLink, target);
                    return false;
            }

            var identity = _probe.FolderIdentity(path);
            LastIdentity = identity;
            if (identity == null)
            {
                LastIdentity = null;
                if (hops >= MaxUnidentifiedHops)
                {
                    Skip(path, SkippedEntry.FolderKind, SkipReasonCodes.FolderRepeat, target, SkipReasonCodes.TooManyLinkedFoldersReason);
                    return false;
                }

                nextHops = hops + 1;
                return true;
            }

            if (IsFolderAbove(path, identity) || !_entered.Add(identity))
            {
                Skip(path, SkippedEntry.FolderKind, SkipReasonCodes.FolderRepeat, target);
                return false;
            }

            return true;
        }

        /// <summary>True when the folder is the same place as the scan folder or a folder between the two: a loop.</summary>
        private bool IsFolderAbove(string path, string identity)
        {
            var root = Normalize(Root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var above = Path.GetDirectoryName(Normalize(path));
            while (!string.IsNullOrEmpty(above))
            {
                if (!_identities.TryGetValue(above, out var known))
                    _identities[above] = known = _probe.FolderIdentity(above);
                if (known == identity)
                    return true;
                var trimmed = above.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (trimmed.Length <= root.Length)
                    return false;
                above = Path.GetDirectoryName(above);
            }

            return false;
        }

        private void Skip(string path, string kind, string code, string? target = null, string? reason = null)
        {
            LastSkipped = null;
            LastIdentity = null;
            if (!_skippedPaths.Add(Normalize(path)))
                return;
            LastSkipped = new SkippedEntry
            {
                Path = path,
                Kind = kind,
                Code = code,
                Reason = reason ?? SkipReasonCodes.Reason(code),
                Target = string.IsNullOrWhiteSpace(target) ? null : target
            };
            _skipped.Add(LastSkipped);
        }
    }

    private sealed class FolderWork
    {
        public string Path = "";
        public string Name = "";
        public bool IsTopLevel;
        public bool IsRootFiles;
        public bool Finished;
        public int Subfolders;
        public int Exe;
        public int Msi;
        public int Msp;
        public int Packages;
        public List<string> Files { get; } = [];
    }

    private sealed class Status
    {
        public string Phase = "";
        public string FolderCount = "";
        public string Activity = "";
        /// <summary>The activity text last put in the message while files are being read.</summary>
        public string MessageActivity = "";
        public string Totals = "";
        public string Scan = "";
        public int Discovered;
        public int Read;
        public int Total;
        public bool Indeterminate = true;
        public double Fraction = -1;
        public bool CensusKnown;
        public int TopLevelFolderCount;
        public int SubfolderCount;
        public int Exe;
        public int Msi;
        public int Msp;
        public int Packages;
        public int TopLevelListed;
        public int TopLevelFinished;
        public int TopLevelChecked;
        public int TopLevelToCheck;
        public int Unreadable;
        public int Skipped;
        public string CurrentFolder = "";
        public bool CurrentIsRoot;

        public ScanProgress Snapshot()
        {
            var activity = Phase == "Reading" && MessageActivity.Length > 0 ? MessageActivity : Activity;
            string message;
            if (Phase == "Listing" && FolderCount.Length > 0)
                message = FolderCount;
            else if (Scan.Length > 0 && activity.Length > 0)
                message = Scan.EndsWith('.') ? Scan + " " + activity : Scan + ". " + activity;
            else if (Scan.Length > 0)
                message = Scan;
            else
                message = activity.Length > 0 ? activity : FolderCount;
            return new ScanProgress
            {
                Phase = Phase,
                Message = message,
                FolderCountLine = FolderCount,
                ActivityLine = Activity,
                TotalsLine = Totals,
                ScanLine = Scan,
                Discovered = Discovered,
                Read = Read,
                Total = Total,
                Indeterminate = Indeterminate,
                Fraction = Fraction,
                CensusKnown = CensusKnown,
                TopLevelFolderCount = TopLevelFolderCount,
                SubfolderCount = SubfolderCount,
                ExeCount = Exe,
                MsiCount = Msi,
                MspCount = Msp,
                PackageCount = Packages,
                TopLevelFoldersListed = TopLevelListed,
                TopLevelFoldersFinished = TopLevelFinished,
                TopLevelFoldersChecked = TopLevelChecked,
                TopLevelFoldersToCheck = TopLevelToCheck,
                CurrentFolderPath = CurrentFolder,
                CurrentFolderIsRoot = CurrentIsRoot,
                UnreadableCount = Unreadable,
                SkippedCount = Skipped
            };
        }
    }

    private sealed class ProgressPace
    {
        private readonly IProgress<ScanProgress>? _progress;
        private long _last;

        public ProgressPace(IProgress<ScanProgress>? progress) => _progress = progress;

        public bool Due(bool force)
        {
            if (_progress == null)
                return false;
            var now = Environment.TickCount64;
            if (!force && now - _last < 100)
                return false;
            _last = now;
            return true;
        }

        /// <summary>Whether an update would be sent now. Unlike <see cref="Due"/> it does not start a new wait.</summary>
        public bool IsDue() => _progress != null && Environment.TickCount64 - _last >= 100;

        public void Send(ScanProgress update) => _progress?.Report(update);
    }
}
