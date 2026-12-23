namespace SoundNation.App.VoiceChanging;

/// <summary>
/// What several places ask about the state of the voice changer.
/// </summary>
internal static class VoiceChangingStates
{
    /// <summary>
    /// Tells whether it gives no voice until the user does something. If it is on, they are silent for as long.
    /// </summary>
    public static bool NeedsUser(this VoiceChangingState state) =>
        state is VoiceChangingState.NoEngine or VoiceChangingState.NoVoice or VoiceChangingState.Failed;
}
