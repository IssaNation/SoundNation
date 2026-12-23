namespace SoundNation.Audio.VoiceChanging;

/// <summary>
/// What a <see cref="VoiceChanger"/> is doing.
/// </summary>
/// <param name="State">What it is doing.</param>
/// <param name="Problem">Why it failed.</param>
/// <param name="Detail">The same in technical words, for the log.</param>
public sealed record VoiceChangerStatus(VoiceChangerState State, VoiceChangerProblem Problem = VoiceChangerProblem.None, string? Detail = null);

/// <summary>What a <see cref="VoiceChanger"/> is doing.</summary>
public enum VoiceChangerState
{
    /// <summary>Nothing. No process runs.</summary>
    Off,

    /// <summary>The engine is starting, which takes some seconds.</summary>
    Starting,

    /// <summary>The engine is loading the voice, which takes a moment.</summary>
    Loading,

    /// <summary>It changes the voice.</summary>
    Ready,

    /// <summary>It cannot go on. <see cref="VoiceChanger.Use"/> tries again.</summary>
    Failed,
}

/// <summary>Why a <see cref="VoiceChanger"/> failed.</summary>
public enum VoiceChangerProblem
{
    /// <summary>It did not.</summary>
    None,

    /// <summary>The engine did not start, or ended. That is every reason that has none of its own here.</summary>
    Engine,

    /// <summary>There is no graphics card that the engine can use.</summary>
    GraphicsCard,

    /// <summary>The PC or its graphics card has too little free memory.</summary>
    Memory,

    /// <summary>It did not answer any more.</summary>
    NoAnswer,

    /// <summary>A file of the voice could not be opened.</summary>
    FileUnreadable,

    /// <summary>The voice's file is not one that the engine can use.</summary>
    Voice,

    /// <summary>The index is not one that the engine can use, or belongs to another kind of voice.</summary>
    Index,
}
