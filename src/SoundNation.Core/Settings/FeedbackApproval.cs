using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Settings;

/// <summary>
/// The one pair of devices for which the user turned off the feedback check: a microphone that looks
/// like the far end of the device others hear. It says nothing about any other pair.
/// </summary>
public sealed record FeedbackApproval
{
    /// <summary>Gets the ID of the device others hear.</summary>
    public string? OthersDeviceId { get; init; }

    /// <summary>Gets the ID of the microphone.</summary>
    public string? MicrophoneDeviceId { get; init; }

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}
