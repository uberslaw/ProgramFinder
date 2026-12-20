namespace ProgramFinder.Core;

internal static class EvidenceText
{
    public static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var trimmed = value.Trim().TrimEnd('\0');
        return trimmed.Length == 0 ? null : trimmed;
    }

    public static string? CommonName(string? subject)
    {
        if (string.IsNullOrWhiteSpace(subject))
            return null;
        foreach (var part in subject.Split(','))
        {
            var trimmed = part.Trim();
            if (!trimmed.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
                continue;
            var value = trimmed[3..].Trim().Trim('"');
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        return null;
    }

    public static string? RedactUrl(string? url)
    {
        var trimmed = Clean(url);
        if (trimmed == null)
            return null;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
            return trimmed;
        if (string.IsNullOrEmpty(uri.Query))
            return uri.ToString();
        return uri.GetLeftPart(UriPartial.Path) + " (query removed)";
    }

    public static string FormatSize(long bytes)
    {
        string[] units = ["bytes", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes:N0} bytes" : $"{value:0.#} {units[unit]}";
    }

    public static string? DescribeLanguage(string? value)
    {
        var trimmed = Clean(value);
        if (trimmed == null || !int.TryParse(trimmed, out var lcid))
            return trimmed;
        return Languages.TryGetValue(lcid, out var name) ? $"{trimmed} ({name})" : trimmed;
    }

    public static string? DescribeZone(int? zone) => zone switch
    {
        0 => "Local machine",
        1 => "Intranet",
        2 => "Trusted sites",
        3 => "Internet",
        4 => "Restricted sites",
        null => null,
        _ => zone.Value.ToString()
    };

    public static string? Utc(DateTimeOffset? value) =>
        value?.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'");

    private static readonly Dictionary<int, string> Languages = new()
    {
        [1028] = "Chinese, Traditional",
        [1031] = "German",
        [1033] = "English, United States",
        [1036] = "French",
        [1040] = "Italian",
        [1041] = "Japanese",
        [1042] = "Korean",
        [1046] = "Portuguese, Brazil",
        [2052] = "Chinese, Simplified",
        [3082] = "Spanish"
    };
}
