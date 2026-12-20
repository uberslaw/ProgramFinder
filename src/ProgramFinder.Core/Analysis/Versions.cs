using System.Text.RegularExpressions;

namespace ProgramFinder.Core;

internal static partial class Versions
{
    public static bool IsUnusedDefault(string? value)
    {
        var token = Token(value);
        return token is "1.0.0.0" or "0.0.0.0" or "0.0.0.1" or "1.0.0.1";
    }

    public static bool LooksLikeVersion(string? value) => Parts(value).Length >= 2;

    public static bool Same(string? left, string? right)
    {
        var leftParts = Parts(left);
        var rightParts = Parts(right);
        if (leftParts.Length == 0 || rightParts.Length == 0)
            return string.Equals(left?.Trim(), right?.Trim(), StringComparison.OrdinalIgnoreCase);

        var count = Math.Max(leftParts.Length, rightParts.Length);
        for (var index = 0; index < count; index++)
        {
            var leftPart = index < leftParts.Length ? leftParts[index] : 0;
            var rightPart = index < rightParts.Length ? rightParts[index] : 0;
            if (leftPart != rightPart)
                return false;
        }
        return true;
    }

    /// <summary>
    /// Looser than <see cref="Same"/>, for deciding whether two sources differ. A shorter version that
    /// is a prefix of a longer one agrees with it, so 4.13.39 agrees with 4.13.39.59135.
    /// </summary>
    public static bool Agree(string? left, string? right)
    {
        var leftParts = Parts(left);
        var rightParts = Parts(right);
        if (leftParts.Length == 0 || rightParts.Length == 0)
            return string.Equals(left?.Trim(), right?.Trim(), StringComparison.OrdinalIgnoreCase);

        var count = Math.Min(leftParts.Length, rightParts.Length);
        for (var index = 0; index < count; index++)
        {
            if (leftParts[index] != rightParts[index])
                return false;
        }
        return true;
    }

    public static string? Token(string? value)
    {
        var parts = Parts(value);
        return parts.Length == 0 ? null : string.Join('.', parts);
    }

    public static int[] Parts(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return [];
        var match = Dotted().Match(raw.Replace(',', '.'));
        if (!match.Success)
            return [];
        var bits = match.Value.Split('.');
        var numbers = new int[bits.Length];
        for (var index = 0; index < bits.Length; index++)
        {
            if (!int.TryParse(bits[index], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out numbers[index]))
                return [];
        }
        return numbers;
    }

    [GeneratedRegex(@"\d{1,5}(?:\.\d{1,5}){1,3}", RegexOptions.CultureInvariant)]
    private static partial Regex Dotted();
}
