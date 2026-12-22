namespace SoundNation.Core.Mixer;

/// <summary>
/// The volume of other apps, in channels. It works through Windows' own volume for each app, so the apps go on playing
/// straight to their devices.
/// </summary>
/// <remarks>
/// <para>Commands are called on the UI thread and never wait for Windows. <see cref="State"/> has what the user wants at
/// once, so that quick steps add up; what Windows has follows in <see cref="MixerApp.Sessions"/> a moment later.</para>
/// <para>Commands for an app that is not known do nothing. Levels outside their range are moved into it.</para>
/// </remarks>
public interface IMixer
{
    /// <summary>Raised on the UI thread, with <see cref="State"/> already new.</summary>
    event EventHandler? Changed;

    /// <summary>Gets the state now.</summary>
    MixerState State { get; }

    /// <summary>Sets the fader and the mute of a channel.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="mix">Its level.</param>
    void SetChannel(MixerChannel channel, MixLevel mix);

    /// <summary>Sets the balance between game and chat.</summary>
    /// <param name="balance">-100 (only the game) to 100 (only the chat).</param>
    void SetBalance(int balance);

    /// <summary>
    /// Mutes everything, or ends that. It mutes the apps, SoundNation's sounds and the microphone. Afterwards the apps and
    /// sounds are as before, but the microphone stays muted until the user unmutes it.
    /// </summary>
    /// <param name="isMuted">Whether to mute.</param>
    void SetAllMuted(bool isMuted);

    /// <summary>Sets an app's own level and mute.</summary>
    /// <param name="key">The app's key.</param>
    /// <param name="mix">Its level.</param>
    void SetApp(string key, MixLevel mix);

    /// <summary>Puts an app into another channel, also for later.</summary>
    /// <param name="key">The app's key.</param>
    /// <param name="channel">The channel.</param>
    void Move(string key, MixerChannel channel);

    /// <summary>Puts back what SoundNation changed about an app and changes nothing more, or ends that.</summary>
    /// <param name="key">The app's key.</param>
    /// <param name="isLeftAlone">Whether to leave it alone.</param>
    void SetLeftAlone(string key, bool isLeftAlone);

    /// <summary>
    /// Puts back everything in Windows that SoundNation changed, and all faders, mutes and the balance to where they
    /// change nothing. Apps stay in their channels.
    /// </summary>
    /// <returns>Whether all of it could be put back. What could not is still in <see cref="MixerState.Changes"/>.</returns>
    Task<bool> RestoreAsync();

    /// <summary>
    /// Asks for the meters, about 15 times a second. Only while something shows them: reading them costs time.
    /// </summary>
    /// <param name="receive">Called on the UI thread.</param>
    /// <returns>Dispose it when they are no longer shown.</returns>
    IDisposable WatchMeters(Action<MixerMeters> receive);
}
