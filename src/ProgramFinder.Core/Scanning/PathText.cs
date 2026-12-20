namespace ProgramFinder.Core;

public static class PathText
{
    /// <summary>
    /// Cuts the middle out of a long path so both ends stay readable and the result is never longer
    /// than <paramref name="maxLength"/>. The cut falls on a folder boundary when one is close.
    /// </summary>
    public static string ShortenMiddle(string? path, int maxLength)
    {
        if (string.IsNullOrEmpty(path))
            return "";
        maxLength = Math.Max(maxLength, 8);
        if (path.Length <= maxLength)
            return path;

        var budget = maxLength - 1;
        var tailLength = budget * 3 / 5;
        var headLength = budget - tailLength;

        var head = path[..headLength];
        var headCut = head.LastIndexOfAny(Separators);
        if (headCut >= headLength / 2)
            head = head[..(headCut + 1)];

        var tail = path[^tailLength..];
        var tailCut = tail.IndexOfAny(Separators);
        if (tailCut >= 0 && tailCut <= tailLength / 2)
            tail = tail[tailCut..];

        return head + "…" + tail;
    }

    private static readonly char[] Separators = ['\\', '/'];
}
