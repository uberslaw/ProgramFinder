using System.Diagnostics;

namespace ProgramFinder.Core;

internal static class PeMetadata
{
    public static void Apply(ProgramRecord record)
    {
        var info = FileVersionInfo.GetVersionInfo(record.FullPath);
        record.ProductName ??= EvidenceText.Clean(info.ProductName);
        record.FileDescription ??= EvidenceText.Clean(info.FileDescription);
        record.CompanyName ??= EvidenceText.Clean(info.CompanyName);
        record.ProductVersion ??= VersionOrNumeric(info.ProductVersion, info.ProductMajorPart, info.ProductMinorPart, info.ProductBuildPart, info.ProductPrivatePart);
        record.FileVersion ??= VersionOrNumeric(info.FileVersion, info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);
        record.ProductVersionNumeric ??= Numeric(info.ProductMajorPart, info.ProductMinorPart, info.ProductBuildPart, info.ProductPrivatePart);
        record.FileVersionNumeric ??= Numeric(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);
        record.OriginalFileName ??= EvidenceText.Clean(info.OriginalFilename);
        record.InternalName ??= EvidenceText.Clean(info.InternalName);
        record.Copyright ??= EvidenceText.Clean(info.LegalCopyright);
        record.Comments ??= EvidenceText.Clean(info.Comments);
        record.Language ??= EvidenceText.Clean(info.Language);
        record.PrivateBuild ??= EvidenceText.Clean(info.PrivateBuild);
        record.SpecialBuild ??= EvidenceText.Clean(info.SpecialBuild);
        if (info.IsPreRelease)
            record.IsPreRelease = true;
        if (info.IsPatched)
            record.IsPatched = true;

        var header = ReadHeader(record.FullPath);
        record.Architecture ??= header.Architecture;
        record.PeSubsystem ??= header.Subsystem;
        record.PeLinkerTimestampUtc ??= header.LinkerTimestampUtc;
    }

    private static string? VersionOrNumeric(string? textual, int major, int minor, int build, int privatePart) =>
        EvidenceText.Clean(textual) ?? Numeric(major, minor, build, privatePart);

    private static string? Numeric(int major, int minor, int build, int privatePart)
    {
        if (major == 0 && minor == 0 && build == 0 && privatePart == 0)
            return null;
        return $"{major}.{minor}.{build}.{privatePart}";
    }

    private static PeHeader ReadHeader(string path)
    {
        // Opening is outside the guard below. A file that cannot be opened at all is then reported
        // as a read error, instead of looking like a file that simply carries no version.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        try
        {
            Span<byte> dos = stackalloc byte[64];
            if (stream.Read(dos) < 64 || dos[0] != 0x4D || dos[1] != 0x5A)
                return PeHeader.Unknown;

            var peOffset = BitConverter.ToInt32(dos.Slice(0x3C, 4));
            if (peOffset <= 0 || peOffset > 1024 * 1024)
                return PeHeader.Unknown;

            stream.Position = peOffset;
            Span<byte> pe = stackalloc byte[24];
            if (stream.Read(pe) < 24 || pe[0] != 0x50 || pe[1] != 0x45 || pe[2] != 0 || pe[3] != 0)
                return PeHeader.Unknown;

            var machine = BitConverter.ToUInt16(pe.Slice(4, 2));
            var timestamp = BitConverter.ToUInt32(pe.Slice(8, 4));
            var optionalSize = BitConverter.ToUInt16(pe.Slice(20, 2));
            string? subsystem = null;
            if (optionalSize >= 70)
            {
                Span<byte> optional = stackalloc byte[70];
                if (stream.Read(optional) >= 70)
                    subsystem = DescribeSubsystem(BitConverter.ToUInt16(optional.Slice(68, 2)));
            }

            return new PeHeader(DescribeMachine(machine), subsystem, LinkerTime(timestamp));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return PeHeader.Unknown;
        }
    }

    private static DateTimeOffset? LinkerTime(uint timestamp)
    {
        if (timestamp == 0)
            return null;
        try
        {
            var linked = DateTimeOffset.FromUnixTimeSeconds(timestamp);
            if (linked.Year >= 1995 && linked < DateTimeOffset.UtcNow.AddDays(2))
                return linked;
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
        return null;
    }

    private static string? DescribeMachine(ushort machine) => machine switch
    {
        0x014C => "x86",
        0x8664 => "x64",
        0xAA64 => "ARM64",
        0x01C0 or 0x01C4 => "ARM",
        0x0200 => "IA64",
        _ => null
    };

    private static string? DescribeSubsystem(ushort subsystem) => subsystem switch
    {
        2 => "Windows application",
        3 => "Console",
        1 => "Native",
        _ => null
    };

    private readonly record struct PeHeader(string? Architecture, string? Subsystem, DateTimeOffset? LinkerTimestampUtc)
    {
        public static PeHeader Unknown { get; } = new(null, null, null);
    }
}
