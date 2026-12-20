using System.Text.RegularExpressions;

namespace ProgramFinder.Core;

internal static partial class FileNameHints
{
    public static IReadOnlyList<string> DottedVersions(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];
        var found = new List<string>();
        foreach (Match match in DottedVersion().Matches(text))
        {
            var value = match.Groups[1].Value;
            if (!found.Contains(value, StringComparer.OrdinalIgnoreCase))
                found.Add(value);
        }
        return found;
    }

    public static string? PreferredDottedVersion(string? text)
    {
        var found = DottedVersions(text);
        if (found.Count == 0 || string.IsNullOrWhiteSpace(text))
            return null;

        string? best = null;
        var bestParts = -1;
        var bestIndex = -1;
        foreach (var value in found)
        {
            var index = text.LastIndexOf(value, StringComparison.OrdinalIgnoreCase);
            var parts = value.Count(character => character == '.') + 1;
            if (parts > bestParts || (parts == bestParts && index > bestIndex))
            {
                best = value;
                bestParts = parts;
                bestIndex = index;
            }
        }
        return best;
    }

    public static string? TrailingNumberToken(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return null;
        var stem = Path.GetFileNameWithoutExtension(fileName);
        Match? last = null;
        foreach (Match match in NumberToken().Matches(stem))
            last = match;
        return last?.Groups[1].Value;
    }

    [GeneratedRegex(@"(?i)(?:^|[^0-9])v?(\d{1,5}\.\d{1,5}(?:\.\d{1,5}){0,2})(?=$|[^0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex DottedVersion();

    [GeneratedRegex(@"(?<=^|[^0-9])(\d{3,8})(?=$|[^0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex NumberToken();
}
