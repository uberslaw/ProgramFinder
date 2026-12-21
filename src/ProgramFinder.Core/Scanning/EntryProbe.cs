using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ProgramFinder.Core;

/// <summary>
/// What the scanner asks Windows about one file or folder before deciding what to do with it.
/// No call here reads file contents. Tests replace it to supply attributes that cannot be created on a test PC.
/// </summary>
public class EntryProbe
{
    public virtual FileAttributes Attributes(string path) => File.GetAttributes(path);

    /// <summary>The reparse tag as the parent folder lists it, or 0 when there is none or it cannot be read.</summary>
    public virtual uint ReparseTag(string path)
    {
        var handle = FindFirstFileW(Extended(path), out var data);
        if (handle == InvalidHandle)
            return 0;
        FindClose(handle);
        return (data.Attributes & (uint)FileAttributes.ReparsePoint) != 0 ? data.Reserved0 : 0;
    }

    /// <summary>Where a junction or symbolic link to a folder points, or null when it is not one or cannot be read.</summary>
    public virtual string? LinkTarget(string path)
    {
        try
        {
            var info = new DirectoryInfo(path);
            return info.ResolveLinkTarget(returnFinalTarget: false)?.FullName ?? info.LinkTarget;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// A value that is the same for two paths exactly when they are the same folder, or null when
    /// Windows cannot say. Links are followed, so a link and the folder it points to give the same value.
    /// </summary>
    public virtual string? FolderIdentity(string path)
    {
        using var handle = CreateFileW(Extended(path), 0, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var info))
            return null;
        // Some network storage reports no file number at all.
        if (info.FileIndexHigh == 0 && info.FileIndexLow == 0)
            return null;
        return $"{info.VolumeSerialNumber:X8}:{info.FileIndexHigh:X8}{info.FileIndexLow:X8}";
    }

    private const uint ShareAll = 7;
    private const uint OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000;
    private static readonly IntPtr InvalidHandle = new(-1);

    /// <summary>The form Windows accepts for paths longer than 260 characters.</summary>
    private static string Extended(string path)
    {
        if (path.Length < 248 || path.StartsWith(@"\\?\", StringComparison.Ordinal))
            return path;
        return path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    private struct FindData
    {
        public uint Attributes;
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint Reserved0;
        public uint Reserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string FileName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string AlternateFileName;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct HandleFileInformation
    {
        public uint Attributes;
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindFirstFileW(string name, out FindData data);

    [DllImport("kernel32.dll")]
    private static extern bool FindClose(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out HandleFileInformation info);
}
