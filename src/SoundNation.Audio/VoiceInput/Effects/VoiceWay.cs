namespace SoundNation.Audio.VoiceInput.Effects;

/// <summary>
/// How the voice passes the effects. It is chosen when a voice session starts and stays for that session.
/// </summary>
internal enum VoiceWay
{
    /// <summary>Bit for bit as it was recorded, in stereo and without delay.</summary>
    Untouched,

    /// <summary>Through all effects but noise suppression, without delay.</summary>
    Direct,

    /// <summary>Through all effects, in frames that come out <see cref="INoiseSuppressor.DelayFrames"/> frames later.</summary>
    Suppressed,
}
