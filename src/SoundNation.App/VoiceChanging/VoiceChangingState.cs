namespace SoundNation.App.VoiceChanging;

/// <summary>
/// What the voice changer is doing.
/// </summary>
internal enum VoiceChangingState
{
    /// <summary>No engine is chosen.</summary>
    NoEngine,

    /// <summary>The engine that was chosen is made ready, which takes some seconds and happens once.</summary>
    PreparingEngine,

    /// <summary>There is an engine, but no voice is chosen.</summary>
    NoVoice,

    /// <summary>Everything is there, and the user speaks with their real voice.</summary>
    Off,

    /// <summary>The engine is starting, which takes some seconds. The user is silent.</summary>
    Starting,

    /// <summary>The engine is loading the voice, which takes a moment. The user is silent.</summary>
    Loading,

    /// <summary>The user speaks with the changed voice.</summary>
    Ready,

    /// <summary>It does not work; see <see cref="IVoiceChanging.Problem"/>. If it is on, the user is silent.</summary>
    Failed,
}

/// <summary>
/// Why the voice changer does not work.
/// </summary>
internal enum VoiceChangingProblem
{
    /// <summary>It does.</summary>
    None,

    /// <summary>The engine's folder is gone or lacks something.</summary>
    EngineMissing,

    /// <summary>Windows did not let the engine's folder be opened to the engine, or does not allow a process that is kept apart.</summary>
    EngineNotAllowed,

    /// <summary>The engine did not start, or ended.</summary>
    Engine,

    /// <summary>There is no graphics card that the engine can use.</summary>
    GraphicsCard,

    /// <summary>The PC or its graphics card has too little free memory.</summary>
    Memory,

    /// <summary>The engine did not answer any more.</summary>
    NoAnswer,

    /// <summary>The files of the voice are gone or cannot be read.</summary>
    VoiceMissing,

    /// <summary>The voice is not one that the engine can use.</summary>
    Voice,

    /// <summary>The voice's index is not one that the engine can use, or belongs to another kind of voice.</summary>
    Index,
}

/// <summary>
/// What has happened to the user's voice, for those who cannot look at the window.
/// </summary>
internal enum VoiceCue
{
    /// <summary>The changed voice is heard from now on.</summary>
    Changed,

    /// <summary>The real voice is heard from now on.</summary>
    Real,

    /// <summary>Nothing is heard any more, because the voice changer does not work.</summary>
    Lost,
}
