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
