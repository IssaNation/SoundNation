namespace SoundNation.Audio;

/// <summary>
/// The three devices the engine uses. Each opens, closes and recovers on its own.
/// </summary>
public enum EndpointRole
{
    /// <summary>The playback device for what you hear, normally your headphones.</summary>
    Me,

    /// <summary>The playback device for what others hear, normally the input side of a virtual cable.</summary>
    Others,

    /// <summary>The recording device passed to the voice bus.</summary>
    Microphone,
}
