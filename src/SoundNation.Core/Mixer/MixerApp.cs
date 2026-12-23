using System.Collections.Immutable;

namespace SoundNation.Core.Mixer;

/// <summary>
/// A program that has sound now: all its processes on all playback devices together.
/// </summary>
/// <param name="Key">What it is known by: the lower-case file name of the program, or <see cref="SystemSoundsKey"/>.</param>
/// <param name="Name">Its name for the user.</param>
/// <param name="ExecutablePath">Where the program is, for its icon, or <see langword="null"/>.</param>
/// <param name="Channel">The channel it is in.</param>
/// <param name="Mix">Its own level and mute, below those of the channel.</param>
/// <param name="IsLeftAlone">Whether the user wants SoundNation not to change it.</param>
/// <param name="Sessions">What Windows has for it, at least one.</param>
public sealed record MixerApp(
    string Key,
    string Name,
    string? ExecutablePath,
    MixerChannel Channel,
    MixLevel Mix,
    bool IsLeftAlone,
    ImmutableArray<MixerSession> Sessions)
{
    /// <summary>The key of Windows' own sounds.</summary>
    public const string SystemSoundsKey = "#system";

    /// <summary>Gets the device that Windows has for it, or <see langword="null"/> if it cannot have one of its own.</summary>
    public MixerDevice? Device { get; init; }

    /// <summary>Gets what went wrong with the device that was chosen here last.</summary>
    public MixerDeviceProblem DeviceProblem { get; init; }

    /// <summary>Gets a session that went on playing on another device than the one chosen here, because the app does not follow Windows.</summary>
    public MixerSession? StillOn { get; init; }

    /// <summary>Gets a value indicating whether it plays something now, be it silence.</summary>
    public bool IsActive => Sessions.Any(session => session.IsActive);
}

/// <summary>
/// One stream, or group of streams, of an app, as Windows' own volume mixer has it.
/// </summary>
/// <param name="DeviceName">The name of the device it plays on.</param>
/// <param name="Level">The level and the mute that Windows has now.</param>
/// <param name="IsOutside">Whether something else than SoundNation changed it last. SoundNation leaves it like that until
/// the user changes the app or its channel here.</param>
/// <param name="IsActive">Whether it plays now.</param>
public sealed record MixerSession(string DeviceName, MixLevel Level, bool IsOutside, bool IsActive)
{
    /// <summary>Gets the ID of that device, by which the user may have given it another name.</summary>
    public string? DeviceId { get; init; }
}

/// <summary>
/// The device that Windows has for a program.
/// </summary>
/// <param name="Kind">Which one.</param>
/// <param name="Id">The ID of a chosen one. It need not be connected.</param>
/// <param name="Name">The name Windows has for it, if it still knows it.</param>
public sealed record MixerDevice(MixerDeviceKind Kind, string? Id = null, string? Name = null);

/// <summary>Which device a program has.</summary>
public enum MixerDeviceKind
{
    /// <summary>Windows does not say.</summary>
    Unknown,

    /// <summary>Windows' default, whichever that is.</summary>
    Default,

    /// <summary>One that was chosen for it, here or in Windows' settings.</summary>
    Chosen,

    /// <summary>Several, for its programs or for different kinds of sound.</summary>
    Mixed,
}

/// <summary>What went wrong with the choice of a device.</summary>
public enum MixerDeviceProblem
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>The device is not connected any more.</summary>
    NotConnected,

    /// <summary>Others hear what plays on it, so no app is sent there.</summary>
    ForOthers,

    /// <summary>Windows did not take it, or not for all of the app.</summary>
    Refused,

    /// <summary>What the app had before could not be noted down, so nothing was changed.</summary>
    NoJournal,
}
