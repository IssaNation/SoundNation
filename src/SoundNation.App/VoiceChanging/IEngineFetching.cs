using SoundNation.Core.VoiceChanging.Fetching;
using SoundNation.Platform.Windows.Graphics;

namespace SoundNation.App.VoiceChanging;

/// <summary>
/// Gets the engine of the voice changer from the internet, and deletes it again.
/// </summary>
/// <remarks>On the UI thread only. It never begins or goes on by itself: only the user starts a download.</remarks>
internal interface IEngineFetching
{
    /// <summary>Raised after anything here has changed, and some times a second while it is <see cref="FetchState.Running"/>.</summary>
    event EventHandler? Changed;

    /// <summary>Gets what it is doing.</summary>
    FetchState State { get; }

    /// <summary>
    /// Gets why it <see cref="FetchState.Failed"/>. <see cref="FetchProblem.None"/> then says that the engine is complete, but Windows did not
    /// let it be used.
    /// </summary>
    FetchProblem Problem { get; }

    /// <summary>Gets how far it is, also while it is not running.</summary>
    InstallProgress Progress { get; }

    /// <summary>Gets how long the download takes from here, or <see langword="null"/> if that cannot be said.</summary>
    TimeSpan? TimeLeft { get; }

    /// <summary>Gets a value indicating whether the engine in use is one that was fetched here, so that it is deleted when it is removed.</summary>
    bool IsOwn { get; }

    /// <summary>
    /// Finds out whether the engine can be fetched, before the user is asked. It changes nothing.
    /// </summary>
    /// <param name="folder">The folder that the user chose for it, or <see langword="null"/> for the place that it has or usually gets.</param>
    Task<EngineOffer> LookAsync(string? folder);

    /// <summary>
    /// Begins to fetch the engine. When it is complete, the voice changer uses it.
    /// </summary>
    /// <param name="home">The place, as <see cref="LookAsync"/> gave it.</param>
    void Start(string home);

    /// <summary>
    /// Goes on with what was begun.
    /// </summary>
    void Continue();

    /// <summary>
    /// Stops for now. What is there stays.
    /// </summary>
    void Pause();

    /// <summary>
    /// Deletes what was fetched, whether it is complete or not. If the voice changer used it and was on, it is off then and the microphone is
    /// muted.
    /// </summary>
    /// <returns>Whether all of it is gone.</returns>
    Task<bool> DeleteAsync();
}

/// <summary>
/// What is being done to fetch the engine.
/// </summary>
internal enum FetchState
{
    /// <summary>Nothing, and nothing is left of an earlier time.</summary>
    None,

    /// <summary>It is being fetched.</summary>
    Running,

    /// <summary>It was begun, and waits for the user.</summary>
    Paused,

    /// <summary>It did not work. Trying again goes on from there.</summary>
    Failed,

    /// <summary>It is being deleted.</summary>
    Deleting,
}

/// <summary>
/// Whether the engine can be fetched.
/// </summary>
/// <param name="Place">Where it would go.</param>
/// <param name="Card">Whether this PC has a graphics card for it.</param>
internal sealed record EngineOffer(EnginePlace Place, NvidiaCheck Card);
