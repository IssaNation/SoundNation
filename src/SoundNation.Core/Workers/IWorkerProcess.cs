using Microsoft.Win32.SafeHandles;

namespace SoundNation.Core.Workers;

/// <summary>
/// A process that works for this one behind fences, and that this one talks to through two pipes.
/// </summary>
/// <remarks>All members can be called from any thread.</remarks>
public interface IWorkerProcess : IDisposable
{
    /// <summary>Gets the pipe to the process.</summary>
    Stream Requests { get; }

    /// <summary>Gets the pipe from the process. It ends when the process does.</summary>
    Stream Answers { get; }

    /// <summary>
    /// Gives the process a file to read. It can read this file, and learns neither its name nor its folder.
    /// </summary>
    /// <param name="file">The file, open for reading.</param>
    /// <returns>The file's handle in the process, which has to close it.</returns>
    /// <exception cref="IOException">The file could not be opened once more.</exception>
    /// <exception cref="System.ComponentModel.Win32Exception">The process has ended.</exception>
    long Share(SafeFileHandle file);

    /// <summary>
    /// Ends the process, whatever it does. It does not wait, does not fail and can be called at any time.
    /// </summary>
    void Kill();

    /// <summary>
    /// Waits until the process has ended by itself.
    /// </summary>
    /// <param name="limit">How long to wait.</param>
    /// <returns>Its exit code, or <see langword="null"/> if it still runs.</returns>
    int? WaitForExit(TimeSpan limit);
}
