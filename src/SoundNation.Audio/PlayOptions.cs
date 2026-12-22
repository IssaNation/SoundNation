namespace SoundNation.Audio;

/// <summary>
/// How <see cref="IAudioEngine.PlaySound"/> plays a sound.
/// </summary>
public sealed record PlayOptions
{
    /// <summary>The defaults: as recorded, once, to both outputs.</summary>
    public static PlayOptions Default { get; } = new();

    /// <summary>Gets the sound's linear gain, from 0 to 16: its own volume times its loudness correction.</summary>
    public float Gain { get; init; } = 1f;

    /// <summary>Gets how much of the sound you hear, from 0 to 16; at 0 it does not play there at all.</summary>
    public float MeSend { get; init; } = 1f;

    /// <summary>Gets how much of the sound others hear, from 0 to 16; at 0 it does not play there at all, as for a preview.</summary>
    public float OthersSend { get; init; } = 1f;

    /// <summary>Gets a value indicating whether the sound repeats until it is stopped.</summary>
    public bool Loop { get; init; }

    /// <summary>
    /// Gets a value indicating whether the level and sends of the sounds, as they are when it starts, can only make it
    /// quieter and not louder. For test tones, whose loudness nobody expects to be turned up.
    /// </summary>
    public bool WithoutBoost { get; init; }

    /// <summary>Gets a number of the caller's own, such as the sound's place in the library. Events and voice lists carry it back.</summary>
    public long Tag { get; init; }

    internal void Validate()
    {
        AudioEngine.ValidateGain(Gain);
        AudioEngine.ValidateGain(MeSend);
        AudioEngine.ValidateGain(OthersSend);
    }
}
