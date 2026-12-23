using SoundNation.Core.Workers;

namespace SoundNation.App.VoiceChanging;

/// <summary>
/// Runs the engine of the voice changer where it can open no network connection and read nothing but itself.
/// </summary>
/// <remarks>All of it can take seconds, so none of it belongs on the UI thread. Any member can be called from any thread, one at a time.</remarks>
internal interface IEngineCage
{
    /// <summary>
    /// Lets the engine's process read the engine's folder: one permission more on that folder.
    /// </summary>
    /// <param name="engine">The full path of the engine's folder.</param>
    /// <exception cref="EngineException">It did not work.</exception>
    void Open(string engine);

    /// <summary>
    /// Takes back what <see cref="Open"/> did. It is no error if the folder is gone.
    /// </summary>
    /// <param name="engine">The full path of the engine's folder.</param>
    /// <exception cref="EngineException">It did not work.</exception>
    void Close(string engine);

    /// <summary>
    /// Starts the engine's process.
    /// </summary>
    /// <param name="engine">The full path of the engine's folder.</param>
    /// <returns>The process, which knows nothing of a voice yet.</returns>
    /// <exception cref="EngineException">It did not work.</exception>
    IWorkerProcess Start(string engine);

    /// <summary>
    /// Removes what Windows keeps for the process, once none runs any more. It comes back with the next <see cref="Open"/>.
    /// </summary>
    /// <exception cref="EngineException">It did not work.</exception>
    void Delete();
}

/// <summary>
/// Why the engine cannot be used.
/// </summary>
/// <param name="problem">The problem for the user.</param>
/// <param name="message">The same in technical words, without a path of the user's, for the log.</param>
/// <param name="innerException">What happened.</param>
internal sealed class EngineException(VoiceChangingProblem problem, string message, Exception? innerException = null) : Exception(message, innerException)
{
    /// <summary>Gets the problem for the user.</summary>
    public VoiceChangingProblem Problem => problem;
}
