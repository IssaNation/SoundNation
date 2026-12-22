namespace SoundNation.Audio;

/// <summary>
/// Marks on a voice block.
/// </summary>
[Flags]
public enum VoiceBlockMarks
{
    /// <summary>No marks.</summary>
    None = 0,

    /// <summary>
    /// On a block from the engine: a new session starts here, so clear all audio history before processing
    /// it. On a block to the engine: the history was cleared here. The engine plays nothing of a session
    /// before it has seen this mark come back.
    /// </summary>
    SessionStart = 1,

    /// <summary>Blocks before this one were lost because the transport did not read them in time.</summary>
    InputGap = 2,
}
