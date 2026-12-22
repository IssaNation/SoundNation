using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using SoundNation.Core.Storage;

namespace SoundNation.Core.Mixer;

/// <summary>
/// What SoundNation changed about the volume of other programs, noted down before it does it. So the next start can tell a
/// value it left behind in a crash from one that the user or the program chose, and knows what to put back.
/// </summary>
/// <remarks>
/// It is a file of this PC, apart from the settings and the backups. Everything here is on the mixer's thread. The one
/// decision it takes is what happens to a note whose program is gone; the rest is in <see cref="SessionMixer"/>.
/// </remarks>
internal sealed class MixerJournal : IDisposable
{
    private readonly IJournalFile _file;
    private readonly Func<string, bool> _isGone;
    private Dictionary<string, JournalEntry> _entries = [];

    /// <param name="file">Where it is kept.</param>
    /// <param name="isGone">Tells whether a program was removed from the PC. Not sure means no.</param>
    public MixerJournal(IJournalFile file, Func<string, bool> isGone)
    {
        _file = file;
        _isGone = isGone;
    }

    /// <summary>Gets a value indicating whether the file was read. Before that nothing may be changed in Windows.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Gets a value indicating whether the file does not hold all of this.</summary>
    public bool IsDirty { get; private set; }

    /// <summary>Gets all entries.</summary>
    public IReadOnlyCollection<JournalEntry> Entries => _entries.Values;

    /// <summary>
    /// Reads the file.
    /// </summary>
    /// <returns>Whether that worked. A damaged file is set aside and counts as empty.</returns>
    public bool TryLoad()
    {
        try
        {
            var read = _file.Load();
            _entries = read.Entries.Where(entry => entry.Program is null || !_isGone(entry.Program)).ToDictionary(entry => entry.Id);
            IsDirty = _entries.Count != read.Entries.Count;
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
            _file.Save(new() { Entries = [.. _entries.Values] });
            IsDirty = false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }

        return !IsDirty;
    }

    /// <summary>Finds the note about a volume or a mute.</summary>
    /// <param name="key">What it is about.</param>
    public JournalNote? Find(JournalKey key) => _entries.GetValueOrDefault(key.Id)?.Note(key.IsMute);

    /// <summary>
    /// Writes or replaces a note.
    /// </summary>
    /// <param name="session">Whose note.</param>
    /// <param name="isMute">Whether it is about the mute.</param>
    /// <param name="note">The note.</param>
    /// <param name="volume">The volume the user knows for it, only to show it.</param>
    public void Set(IAppSession session, bool isMute, JournalNote note, float volume)
    {
        var entry = _entries.GetValueOrDefault(session.Id) ?? new() { Id = session.Id };
        Put((entry with { Program = session.ProgramPath, App = session.Name, Device = session.DeviceName, ShownVolume = volume }).With(isMute, note));
    }

    /// <summary>Replaces a note that is there.</summary>
    /// <param name="key">What it is about.</param>
    /// <param name="note">The note, or <see langword="null"/> to drop it.</param>
    public void Replace(JournalKey key, JournalNote? note)
    {
        if (_entries.TryGetValue(key.Id, out var entry))
        {
            Put(entry.With(key.IsMute, note));
        }
    }

    /// <summary>Finds what a process had before that differs from another one of its program.</summary>
    /// <param name="session">Its session.</param>
    public ProcessValues? FindProcess(IAppSession session) => _entries.GetValueOrDefault(session.Id)?.Processes?.GetValueOrDefault(session.InstanceId);

    /// <summary>Drops what a process had before.</summary>
    /// <param name="session">Its session.</param>
    public void RemoveProcess(IAppSession session)
    {
        if (_entries.GetValueOrDefault(session.Id) is { Processes: { } processes } entry)
        {
            Put(entry with { Processes = processes.Remove(session.InstanceId) });
        }
    }

    /// <summary>Replaces what the single processes of a program had before.</summary>
    /// <param name="id">See <see cref="IAppSession.Id"/>.</param>
    /// <param name="processes">See <see cref="JournalEntry.Processes"/>.</param>
    public void SetProcesses(string id, ImmutableDictionary<string, ProcessValues>? processes) => Put(_entries[id] with { Processes = processes });

    /// <inheritdoc/>
    public void Dispose() => _file.Dispose();

    private void Put(JournalEntry entry)
    {
        if (_entries.GetValueOrDefault(entry.Id) == entry)
        {
            return;
        }

        IsDirty = true;
        if (entry.Volume is null && entry.Mute is null)
        {
            _entries.Remove(entry.Id);
        }
        else
        {
            _entries[entry.Id] = entry;
        }
    }
}

/// <summary>What a note is about: the volume or the mute that Windows remembers under an ID.</summary>
/// <param name="Id">See <see cref="IAppSession.Id"/>.</param>
/// <param name="IsMute">Whether it is about the mute.</param>
internal readonly record struct JournalKey(string Id, bool IsMute);

/// <summary>
/// Reads and writes the journal's file. It throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> if it cannot.
/// </summary>
internal interface IJournalFile : IDisposable
{
    JournalDocument Load();

    /// <summary>Returns once it is on the disk.</summary>
    void Save(JournalDocument document);
}

