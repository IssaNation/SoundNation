using System.Collections.Immutable;

namespace SoundNation.Core.Mixer;

/// <summary>
/// The mixer at one moment. It never changes; a new one takes its place.
/// </summary>
public sealed record MixerState
{
    /// <summary>Gets a mixer in which nothing was changed and nothing plays.</summary>
    public static readonly MixerState Empty = new();

    /// <summary>Gets the level of each channel, in the order of <see cref="MixerChannel"/>.</summary>
    public ImmutableArray<MixLevel> Channels { get; init; } = [MixLevel.Neutral, MixLevel.Neutral, MixLevel.Neutral, MixLevel.Neutral];

    /// <summary>Gets the balance, -100 (only the game) to 100 (only the chat). At 0 both are as their faders say.</summary>
    public int Balance { get; init; }

    /// <summary>Gets a value indicating whether everything is muted at once.</summary>
    public bool IsAllMuted { get; init; }

    /// <summary>Gets the apps that have sound now, by name.</summary>
    public ImmutableArray<MixerApp> Apps { get; init; } = [];

    /// <summary>Gets what is different in Windows because of SoundNation.</summary>
    public ImmutableArray<MixerChange> Changes { get; init; } = [];

    /// <summary>Gets the programs that play on another device because of SoundNation. They go on doing so when it has ended.</summary>
    public ImmutableArray<MixerDeviceChange> DeviceChanges { get; init; } = [];

    /// <summary>Gets a value indicating whether the device of apps can be chosen. The part of Windows for that is not documented, and may be missing.</summary>
    public bool CanChooseDevice { get; init; }

    /// <summary>
    /// Gets a value indicating whether <see cref="DeviceChanges"/> are on the disk as they are here. If not, a SoundNation that ends now forgets what
    /// the user decided about them last.
    /// </summary>
    public bool AreDeviceNotesSaved { get; init; } = true;

    /// <summary>Gets why the mixer does not work, if it does not.</summary>
    public MixerProblem Problem { get; init; }

    /// <summary>Gets the level of a channel.</summary>
    /// <param name="channel">The channel.</param>
    public MixLevel this[MixerChannel channel] => Channels[(int)channel];
}

/// <summary>
/// A volume in Windows that SoundNation changed and will put back.
/// </summary>
/// <param name="AppName">The app's name.</param>
/// <param name="DeviceName">The device's name.</param>
/// <param name="Before">What Windows had before, and gets back.</param>
/// <param name="Now">What it has now, or <see langword="null"/> if the app has ended. Then it gets it back when the app
/// starts again.</param>
public sealed record MixerChange(string AppName, string DeviceName, MixLevel Before, MixLevel? Now)
{
    /// <summary>Gets the ID of that device, by which the user may have given it another name.</summary>
    public string? DeviceId { get; init; }
}

/// <summary>
/// A program that plays on another device because of SoundNation.
/// </summary>
/// <param name="Program">The program's file.</param>
/// <param name="AppName">The app's name.</param>
/// <param name="Now">What SoundNation chose.</param>
/// <param name="Before">What Windows had before, and gets back if the user wants that.</param>
/// <param name="IsRunning">Whether it has sound now. Otherwise Windows cannot be told anything about it.</param>
/// <param name="IsToPutBack">Whether the user wants the device from before back, which was not possible yet.</param>
public sealed record MixerDeviceChange(string Program, string AppName, MixerDevice Now, MixerDevice Before, bool IsRunning, bool IsToPutBack);

/// <summary>Why the mixer does not work.</summary>
public enum MixerProblem
{
    /// <summary>It works.</summary>
    None,

    /// <summary>Windows does not let SoundNation see or change the volume of apps.</summary>
    NoAccess,

    /// <summary>What SoundNation changes cannot be noted down, so it changes nothing.</summary>
    NoJournal,
}
