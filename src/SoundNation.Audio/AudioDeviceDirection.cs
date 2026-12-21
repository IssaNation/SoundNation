namespace SoundNation.Audio;

/// <summary>
/// Whether an audio endpoint plays sound or records it.
/// </summary>
public enum AudioDeviceDirection
{
    /// <summary>
    /// A playback endpoint: speakers, headphones, or the input side of a virtual cable.
    /// </summary>
    Render,

    /// <summary>
    /// A recording endpoint: a microphone, a line input, or the output side of a virtual cable.
    /// </summary>
    Capture,
}
