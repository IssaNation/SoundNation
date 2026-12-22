using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Library;

/// <summary>
/// A sound's place on a board.
/// </summary>
public sealed record BoardItem
{
    /// <summary>Gets the sound.</summary>
    public SoundId Sound { get; init; }

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}
