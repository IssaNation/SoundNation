using System.Text.Json.Serialization.Metadata;
using SoundNation.Core.Storage;

namespace SoundNation.Core.Mixer;

/// <summary>
/// Notes about what SoundNation changes in Windows, with a file that is written before the change. Everything here is on the mixer's thread.
/// </summary>
/// <param name="file">Where they are kept.</param>
internal abstract class Journal<TDocument>(IJournalFile<TDocument> file) : IDisposable
{
    /// <summary>Gets a value indicating whether the file was read. Before that nothing may be changed in Windows.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Gets or sets a value indicating whether the file does not hold all of this.</summary>
    public bool IsDirty { get; protected set; }

    /// <summary>
    /// Reads the file.
    /// </summary>
    /// <returns>Whether that worked. A damaged file is set aside and counts as empty.</returns>
    public bool TryLoad()
    {
        try
        {
            IsDirty = !Take(file.Load(), file.IsPreviousCopy);
            IsLoaded = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }

        return IsLoaded;
    }

    /// <summary>
    /// Brings the file up to date.
    /// </summary>
    /// <returns>Whether the file holds all of this now.</returns>
    public bool TrySave()
    {
        if (!IsDirty)
        {
            return true;
        }

        try
        {
            file.Save(Create());
            IsDirty = false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }

        return !IsDirty;
    }

    /// <inheritdoc/>
    public void Dispose() => file.Dispose();

    /// <summary>Takes over what the file has.</summary>
    /// <param name="document">What it has.</param>
    /// <param name="isPreviousCopy">See <see cref="IJournalFile{TDocument}.IsPreviousCopy"/>.</param>
    /// <returns>Whether the file can stay as it is.</returns>
    protected abstract bool Take(TDocument document, bool isPreviousCopy);

    /// <summary>Makes what the file is to have.</summary>
    protected abstract TDocument Create();
}

/// <summary>
/// Reads and writes a journal's file. It throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> if it cannot.
/// </summary>
internal interface IJournalFile<TDocument> : IDisposable
{
    /// <summary>Gets a value indicating whether the last load found no good file and took the save before it, which may not have the last change.</summary>
    bool IsPreviousCopy { get; }

    TDocument Load();

    /// <summary>Returns once it is on the disk.</summary>
    void Save(TDocument document);
}

/// <summary>What a journal's file has in it.</summary>
internal interface IJournalDocument
{
    /// <summary>Gets a value indicating whether there is nothing to put back.</summary>
    bool IsEmpty { get; }
}

/// <summary>
/// A journal in a JSON file. It keeps the save before as well: a journal that is lost would leave apps as SoundNation changed them.
/// </summary>
/// <param name="path">The file.</param>
/// <param name="typeInfo">How to read and write it.</param>
/// <param name="upgrade">Leaves out what makes no sense. It throws <see cref="System.Text.Json.JsonException"/> if there is something and none of it does.</param>
internal class JournalFile<TDocument>(string path, JsonTypeInfo<TDocument> typeInfo, Func<TDocument?, TDocument> upgrade) : IJournalFile<TDocument>
    where TDocument : class, IJournalDocument, new()
{
    private readonly JsonDocumentStore<TDocument> _store = new(
        path, typeInfo, new() { CreateDefault = () => new(), CreateReset = () => new(), Upgrade = upgrade, KeepPreviousCopy = true });

    public bool IsPreviousCopy { get; private set; }

    // The mixer's thread has nothing else to do and no context to come back to.
    public TDocument Load()
    {
        // Nobody else saves it: only one SoundNation runs with these folders.
        _store.DeleteAbandonedTempFiles();
        var load = _store.LoadAsync().GetAwaiter().GetResult();
        IsPreviousCopy = load.Outcome == DocumentLoadOutcome.RecoveredFromPreviousCopy;
        if (load is { Outcome: DocumentLoadOutcome.Loaded, Document.IsEmpty: true })
        {
            DeletePreviousCopy();
        }

        return load.Document;
    }

    public void Save(TDocument document)
    {
        _store.SaveAsync(document).GetAwaiter().GetResult();
        if (document.IsEmpty)
        {
            DeletePreviousCopy();
        }
    }

    public void Dispose() => _store.Dispose();

    // When nothing is left to put back, the save before is only a list of the user's programs.
    private void DeletePreviousCopy()
    {
        try
        {
            File.Delete(path + JsonDocumentStore<TDocument>.PreviousCopySuffix);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The next start tries again.
        }
    }
}
