namespace SoundNation.App.Setup;

/// <summary>
/// The steps of the setup, in their order.
/// </summary>
internal enum SetupStep
{
    /// <summary>The device the user hears.</summary>
    Me,

    /// <summary>Whether people should hear the user, and the microphone.</summary>
    Microphone,

    /// <summary>The device others hear, or nobody.</summary>
    Others,

    /// <summary>The proof that it works, and what to choose in Discord or a game.</summary>
    Finish,
}
