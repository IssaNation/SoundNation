using System.Text.Json.Serialization;
using SoundNation.Core.Settings;

namespace SoundNation.Core.Library;

/// <summary>
/// Who hears a sound.
/// </summary>
[JsonConverter(typeof(LenientEnumConverter<SoundAudience>))]
public enum SoundAudience
{
    /// <summary>The user and others.</summary>
    Everyone,

    /// <summary>Only the user.</summary>
    Me,

    /// <summary>Only others.</summary>
    Others,
}
