using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using ProgramFinder.Core;

namespace ProgramFinder.Tests;

internal static class TestSupport
{
    public static string CreateFolder()
    {
        var path = Path.Combine(Path.GetTempPath(), "program-finder-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    public static void DeleteFolder(string path)
    {
        // Deleting a folder that holds a junction removes the junction and then reports an error
        // without removing the folders around it, so a second pass is needed to finish.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    public static Task<ScanResult> Scan(string root) =>
        new SoftwareFileScanner().ScanAsync(new ScanRequest
        {
            RootPath = root,
            ReadSignatures = false,
            MaxDegreeOfParallelism = 2
        }, progress: null, onRecord: null, CancellationToken.None);

    /// <summary>A program on every test PC that carries a real version.</summary>
    public static string RealProgram()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        Assert.True(File.Exists(path), "dotnet.exe was not in Program Files.");
        return path;
    }

    /// <summary>
    /// Marks a file with a reparse tag, which needs no special rights. Windows then refuses to open the
    /// file unless a driver for that tag is installed, so this gives a real attribute and tag to list,
    /// not a file that reads.
    /// </summary>
    public static void SetReparseTag(string file, uint tag)
    {
        var buffer = new byte[12];
        BitConverter.GetBytes(tag).CopyTo(buffer, 0);
        BitConverter.GetBytes((ushort)4).CopyTo(buffer, 4);
        SetReparsePoint(file, buffer);
    }

    /// <summary>Makes an empty folder into a junction, which needs no special rights.</summary>
    public static void CreateJunction(string link, string target)
    {
        Directory.CreateDirectory(link);
        var print = Path.GetFullPath(target);
        var substitute = Encoding.Unicode.GetBytes(@"\??\" + print);
        var printed = Encoding.Unicode.GetBytes(print);
        var buffer = new byte[8 + 8 + substitute.Length + 2 + printed.Length + 2];
        BitConverter.GetBytes(ReparseTags.MountPoint).CopyTo(buffer, 0);
        BitConverter.GetBytes((ushort)(buffer.Length - 8)).CopyTo(buffer, 4);
        BitConverter.GetBytes((ushort)0).CopyTo(buffer, 8);
        BitConverter.GetBytes((ushort)substitute.Length).CopyTo(buffer, 10);
        BitConverter.GetBytes((ushort)(substitute.Length + 2)).CopyTo(buffer, 12);
        BitConverter.GetBytes((ushort)printed.Length).CopyTo(buffer, 14);
        substitute.CopyTo(buffer, 16);
        printed.CopyTo(buffer, 16 + substitute.Length + 2);
        SetReparsePoint(link, buffer);
    }

    private static void SetReparsePoint(string path, byte[] buffer)
    {
        const uint genericWrite = 0x40000000;
        const uint backupSemantics = 0x02000000;
        const uint openReparsePoint = 0x00200000;
        const uint setReparsePoint = 0x000900A4;
        using var handle = CreateFileW(path, genericWrite, 7, IntPtr.Zero, 3, backupSemantics | openReparsePoint, IntPtr.Zero);
        Assert.False(handle.IsInvalid, $"Could not open {path}: error {Marshal.GetLastWin32Error()}.");
        var done = DeviceIoControl(handle, setReparsePoint, buffer, buffer.Length, IntPtr.Zero, 0, out _, IntPtr.Zero);
        Assert.True(done, $"Could not mark {path}: error {Marshal.GetLastWin32Error()}.");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, int inputSize, IntPtr output, int outputSize, out int returned, IntPtr overlapped);
}

/// <summary>
/// Answers for chosen paths with attributes that cannot be created on a test PC, such as a cloud
/// placeholder or a DFS folder. Every other path gets the real answer from Windows.
/// </summary>
internal sealed class FakeProbe : EntryProbe
{
    private readonly Dictionary<string, int> _attributeCalls = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, FileAttributes> AttributesOf { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What the attributes are from the second time they are asked for.</summary>
    public Dictionary<string, FileAttributes> LaterAttributesOf { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, uint> Tags { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string?> Targets { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string?> Identities { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>When true, Windows cannot say which folder any path is.</summary>
    public bool NoIdentities { get; set; }

    public string? RealIdentity(string path) => base.FolderIdentity(path);

    public override FileAttributes Attributes(string path)
    {
        int calls;
        lock (_attributeCalls)
            calls = _attributeCalls[path] = _attributeCalls.GetValueOrDefault(path) + 1;
        if (calls > 1 && LaterAttributesOf.TryGetValue(path, out var later))
            return later;
        return AttributesOf.TryGetValue(path, out var attributes) ? attributes : base.Attributes(path);
    }

    public override uint ReparseTag(string path) =>
        Tags.TryGetValue(path, out var tag) ? tag : base.ReparseTag(path);

    public override string? LinkTarget(string path) =>
        Targets.TryGetValue(path, out var target) ? target : base.LinkTarget(path);

    public override string? FolderIdentity(string path)
    {
        if (NoIdentities)
            return null;
        return Identities.TryGetValue(path, out var identity) ? identity : base.FolderIdentity(path);
    }
}
