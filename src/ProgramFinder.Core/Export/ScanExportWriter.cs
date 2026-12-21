using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ProgramFinder.Core;

public static class ScanExportWriter
{
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static void WriteVerified(string path, ScanExport export)
    {
        export.ProgramCount = export.Programs.Count;
        export.ToolVersion = string.IsNullOrWhiteSpace(export.ToolVersion) ? ScanExport.CurrentToolVersion : export.ToolVersion;
        export.HowToUseWithAi ??= ScanExport.HowToUseText;
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var json = JsonSerializer.Serialize(export, JsonOptions);
        File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var back = Read(path);
        if (back.Programs.Count != export.Programs.Count)
            throw new InvalidDataException($"Export verification failed for {path}. The program count on disk does not match what was written.");
        if (!string.Equals(back.RootPath, export.RootPath, StringComparison.Ordinal))
            throw new InvalidDataException($"Export verification failed for {path}. The root path on disk does not match what was written.");
        if (export.Programs.Count > 0 && !string.Equals(back.Programs[0].FullPath, export.Programs[0].FullPath, StringComparison.Ordinal))
            throw new InvalidDataException($"Export verification failed for {path}. The first program path on disk does not match what was written.");
        if (back.InProgress != export.InProgress)
            throw new InvalidDataException($"Export verification failed for {path}. The in-progress flag on disk does not match what was written.");
    }

    public static ScanExport Read(string path)
    {
        var export = JsonSerializer.Deserialize<ScanExport>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException($"The pack did not contain any data: {path}");
        export.Programs ??= [];
        export.Programs.RemoveAll(program => program == null);
        export.Extensions ??= [];
        export.Warnings ??= [];
        export.DiscoveryErrors ??= [];
        export.SkippedEntries ??= [];
        export.SkippedEntries.RemoveAll(entry => entry == null);
        // Packs written before reasons existed are assessed again here, from the values they carry.
        DateTimeOffset? scannedAt = export.FinishedAt == default ? null : export.FinishedAt;
        foreach (var program in export.Programs)
            ProgramRecordFinisher.Refresh(program, scannedAt);
        return export;
    }

    public static void WriteCsv(string path, IReadOnlyList<ProgramRecord> programs)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        // New columns go on the end so a sheet built on the earlier column order keeps working.
        const string header = "fileName,relativePath,fullPath,displayName,productName,publisher,bestVersion,bestVersionSource,bestVersionConfidence,versionDisagreement,versionNotes,fileVersion,productVersion,kind,role,architecture,isSigned,signer,downloadUrl,sizeBytes,modifiedUtc,readError,searchQueries,needsAttention,attentionReasonCodes,attentionReasons,versionDifferenceCodes,versionDifferences";
        var lines = new List<string> { header };
        foreach (var program in programs)
        {
            lines.Add(string.Join(',',
                Cell(program.FileName),
                Cell(program.RelativePath),
                Cell(program.FullPath),
                Cell(program.DisplayName),
                Cell(program.ProductName),
                Cell(program.Publisher),
                Cell(program.BestVersion),
                Cell(program.BestVersionSource),
                Cell(program.BestVersionConfidence),
                program.VersionDisagreement ? "true" : "false",
                Cell(program.VersionNotes),
                Cell(program.FileVersion),
                Cell(program.ProductVersion),
                Cell(program.Kind),
                Cell(program.Role),
                Cell(program.Architecture),
                program.IsSigned switch { true => "true", false => "false", _ => "" },
                Cell(program.Signer),
                Cell(program.DownloadUrl),
                program.SizeBytes?.ToString() ?? "",
                Cell(program.ModifiedUtc?.ToUniversalTime().ToString("o")),
                Cell(program.ReadError),
                Cell(string.Join(" | ", program.SearchQueries)),
                program.NeedsAttention ? "true" : "false",
                Cell(string.Join(" | ", program.AttentionReasons.Select(reason => reason.Code))),
                Cell(string.Join(" | ", program.AttentionReasons.Select(reason => reason.Detail))),
                Cell(string.Join(" | ", program.VersionDifferences.Select(reason => reason.Code))),
                Cell(string.Join(" | ", program.VersionDifferences.Select(reason => reason.Detail)))));
        }

        File.WriteAllLines(path, lines, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        var written = File.ReadAllLines(path);
        if (written.Length == 0 || written[0] != header)
            throw new InvalidDataException($"CSV verification failed for {path}. The header on disk does not match what was written.");
    }

    private static string Cell(string? value)
    {
        var text = value ?? "";
        if (text.Contains('"') || text.Contains(',') || text.Contains('\n') || text.Contains('\r'))
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        return text;
    }
}
