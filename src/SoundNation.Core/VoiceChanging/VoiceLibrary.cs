using System.Collections.Immutable;

namespace SoundNation.Core.VoiceChanging;

/// <summary>
/// The voices of the voice changer: a folder for each, with the model, an optional index and a small file about it. They are in no
/// sound pack and in no backup.
/// </summary>
public sealed class VoiceLibrary
{
    /// <param name="folder">The folder of voices. It need not exist.</param>
    /// <param name="log">Records an event. It never gets a name or a path of the user's.</param>
    public VoiceLibrary(string folder, Action<string> log)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(log);
    }

    /// <summary>
    /// Reads which voices there are. A folder that is damaged or half copied is left out.
    /// </summary>
    /// <returns>The voices by name.</returns>
    public ImmutableArray<StoredVoice> Load() => throw new NotImplementedException();

    /// <summary>
    /// Copies a voice into the folder of voices.
    /// </summary>
    /// <param name="voice">The voice.</param>
    /// <param name="progress">Gets how much of it is copied, from 0 to 1.</param>
    /// <param name="cancellation">Ends it. Then nothing of the voice stays.</param>
    /// <returns>The voice as it is stored.</returns>
    /// <exception cref="IOException">It could not be copied. Nothing of it stays.</exception>
    /// <exception cref="UnauthorizedAccessException">It could not be copied. Nothing of it stays.</exception>
    public Task<StoredVoice> AddAsync(NewVoice voice, IProgress<double>? progress, CancellationToken cancellation) => throw new NotImplementedException();

    /// <summary>
    /// Gives a voice another name.
    /// </summary>
    /// <param name="id">Its ID.</param>
    /// <param name="name">The name.</param>
    /// <exception cref="IOException">It could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">It could not be written.</exception>
    public void Rename(string id, string name) => throw new NotImplementedException();

    /// <summary>
    /// Deletes a voice with its files.
    /// </summary>
    /// <param name="id">Its ID.</param>
    /// <exception cref="IOException">It could not be deleted, for example because it is in use. It may be gone from the list all the same.</exception>
    /// <exception cref="UnauthorizedAccessException">It could not be deleted.</exception>
    public void Remove(string id) => throw new NotImplementedException();
}
