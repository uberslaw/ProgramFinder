namespace ProgramFinder.Core;

internal static class MarkOfTheWebReader
{
    public static void Apply(ProgramRecord record)
    {
        try
        {
            using var stream = new FileStream(record.FullPath + ":Zone.Identifier", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var text = reader.ReadToEnd();
            if (text.Length > 8192)
                text = text[..8192];

            var zone = Field(text, "ZoneId");
            if (int.TryParse(zone, out var zoneId))
            {
                record.ZoneId = zoneId;
                record.ZoneName = EvidenceText.DescribeZone(zoneId);
            }

            record.DownloadUrl = EvidenceText.RedactUrl(Field(text, "HostUrl") ?? Field(text, "ReferrerUrl"));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string? Field(string text, string name)
    {
        foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            var split = line.IndexOf('=');
            if (split <= 0)
                continue;
            if (!line[..split].Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
                continue;
            var value = line[(split + 1)..].Trim();
            return value.Length == 0 ? null : value;
        }
        return null;
    }
}
