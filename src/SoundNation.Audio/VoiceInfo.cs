namespace SoundNation.Audio;

/// <summary>
/// One playing sound, for a now-playing display.
/// </summary>
/// <param name="Voice">The voice.</param>
/// <param name="Tag">The caller's own number from <see cref="PlayOptions.Tag"/>.</param>
/// <param name="State">What it is doing.</param>
/// <param name="PlayingOn">The outputs it is still on.</param>
/// <param name="Position">How far into the part that plays (<see cref="PlayOptions.Trim"/>) it is; for a repeating sound, into the current round.</param>
/// <param name="Duration">The length of the part that plays.</param>
public readonly record struct VoiceInfo(
    VoiceId Voice,
    long Tag,
    VoicePlayState State,
    AudioOutputs PlayingOn,
    TimeSpan Position,
    TimeSpan Duration);
