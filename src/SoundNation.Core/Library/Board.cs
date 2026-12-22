using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Library;

/// <summary>
/// A named, ordered page of sounds. A sound can be on several boards, and at most once on each.
/// </summary>
public sealed record Board
{
    /// <summary>Gets the ID.</summary>
    public BoardId Id { get; init; }

    /// <summary>Gets the name shown to the user.</summary>
    public string Name { get; init; } = "";

    /// <summary>Gets the sounds in the order they are shown.</summary>
    public ImmutableArray<BoardItem> Items { get; init; } = [];

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}
