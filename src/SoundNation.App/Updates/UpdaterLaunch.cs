using SoundNation.Core.Paths;

namespace SoundNation.App.Updates;

/// <summary>
/// What <see cref="UpdaterHook.Run"/> found out about this start.
/// </summary>
/// <param name="Layout">How this copy was deployed.</param>
/// <param name="StartedByUpdater"><see langword="true"/> when the installer started this process right after installing an update.</param>
internal readonly record struct UpdaterLaunch(AppLayout Layout, bool StartedByUpdater)
{
    /// <summary>
    /// Gets a value indicating whether this copy can update itself: only copies in an installer layout can.
    /// </summary>
    public bool CanUpdate => Layout is AppLayout.Installed or AppLayout.SelfUpdatingPortable;
}
