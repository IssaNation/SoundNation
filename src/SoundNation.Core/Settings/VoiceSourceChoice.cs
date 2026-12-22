using System.Text.Json.Serialization;

namespace SoundNation.Core.Settings;

/// <summary>
/// Where the user's voice comes from.
/// </summary>
/// <remarks>
/// Stored by name. A name this build does not know reads as <see cref="None"/>, so an unknown source is
/// silent instead of sending the raw microphone.
/// </remarks>
[JsonConverter(typeof(LenientEnumConverter<VoiceSourceChoice>))]
public enum VoiceSourceChoice
{
    /// <summary>No voice is sent.</summary>
    None,

    /// <summary>The microphone as it is.</summary>
    Microphone,

    /// <summary>The microphone changed by another process, the voice changer of Stage 2.</summary>
    External,
}
