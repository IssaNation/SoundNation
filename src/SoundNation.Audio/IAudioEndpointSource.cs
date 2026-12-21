namespace SoundNation.Audio;

/// <summary>
/// The operating-system side of <see cref="AudioDeviceCatalog"/>, separated so the catalog's
/// error handling can be tested without audio hardware.
/// </summary>
internal interface IAudioEndpointSource : IDisposable
{
    /// <summary>
    /// Lists the active endpoints. Throws when the Windows audio service cannot be reached.
    /// </summary>
    IReadOnlyList<AudioDeviceInfo> GetActiveEndpoints();

    /// <summary>
    /// Starts calling <paramref name="onChanged"/>, on a Windows audio thread, whenever the
    /// endpoint list may have changed. Called at most once.
    /// </summary>
    void StartWatching(Action onChanged);
}
