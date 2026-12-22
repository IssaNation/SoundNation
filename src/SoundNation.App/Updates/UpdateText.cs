using SoundNation.Core.Updates;

namespace SoundNation.App.Updates;

/// <summary>
/// What the app says about updates, the same on the Settings page, in the setup and in the status strip.
/// </summary>
internal static class UpdateText
{
    /// <summary>The question that must be answered before anything is checked.</summary>
    public const string Question = "May SoundNation look for updates? It is the only time it uses the internet.";

    /// <summary>
    /// Says that a release can be downloaded.
    /// </summary>
    /// <param name="update">The release.</param>
    /// <param name="currentVersion">The running version.</param>
    public static string Available(AvailableUpdate update, string currentVersion)
    {
        ArgumentNullException.ThrowIfNull(update);

        if (!update.IsDowngrade)
        {
            return $"Version {update.Version} is available.";
        }

        // Going back happens for one of two reasons, and without the reason it looks like a mistake.
        return UpdateSettings.ChannelOf(currentVersion) == UpdateChannel.Beta && UpdateSettings.ChannelOf(update.Version) == UpdateChannel.Stable
            ? $"Version {update.Version} is the newest stable version. You have a later beta version, {currentVersion}."
            : $"Version {currentVersion}, which you have, is no longer offered. You can go back to version {update.Version}.";
    }

    /// <summary>
    /// Says that a downloaded release waits to be installed.
    /// </summary>
    /// <param name="update">The release.</param>
    public static string Ready(AvailableUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        return update.IsDowngrade
            ? $"SoundNation goes back to version {update.Version} when you quit."
            : $"Version {update.Version} is installed when you quit.";
    }

    /// <summary>
    /// Says that a release could not be downloaded.
    /// </summary>
    /// <param name="update">The release.</param>
    public static string DownloadFailed(AvailableUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        return $"Version {update.Version} could not be downloaded.";
    }
}
