using SoundNation.Core.Mixer;

namespace SoundNation.Audio.Sessions;

/// <summary>
/// Puts back what SoundNation changed about the volume and the device of apps that run now, without the app: before it is uninstalled.
/// </summary>
/// <remarks>Apps that are not running cannot be reached. What is noted about them stays noted.</remarks>
public static class MixerRecovery
{
    /// <summary>
    /// Puts back what the notes say.
    /// </summary>
    /// <param name="journalPath">The journal's file.</param>
    /// <param name="devicesPath">The file with what was changed about devices.</param>
    /// <param name="accepts">Tells which processes may be changed; see <see cref="WindowsSessions.CreateFilter"/>.</param>
    /// <param name="limit">How long it may take in all. What is not done by then is left.</param>
    /// <param name="log">Records an event.</param>
    /// <returns>Whether it came to its end.</returns>
    public static bool Run(string journalPath, string devicesPath, Func<uint, string?, bool> accepts, TimeSpan limit, Action<string> log)
    {
        // On a thread of its own, with all that belongs to it: the disk and Windows can take their time at every step, also when something is
        // let go of.
        var isDone = false;
        var thread = new Thread(() =>
        {
            try
            {
                isDone = RunHere(journalPath, devicesPath, accepts, limit, log);
            }
            catch (Exception exception)
            {
                // It must not end the process, which has more to do.
                log($"The recovery had an error: {exception.GetType().Name} 0x{exception.HResult:X8}.");
            }
        })
        { IsBackground = true, Name = "Mixer recovery" };
        thread.Start();
        return thread.Join(limit) && isDone;
    }

    private static bool RunHere(string journalPath, string devicesPath, Func<uint, string?, bool> accepts, TimeSpan limit, Action<string> log)
    {
        if (!new[] { journalPath, devicesPath }.Any(path => File.Exists(path) || File.Exists(path + ".bak")))
        {
            // Nothing was ever changed.
            return true;
        }

        using var catalog = new AudioDeviceCatalog();
        using var isThrough = new ManualResetEventSlim();

        // Faders that change nothing: whatever is SoundNation's goes back as soon as it is seen.
        var mixer = new MixerThread(journalPath, devicesPath, sink => new WindowsSessions(sink, catalog, accepts, log), new(), log);
        mixer.Changed += snapshot =>
        {
            if (!snapshot.IsWaiting)
            {
                isThrough.Set();
            }
        };
        mixer.Start();

        // A device is only put back when that is asked for. Nothing is noted for later: there is no later.
        var restored = mixer.RestoreAsync(new(), isLater: false);
        var isDone = restored.Wait(limit) && isThrough.Wait(limit);
        return mixer.Stop(Timeout.InfiniteTimeSpan) && isDone;
    }
}
