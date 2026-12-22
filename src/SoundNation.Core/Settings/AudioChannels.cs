using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Settings;

/// <summary>
/// The settings of the engine channels.
/// </summary>
public sealed record AudioChannels
{
    /// <summary>Gets the microphone channel.</summary>
    public ChannelSettings Microphone
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>Gets the sounds channel.</summary>
    public ChannelSettings Sounds
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}
