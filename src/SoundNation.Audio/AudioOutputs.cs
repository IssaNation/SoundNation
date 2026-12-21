namespace SoundNation.Audio;

/// <summary>
/// The engine's two outputs. A sound can play to either or both, and every engine channel has a
/// send to each.
/// </summary>
[Flags]
public enum AudioOutputs
{
    /// <summary>
    /// Neither output.
    /// </summary>
    None = 0,

    /// <summary>
    /// What you hear: the monitor output, normally your headphones.
    /// </summary>
    Me = 1,

    /// <summary>
    /// What others hear: normally the input side of a virtual cable that Discord or a game uses
    /// as its microphone.
    /// </summary>
    Others = 2,

    /// <summary>
    /// Both outputs.
    /// </summary>
    Both = Me | Others,
}
