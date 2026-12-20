namespace ProgramFinder.Core;

/// <summary>
/// One machine-readable reason attached to a record. A reason is either in
/// <see cref="ProgramRecord.AttentionReasons"/> (the version is in doubt) or in
/// <see cref="ProgramRecord.VersionDifferences"/> (sources differ, for information only).
/// </summary>
public sealed class VersionReason
{
    /// <summary>A stable code from <see cref="VersionReasonCodes"/>.</summary>
    public string Code { get; set; } = "";

    /// <summary>A few words, short enough for a grid cell.</summary>
    public string Summary { get; set; } = "";

    /// <summary>The full reason in plain language.</summary>
    public string Detail { get; set; } = "";

    /// <summary>The sources involved and the value each one gave.</summary>
    public List<VersionReasonSource> Sources { get; set; } = [];
}

public sealed class VersionReasonSource
{
    public string Source { get; set; } = "";
    public string Value { get; set; } = "";
}

public static class VersionReasonCodes
{
    // Attention: these set NeedsAttention.
    public const string ReadError = "read-error";
    public const string NoVersion = "no-version";
    public const string PlaceholderVersion = "placeholder-version";
    public const string LowConfidence = "low-confidence";
    public const string ConflictingGuesses = "conflicting-guesses";
    /// <summary>Only on a record from an older pack that could not be assessed again.</summary>
    public const string FlaggedByOlderVersion = "flagged-by-older-version";

    // Information only: these never set NeedsAttention.
    public const string FileNameDiffers = "file-name-differs";
    public const string OriginalFileNameDiffers = "original-file-name-differs";
    public const string ProductNameDiffers = "product-name-differs";
    public const string FolderNameDiffers = "folder-name-differs";
    public const string FileVersionDiffers = "file-version-differs";
    public const string NumericVersionDiffers = "numeric-version-differs";
    public const string VersionDiffers = "version-differs";
    public const string PlaceholderIgnored = "placeholder-ignored";
}
