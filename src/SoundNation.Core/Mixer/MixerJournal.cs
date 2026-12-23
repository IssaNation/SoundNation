using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Mixer;

/// <summary>
/// What SoundNation changed about the volume of other programs, noted down before it does it. So the next start can tell a
/// value it left behind in a crash from one that the user or the program chose, and knows what to put back.
/// </summary>
/// <remarks>
/// It is a file of this PC, apart from the settings and the backups. Everything here is on the mixer's thread. The one
/// decision it takes is what happens to a note whose program is gone; the rest is in <see cref="SessionMixer"/>.
/// </remarks>
internal sealed class MixerJournal : Journal<JournalDocument>
{
    private readonly Func<string, bool> _isGone;
    private Dictionary<string, JournalEntry> _entries = [];

    /// <param name="file">Where it is kept.</param>
    /// <param name="isGone">Tells whether a program was removed from the PC. Not sure means no.</param>
    public MixerJournal(IJournalFile<JournalDocument> file, Func<string, bool> isGone)
        : base(file) => _isGone = isGone;

    /// <summary>Gets all entries.</summary>
    public IReadOnlyCollection<JournalEntry> Entries => _entries.Values;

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
        Put((entry with { Program = session.ProgramPath, App = session.Name, Device = session.DeviceName, DeviceId = session.DeviceId, ShownVolume = volume }).With(isMute, note));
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
    protected override bool Take(JournalDocument document, bool isPreviousCopy)
    {
        _entries = document.Entries.Where(entry => entry.Program is null || !_isGone(entry.Program)).ToDictionary(entry => entry.Id);
        return _entries.Count == document.Entries.Count;
    }

    /// <inheritdoc/>
    protected override JournalDocument Create() => new() { Entries = [.. _entries.Values] };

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

/// <summary>The journal in its file.</summary>
/// <param name="path">The file.</param>
internal sealed class JournalFile(string path) : JournalFile<JournalDocument>(path, JournalJsonContext.Default.JournalDocument, Upgrade)
{
    // What makes no sense in an entry is left out, and the rest is used.
    private static JournalDocument Upgrade(JournalDocument? read)
    {
        var entries = read?.Entries ?? throw new JsonException();
        JournalDocument document = new()
        {
            Entries = [.. entries
                .Where(entry => entry?.Id is { Length: > 0 })
                .Select(entry => entry with { Volume = Checked(entry.Volume), Mute = Checked(entry.Mute), Processes = Checked(entry.Processes) })
                .Where(entry => entry.Volume is not null || entry.Mute is not null)
                .DistinctBy(entry => entry.Id)],
        };
        return document.IsEmpty && entries.Count > 0 ? throw new JsonException() : document;
    }

    private static JournalNote? Checked(JournalNote? note) =>
        note is { Before: >= 0 and <= 1, Low: >= 0 and <= 1, High: >= 0 and <= 1 } ? note : null;

    private static ImmutableDictionary<string, ProcessValues>? Checked(ImmutableDictionary<string, ProcessValues>? processes) =>
        processes?.Where(process => process.Value is { Volume: >= 0 and <= 1 }).ToImmutableDictionary();
}

/// <summary>The journal's file.</summary>
internal sealed record JournalDocument : IJournalDocument
{
    public int SchemaVersion { get; init; } = 1;

    public IReadOnlyList<JournalEntry> Entries { get; init; } = [];

    [JsonIgnore]
    public bool IsEmpty => Entries.Count == 0;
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

    /// <summary>Gets the ID of the device, by which the user may have given it another name.</summary>
    public string? DeviceId { get; init; }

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
