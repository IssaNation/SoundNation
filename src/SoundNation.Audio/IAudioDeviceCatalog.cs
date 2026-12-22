namespace SoundNation.Audio;

/// <summary>
/// Lists the audio endpoints on this PC and reports when that list changes.
/// Listing is read-only: it never opens a stream on a device.
/// </summary>
public interface IAudioDeviceCatalog
{
    /// <summary>
    /// Raised when an endpoint is added, removed, enabled, disabled, renamed or changes its
    /// format, or when a default device changes. It is raised on a Windows audio thread, not the
    /// UI thread, and carries no details: call <see cref="Enumerate"/> again.
    /// </summary>
    event EventHandler? DevicesChanged;

    /// <summary>
    /// Lists the active render and capture endpoints. Returns an empty list, rather than
    /// throwing, when the Windows audio service is not available.
    /// </summary>
    /// <returns>The active endpoints, render endpoints first.</returns>
    IReadOnlyList<AudioDeviceInfo> Enumerate();

    /// <summary>
    /// Does the same, and tells a PC without devices from one whose audio service is not available.
    /// </summary>
    /// <returns>The active endpoints, or <see langword="null"/> if they cannot be listed now. Then <see cref="DevicesChanged"/> may not be
    /// raised until a later call works.</returns>
    IReadOnlyList<AudioDeviceInfo>? TryEnumerate() => Enumerate();
}
