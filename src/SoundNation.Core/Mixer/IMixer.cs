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

    /// <summary>
    /// Saves the faders that were moved, if they are not saved yet. Happens by itself a moment after they rest.
    /// </summary>
    void SaveSliders();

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
    /// Chooses the playback device of an app, as Windows' own volume mixer does. It stays when SoundNation has ended.
    /// </summary>
    /// <param name="key">The app's key.</param>
    /// <param name="deviceId">The device's ID, or <see langword="null"/> for Windows' default.</param>
    void SetDevice(string key, string? deviceId);

    /// <summary>Looks again which device Windows has for apps. Nobody tells when that is changed elsewhere.</summary>
    /// <param name="key">The app's key, or <see langword="null"/> for all apps.</param>
    /// <returns>A task that completes when <see cref="State"/> has it.</returns>
    Task LookAtDeviceAsync(string? key);

    /// <summary>Lets a program keep the device that was chosen here, and forgets what it had before.</summary>
    /// <param name="program">See <see cref="MixerDeviceChange.Program"/>.</param>
    /// <returns>Whether that is on the disk. If not, everything stays as it was, also a device that was to be put back.</returns>
    Task<bool> KeepDeviceAsync(string program);

    /// <summary>
    /// Puts back everything in Windows that SoundNation changed, and all faders, mutes and the balance to where they
    /// change nothing. Apps stay in their channels. The device of a program that has no sound now follows when it has.
    /// </summary>
    /// <returns>Whether all of it could be put back. What could not is still in <see cref="MixerState.Changes"/> and
    /// <see cref="MixerState.DeviceChanges"/>.</returns>
    Task<bool> RestoreAsync();

    /// <summary>
    /// Asks for the meters, about 15 times a second. Only while something shows them: reading them costs time.
    /// </summary>
    /// <param name="receive">Called on the UI thread.</param>
    /// <returns>Dispose it when they are no longer shown.</returns>
    IDisposable WatchMeters(Action<MixerMeters> receive);
}
