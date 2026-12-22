using System.Text.Json.Serialization;

namespace SoundNation.Core.Backups;

/// <summary>
/// The content of <c>backup.json</c>, which every backup has next to the files.
/// </summary>
internal sealed record BackupHeader
{
    /// <summary>The format this build writes. One with a higher number is not read.</summary>
    public const int CurrentFormat = 1;

    public int Format { get; init; }

    public string? Reason { get; init; }

    /// <summary>Gets the version of SoundNation that made the backup.</summary>
    public string? AppVersion { get; init; }

    public int? Sounds { get; init; }

    /// <summary>Gets the ID of the restore that this backup was made for.</summary>
    public string? RestoreId { get; init; }

    /// <summary>Gets the SHA-256 of the library file, because a damaged ZIP file does not always say so.</summary>
    public string? LibrarySha256 { get; init; }

    /// <summary>Gets the SHA-256 of the settings file.</summary>
    public string? SettingsSha256 { get; init; }
}

/// <summary>
/// The content of <c>restore.json</c>: what the next start has to restore.
/// </summary>
internal sealed record RestoreRequest
{
    public string? Id { get; init; }

    public string? Backup { get; init; }

    public bool Library { get; init; }

    public bool Settings { get; init; }
}

// Source-generated serialization: no reflection, so it is trim- and Native AOT-safe.
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BackupHeader))]
[JsonSerializable(typeof(RestoreRequest))]
internal sealed partial class BackupJsonContext : JsonSerializerContext;
