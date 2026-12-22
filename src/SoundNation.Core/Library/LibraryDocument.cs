using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Library;

/// <summary>
/// The content of <c>library.json</c>. docs/library-format.md describes the format and the rules for
/// changing it.
/// </summary>
internal sealed record LibraryDocument
{
    /// <summary>The schema version this build reads and writes.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Gets the schema version. A newer build's higher number is kept.</summary>
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>
    /// Gets the oldest schema version whose builds may save this document, if a newer build set one.
    /// An older build opens the library read-only.
    /// </summary>
    public int? MinimumWriterVersion { get; init; }

    public ImmutableArray<Sound> Sounds { get; init; } = [];

    public ImmutableArray<Board> Boards { get; init; } = [];

    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }

    [JsonIgnore]
    public bool CanBeSavedByThisBuild => MinimumWriterVersion is null or <= CurrentSchemaVersion;
}
