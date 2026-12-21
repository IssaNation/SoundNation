namespace SoundNation.Audio.Mixing;

/// <summary>
/// What an <see cref="EngineCommand"/> asks an output to do.
/// </summary>
internal enum EngineCommandKind
{
    /// <summary>Start a voice.</summary>
    Play,

    /// <summary>Fade out one voice.</summary>
    Stop,

    /// <summary>Fade out every voice.</summary>
    StopAll,
}
