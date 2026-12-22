using SoundNation.Core.Localization;
using SoundNation.Core.Updates;

namespace SoundNation.App.Updates;

/// <summary>
/// What the app says about updates, the same on the Settings page, in the setup and in the status strip.
/// </summary>
internal static class UpdateText
{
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
            return Texts.Updates_Available.With(update.Version);
        }

        // Going back happens for one of two reasons, and without the reason it looks like a mistake.
        return UpdateSettings.ChannelOf(currentVersion) == UpdateChannel.Beta && UpdateSettings.ChannelOf(update.Version) == UpdateChannel.Stable
            ? Texts.Updates_NewestStable.With(update.Version, currentVersion)
            : Texts.Updates_Withdrawn.With(currentVersion, update.Version);
    }

    /// <summary>
    /// Says that a downloaded release waits to be installed.
    /// </summary>
    /// <param name="update">The release.</param>
    public static string Ready(AvailableUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        return update.IsDowngrade
            ? Texts.Updates_ReadyDowngrade.With(update.Version)
            : Texts.Updates_Ready.With(update.Version);
    }

    /// <summary>
    /// Says that a release could not be downloaded.
    /// </summary>
    /// <param name="update">The release.</param>
    public static string DownloadFailed(AvailableUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        return Texts.Updates_DownloadFailed.With(update.Version);
    }
}
