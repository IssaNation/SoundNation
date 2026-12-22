namespace SoundNation.Core.Mixer;

/// <summary>
/// Finds the sessions of other programs, and reports to an <see cref="ISessionSink"/>. It is made, used and disposed on the mixer's thread.
/// </summary>
public interface ISessionSource : IDisposable
{
    /// <summary>Gets what chooses the device of programs, or <see langword="null"/> if this Windows does not have it.</summary>
    IAppDevices? Devices { get; }

    /// <summary>
    /// Reports the sessions there are, and from then on what happens to them.
    /// </summary>
    void Start();
}

/// <summary>
/// Takes what an <see cref="ISessionSource"/> reports.
/// </summary>
public interface ISessionSink
{
    /// <summary>Runs something on the mixer's thread, soon. For any thread; the rest is for the mixer's thread only.</summary>
    /// <param name="action">What to run.</param>
    /// <returns>Whether it will be run. After the end nothing is.</returns>
    bool TryPost(Action action);

    /// <summary>A session is there, or one that had ended goes on.</summary>
    /// <param name="session">The session. The sink releases it.</param>
    void Appeared(IAppSession session);

    /// <summary>Something else than SoundNation set its volume or mute.</summary>
    /// <param name="session">The session.</param>
    /// <param name="reported">What was reported. It is not always the change itself: when several come at once, it can be a later value.</param>
    void Touched(IAppSession session, (float Volume, bool IsMuted) reported);

    /// <summary>It began or stopped to play.</summary>
    /// <param name="session">The session.</param>
    void ActivityChanged(IAppSession session);

    /// <summary>Its program or its device is gone.</summary>
    /// <param name="session">The session. It is still used until it is released.</param>
    void Ended(IAppSession session);

    /// <summary>Tells whether Windows lets the sessions be seen, each time after the devices were looked at.</summary>
    /// <param name="hasAccess">Whether it does.</param>
    void SetAccess(bool hasAccess);
}
