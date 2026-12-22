namespace SoundNation.Audio;

/// <summary>
/// What an <see cref="IExternalVoiceTransport"/> says about itself.
/// </summary>
public enum ExternalSourceHealth
{
    /// <summary>Connecting or loading.</summary>
    Starting,

    /// <summary>Ready to process audio.</summary>
    Ready,

    /// <summary>It cannot work.</summary>
    Failed,
}
