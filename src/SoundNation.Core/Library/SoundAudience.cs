using System.Text.Json.Serialization;
using SoundNation.Core.Settings;

namespace SoundNation.Core.Library;

/// <summary>
/// Who hears a sound.
/// </summary>
[JsonConverter(typeof(SoundAudienceConverter))]
public enum SoundAudience
{
    /// <summary>The user and others.</summary>
    Everyone,

    /// <summary>Only the user.</summary>
    Me,

    /// <summary>Only others.</summary>
    Others,
}

/// <summary>
/// Reads a name this build does not know as only the user: others must not hear a sound by mistake.
/// </summary>
internal sealed class SoundAudienceConverter() : LenientEnumConverter<SoundAudience>(SoundAudience.Me);
