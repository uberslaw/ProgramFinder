using System.Runtime.ExceptionServices;

namespace ProgramFinder.Core;

public static class FileMetadataReader
{
    public static ProgramRecord Read(string fullPath, string relativeRoot, bool readSignatures)
    {
        if (IsDatabase(fullPath) && Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            return RunOnSta(() => ReadCore(fullPath, relativeRoot, readSignatures));
        return ReadCore(fullPath, relativeRoot, readSignatures);
    }

    public static ProgramRecord Failed(string fullPath, string relativeRoot, string message)
    {
        ProgramRecord record;
        try
        {
            record = CreateShell(fullPath, relativeRoot);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            record = new ProgramRecord
            {
                FullPath = fullPath,
                FileName = Path.GetFileName(fullPath)
            };
        }

        record.ReadError = message;
        ProgramRecordFinisher.Finish(record);
        return record;
    }

    private static ProgramRecord ReadCore(string fullPath, string relativeRoot, bool readSignatures)
    {
        var record = CreateShell(fullPath, relativeRoot);
        try
        {
            Enrich(record, readSignatures);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Append(record, ex.Message);
        }

        ProgramRecordFinisher.Finish(record);
        return record;
    }

    private static void Enrich(ProgramRecord record, bool readSignatures)
    {
        try
        {
            Stat(record);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Append(record, ex.Message);
        }

        var extension = record.Extension;
        if (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            try { PeMetadata.Apply(record); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { Append(record, "Executable metadata: " + ex.Message); }
        }
        else if (IsDatabase(record.FullPath))
        {
            try { MsiMetadataReader.Apply(record); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { Append(record, "Installer metadata: " + ex.Message); }
        }
        else if (IsPackage(extension))
        {
            try { PackageMetadataReader.Apply(record); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { Append(record, "Package metadata: " + ex.Message); }
        }

        record.Architecture ??= FileFacts.ArchitectureFromName(record.FileName);

        if (readSignatures && IsAuthenticode(extension))
        {
            try { SignatureReader.Apply(record); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { record.SignatureError = ex.Message; }
        }

        try { MarkOfTheWebReader.Apply(record); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Append(record, "Download mark: " + ex.Message); }
    }

    private static ProgramRecord CreateShell(string fullPath, string relativeRoot)
    {
        var relative = Path.GetRelativePath(relativeRoot, fullPath);
        var fileName = Path.GetFileName(fullPath);
        var extension = Path.GetExtension(fullPath).ToLowerInvariant();
        return new ProgramRecord
        {
            FullPath = fullPath,
            RelativePath = relative,
            FileName = fileName,
            Extension = extension,
            Kind = FileFacts.KindFor(extension),
            Role = FileFacts.RoleFor(fileName, extension),
            FolderContext = FileFacts.FolderContext(relative)
        };
    }

    private static void Stat(ProgramRecord record)
    {
        var info = new FileInfo(record.FullPath);
        // A link to a file has no size of its own. The file it points to is the one that gets read.
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0
            && info.LinkTarget != null
            && info.ResolveLinkTarget(returnFinalTarget: true) is FileInfo target)
        {
            info = target;
        }

        record.SizeBytes = info.Length;
        record.ModifiedUtc = new DateTimeOffset(info.LastWriteTimeUtc);
        record.CreatedUtc = new DateTimeOffset(info.CreationTimeUtc);
    }

    private static void Append(ProgramRecord record, string message)
    {
        record.ReadError = string.IsNullOrWhiteSpace(record.ReadError) ? message : record.ReadError + " " + message;
    }

    private static bool IsDatabase(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".msi", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".msp", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPackage(string extension) =>
        extension.Equals(".msix", StringComparison.OrdinalIgnoreCase)
        || extension.Equals(".appx", StringComparison.OrdinalIgnoreCase)
        || extension.Equals(".msixbundle", StringComparison.OrdinalIgnoreCase)
        || extension.Equals(".appxbundle", StringComparison.OrdinalIgnoreCase);

    private static bool IsAuthenticode(string extension) =>
        extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)
        || extension.Equals(".msi", StringComparison.OrdinalIgnoreCase)
        || extension.Equals(".msp", StringComparison.OrdinalIgnoreCase);

    private static ProgramRecord RunOnSta(Func<ProgramRecord> work)
    {
        ProgramRecord? result = null;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { result = work(); }
            catch (Exception ex) { error = ex; }
        })
        {
            IsBackground = true,
            Name = "Program Finder installer reader"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null)
            ExceptionDispatchInfo.Capture(error).Throw();
        return result ?? throw new InvalidOperationException("Installer metadata was not read.");
    }
}
