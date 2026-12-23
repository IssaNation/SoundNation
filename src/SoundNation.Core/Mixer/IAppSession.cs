namespace SoundNation.Core.Mixer;

/// <summary>
/// One stream, or group of streams, of another program on one device, with a volume and a mute of its own in Windows.
/// </summary>
/// <remarks>It belongs to the mixer's thread, and is used nowhere else.</remarks>
public interface IAppSession
{
    /// <summary>
    /// Gets what Windows remembers its volume by: the device, the program's path and the session's own ID. Two running
    /// processes of one program can have the same.
    /// </summary>
    string Id { get; }

    /// <summary>Gets what tells it from all other sessions, as long as it goes on.</summary>
    string InstanceId { get; }

    /// <summary>Gets the key of its app; see <see cref="MixerApp.Key"/>.</summary>
    string Key { get; }

    /// <summary>Gets the name of its app.</summary>
    string Name { get; }

    /// <summary>Gets where its program is, or <see langword="null"/> if Windows does not say or there is none.</summary>
    string? ProgramPath { get; }

    /// <summary>Gets the file of its own process, by which Windows remembers a device for it. An app can consist of several programs.</summary>
    string? ProgramFile { get; }

    /// <summary>Gets the ID of its process, or <see langword="null"/> if there is none or not a single one.</summary>
    uint? ProcessId { get; }

    /// <summary>Gets the ID of the device it plays on.</summary>
    string DeviceId { get; }

    /// <summary>Gets the name of that device.</summary>
    string DeviceName { get; }

    /// <summary>Gets a value indicating whether what is played on that device ends up in a microphone.</summary>
    bool FeedsMicrophone { get; }

    /// <summary>Gets a value indicating whether it plays now.</summary>
    bool IsActive { get; }

    /// <summary>Reads the volume, 0 to 1, and the mute that Windows has.</summary>
    /// <returns>Both, or <see langword="null"/> if the session or its device is gone.</returns>
    (float Volume, bool IsMuted)? Read();

    /// <summary>Sets the volume.</summary>
    /// <param name="volume">0 to 1.</param>
    /// <returns>Whether Windows took it.</returns>
    bool SetVolume(float volume);

    /// <summary>Sets the mute.</summary>
    /// <param name="isMuted">Whether to mute.</param>
    /// <returns>Whether Windows took it.</returns>
    bool SetMuted(bool isMuted);

    /// <summary>Reads how loud it is now, before its volume and mute. 1 is full scale.</summary>
    float ReadPeak();

    /// <summary>Lets go of it. It is not used afterwards.</summary>
    void Release();
}
