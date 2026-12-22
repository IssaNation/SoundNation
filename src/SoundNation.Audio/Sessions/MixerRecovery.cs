using SoundNation.Core.Mixer;

namespace SoundNation.Audio.Sessions;

/// <summary>
/// Puts back what SoundNation changed about apps that run now, without the app: before it is uninstalled.
/// </summary>
/// <remarks>Apps that are not running cannot be reached. Their notes stay in the journal.</remarks>
public static class MixerRecovery
{
    /// <summary>
    /// Puts back what the journal says.
    /// </summary>
    /// <param name="journalPath">The journal's file.</param>
    /// <param name="accepts">Tells which processes may be changed; see <see cref="WindowsSessions.CreateFilter"/>.</param>
    /// <param name="limit">How long it may take in all. What is not done by then is left.</param>
    /// <param name="log">Records an event.</param>
    /// <returns>Whether it came to its end.</returns>
    public static bool Run(string journalPath, Func<uint, string?, bool> accepts, TimeSpan limit, Action<string> log)
    {
        if (!File.Exists(journalPath) && !File.Exists(journalPath + ".bak"))
        {
            // Nothing was ever changed.
            return true;
        }

        var started = Environment.TickCount64;
        using var catalog = new AudioDeviceCatalog();
        using var isThrough = new ManualResetEventSlim();

        // Faders that change nothing: whatever is SoundNation's goes back as soon as it is seen.
        var mixer = new MixerThread(journalPath, sink => new WindowsSessions(sink, catalog, accepts, log), new(), log);
        mixer.Changed += _ => isThrough.Set();
        mixer.Start();
        var isDone = isThrough.Wait(limit);
        var left = limit - TimeSpan.FromMilliseconds(Environment.TickCount64 - started);
        return mixer.Stop(left > TimeSpan.Zero ? left : TimeSpan.Zero) && isDone;
    }
}
