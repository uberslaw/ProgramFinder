using System.Text.Json.Serialization;

namespace ProgramFinder.Core;

public sealed class ProgramRecord
{
    public string FullPath { get; set; } = "";
    public string RelativePath { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Extension { get; set; } = "";
    public string? Kind { get; set; }
    public string? Role { get; set; }
    public string? DisplayName { get; set; }
    public string? FolderContext { get; set; }

    public long? SizeBytes { get; set; }
    public DateTimeOffset? ModifiedUtc { get; set; }
    public DateTimeOffset? CreatedUtc { get; set; }

    public string? ProductName { get; set; }
    public string? FileDescription { get; set; }
    public string? Publisher { get; set; }
    public string? Manufacturer { get; set; }
    public string? PublisherDisplayName { get; set; }
    public string? CompanyName { get; set; }
    public string? ProductVersion { get; set; }
    public string? ProductVersionNumeric { get; set; }
    public string? FileVersion { get; set; }
    public string? FileVersionNumeric { get; set; }
    public string? OriginalFileName { get; set; }
    public string? InternalName { get; set; }
    public string? Copyright { get; set; }
    public string? Comments { get; set; }
    public string? Language { get; set; }
    public string? Architecture { get; set; }
    public string? PeSubsystem { get; set; }
    public DateTimeOffset? PeLinkerTimestampUtc { get; set; }
    public bool? IsPreRelease { get; set; }
    public bool? IsPatched { get; set; }
    public string? PrivateBuild { get; set; }
    public string? SpecialBuild { get; set; }

    public bool? IsSigned { get; set; }
    public string? Signer { get; set; }
    public string? SignerSubject { get; set; }
    public string? SignerThumbprint { get; set; }
    public DateTimeOffset? SignerNotAfterUtc { get; set; }
    public string? SignatureError { get; set; }

    public string? ProductCode { get; set; }
    public string? UpgradeCode { get; set; }
    public string? PackageCode { get; set; }
    public string? PackageIdentity { get; set; }
    public string? PackagePublisher { get; set; }
    public Dictionary<string, string>? PackageProperties { get; set; }

    public string? DownloadUrl { get; set; }
    public int? ZoneId { get; set; }
    public string? ZoneName { get; set; }

    public string? BestVersion { get; set; }
    public string? BestVersionSource { get; set; }
    public string? BestVersionConfidence { get; set; }
    public bool VersionDisagreement { get; set; }
    public string? VersionNotes { get; set; }
    public bool NeedsAttention { get; set; }
    public List<VersionEvidence> Evidence { get; set; } = [];

    public List<string> SearchQueries { get; set; } = [];
    public string? AiBrief { get; set; }
    public string? ReadError { get; set; }

    [JsonIgnore]
    public string? ChangeLabel { get; set; }

    [JsonIgnore]
    public string SizeDisplay => SizeBytes is long bytes ? EvidenceText.FormatSize(bytes) : "";

    [JsonIgnore]
    public string ModifiedDisplay => ModifiedUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "";
}

public sealed class VersionEvidence
{
    public string Source { get; set; } = "";
    public string Value { get; set; } = "";
    public string Confidence { get; set; } = "";
    public int Score { get; set; }
    public string? Detail { get; set; }
}