/// <summary>
/// The journal in a JSON file. It keeps the save before as well: a journal that is lost would leave apps quiet.
/// </summary>
/// <param name="path">The file.</param>
internal sealed class JournalFile(string path) : IJournalFile
{
    private readonly JsonDocumentStore<JournalDocument> _store = new(
        path,
        JournalJsonContext.Default.JournalDocument,
        new() { CreateDefault = () => new(), CreateReset = () => new(), Upgrade = Upgrade, KeepPreviousCopy = true });

    // The mixer's thread has nothing else to do and no context to come back to.
    public JournalDocument Load()
    {
        // Nobody else saves it: only one SoundNation runs with these folders.
        _store.DeleteAbandonedTempFiles();
        var load = _store.LoadAsync().GetAwaiter().GetResult();
        if (load is { Outcome: DocumentLoadOutcome.Loaded, Document.Entries.Count: 0 })
        {
            DeletePreviousCopy();
        }

        return load.Document;
    }

    public void Save(JournalDocument document)
    {
        _store.SaveAsync(document).GetAwaiter().GetResult();
        if (document.Entries.Count == 0)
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
            File.Delete(path + JsonDocumentStore<JournalDocument>.PreviousCopySuffix);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The next start tries again.
        }
    }

    // What makes no sense in an entry is left out, and the rest is used.
    private static JournalDocument Upgrade(JournalDocument? read) => new()
    {
        Entries = [.. (read?.Entries ?? throw new JsonException())
            .Where(entry => entry?.Id is not null)
            .Select(entry => entry with { Volume = Checked(entry.Volume), Mute = Checked(entry.Mute), Processes = Checked(entry.Processes) })
            .Where(entry => entry.Volume is not null || entry.Mute is not null)
            .DistinctBy(entry => entry.Id)],
    };

    private static JournalNote? Checked(JournalNote? note) =>
        note is { Before: >= 0 and <= 1, Low: >= 0 and <= 1, High: >= 0 and <= 1 } ? note : null;

    private static ImmutableDictionary<string, ProcessValues>? Checked(ImmutableDictionary<string, ProcessValues>? processes) =>
        processes?.Where(process => process.Value is { Volume: >= 0 and <= 1 }).ToImmutableDictionary();
}

/// <summary>The journal's file.</summary>
internal sealed record JournalDocument
{
    public int SchemaVersion { get; init; } = 1;

    public IReadOnlyList<JournalEntry> Entries { get; init; } = [];
}

/// <summary>
/// What was changed about one session of a program.
/// </summary>
internal sealed record JournalEntry
{
    /// <summary>Gets what Windows remembers the values by; see <see cref="IAppSession.Id"/>.</summary>
    public string Id { get; init; } = "";

    /// <summary>Gets where the program is, to drop the entry when it was removed.</summary>
    public string? Program { get; init; }

    /// <summary>Gets the name of the app, to show it.</summary>
    public string? App { get; init; }

    /// <summary>Gets the name of the device, to show it.</summary>
    public string? Device { get; init; }

    /// <summary>Gets the volume without SoundNation, to show it when only the mute was changed.</summary>
    public float ShownVolume { get; init; }

    /// <summary>Gets what was changed about the volume.</summary>
    public JournalNote? Volume { get; init; }

    /// <summary>Gets what was changed about the mute: 1 is muted, 0 is not.</summary>
    public JournalNote? Mute { get; init; }

    /// <summary>
    /// Gets what was there before for each process that runs, by <see cref="IAppSession.InstanceId"/>, if one differs from the notes, which
    /// alone would give all of them the same values. A process that is not in it started later, with what Windows remembered.
    /// </summary>
    public ImmutableDictionary<string, ProcessValues>? Processes { get; init; }

    public JournalNote? Note(bool isMute) => isMute ? Mute : Volume;

    public JournalEntry With(bool isMute, JournalNote? note) => isMute ? this with { Mute = note } : this with { Volume = note };
}

/// <summary>The volume and the mute of one process without SoundNation.</summary>
/// <param name="Volume">The volume, 0 to 1.</param>
/// <param name="IsMuted">The mute.</param>
internal sealed record ProcessValues(float Volume, bool IsMuted);

/// <summary>
/// What a value was, and what SoundNation made of it.
/// </summary>
/// <param name="Before">What goes back.</param>
/// <param name="Low">The lowest value SoundNation may have written.</param>
/// <param name="High">The highest one.</param>
internal sealed record JournalNote(float Before, float Low, float High)
{
    /// <summary>
    /// Gets when the value went back, if SoundNation quit then. For a few seconds more a program that starts can get a value of SoundNation,
    /// which this explains to a SoundNation that is started again at once.
    /// </summary>
    public DateTimeOffset? PutBack { get; init; }

    /// <summary>Tells whether a value found in Windows is one of SoundNation's.</summary>
    public bool Covers(float value) => value >= Low - SessionMixer.Precision && value <= High + SessionMixer.Precision;

    /// <summary>Lets the note cover one more value.</summary>
    public JournalNote Extend(float value) => this with { Low = Math.Min(Low, value), High = Math.Max(High, value) };
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(JournalDocument))]
internal sealed partial class JournalJsonContext : JsonSerializerContext;
