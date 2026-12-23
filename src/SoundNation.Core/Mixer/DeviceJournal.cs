using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Mixer;

/// <summary>
/// Which device Windows had for each program before SoundNation changed it, by the program's file. The rules are in
/// <see cref="DeviceMixer"/>.
/// </summary>
/// <param name="file">Where it is kept.</param>
/// <param name="isGone">Tells whether a program was removed from the PC. Not sure means no.</param>
internal sealed class DeviceJournal(IJournalFile<DeviceDocument> file, Func<string, bool> isGone) : Journal<DeviceDocument>(file)
{
    private Dictionary<string, DeviceEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets all entries.</summary>
    public IReadOnlyCollection<DeviceEntry> Entries => _entries.Values;

    /// <summary>Finds the entry of a program.</summary>
    /// <param name="program">Its file.</param>
    public DeviceEntry? Find(string program) => _entries.GetValueOrDefault(program);

    /// <summary>Replaces or drops the entry of a program. One without a note is dropped too.</summary>
    /// <param name="program">Its file.</param>
    /// <param name="entry">The entry.</param>
    public void Put(string program, DeviceEntry? entry)
    {
        entry = entry is { IsEmpty: false } ? entry : null;
        if (entry == Find(program))
        {
            return;
        }

        IsDirty = true;
        if (entry is null)
        {
            _entries.Remove(program);
        }
        else
        {
            _entries[program] = entry;
        }
    }

    /// <inheritdoc/>
    protected override bool Take(DeviceDocument document, bool isPreviousCopy)
    {
        // The user may have decided otherwise since the save before. So it only shows what can be put back, and does not do it.
        _entries = document.Programs.Where(entry => !isGone(entry.Program))
            .Select(entry => entry with { IsToPutBack = entry.IsToPutBack && !isPreviousCopy })
            .ToDictionary(entry => entry.Program, StringComparer.OrdinalIgnoreCase);
        return _entries.Count == document.Programs.Count && !isPreviousCopy;
    }

    /// <inheritdoc/>
    protected override DeviceDocument Create() => new() { Programs = [.. _entries.Values] };
}

/// <summary>The notes about devices in their file.</summary>
/// <param name="path">The file.</param>
internal sealed class DeviceJournalFile(string path) : JournalFile<DeviceDocument>(path, DeviceJsonContext.Default.DeviceDocument, Upgrade)
{
    // What makes no sense in an entry is left out, and the rest is used.
    private static DeviceDocument Upgrade(DeviceDocument? read)
    {
        var programs = read?.Programs ?? throw new JsonException();
        DeviceDocument document = new()
        {
            Programs = [.. programs
                .Where(entry => entry?.Program is { Length: > 0 })
                .Select(entry => entry with { Console = Checked(entry.Console), Multimedia = Checked(entry.Multimedia), Communications = Checked(entry.Communications) })
                .Where(entry => !entry.IsEmpty)
                .DistinctBy(entry => entry.Program, StringComparer.OrdinalIgnoreCase)],
        };
        return document.IsEmpty && programs.Count > 0 ? throw new JsonException() : document;
    }

    private static DeviceNote? Checked(DeviceNote? note) => note is { Before: not null, Now: not null } ? note : null;
}

/// <summary>The file with the notes about devices.</summary>
internal sealed record DeviceDocument : IJournalDocument
{
    public int SchemaVersion { get; init; } = 1;

    public IReadOnlyList<DeviceEntry> Programs { get; init; } = [];

    [JsonIgnore]
    public bool IsEmpty => Programs.Count == 0;
}

/// <summary>
/// What was changed about the device of one program.
/// </summary>
internal sealed record DeviceEntry
{
    /// <summary>Gets the program's file.</summary>
    public string Program { get; init; } = "";

    /// <summary>Gets the name of the app, to show it.</summary>
    public string? App { get; init; }

    /// <summary>
    /// Gets a value indicating whether the user wants it as it was, which was not possible yet: the program has no sound, or the device it had is not
    /// connected.
    /// </summary>
    public bool IsToPutBack { get; init; }

    public DeviceNote? Console { get; init; }

    public DeviceNote? Multimedia { get; init; }

    public DeviceNote? Communications { get; init; }

    [JsonIgnore]
    public bool IsEmpty => Console is null && Multimedia is null && Communications is null;

    /// <summary>Gets the notes there are.</summary>
    [JsonIgnore]
    public IEnumerable<DeviceNote> Notes => new[] { Console, Multimedia, Communications }.OfType<DeviceNote>();

    public DeviceNote? Note(AppDeviceRole role) => role switch
    {
        AppDeviceRole.Console => Console,
        AppDeviceRole.Multimedia => Multimedia,
        _ => Communications,
    };

    public DeviceEntry With(AppDeviceRole role, DeviceNote? note) => role switch
    {
        AppDeviceRole.Console => this with { Console = note },
        AppDeviceRole.Multimedia => this with { Multimedia = note },
        _ => this with { Communications = note },
    };
}

/// <summary>
/// Which device a program had for one kind of sound, and what SoundNation made of it. A device is its ID, or <c>""</c> for Windows' default.
/// </summary>
/// <param name="Before">What goes back.</param>
/// <param name="Now">What SoundNation chose.</param>
internal sealed record DeviceNote(string Before, string Now)
{
    /// <summary>Gets what SoundNation chose before that, until it is known that Windows has taken the new one.</summary>
    public string? Last { get; init; }

    /// <summary>
    /// Works out what is left of the note now that it is known what Windows has.
    /// </summary>
    /// <returns>The note, or nothing if Windows has the device from before again, or one that somebody else chose since.</returns>
    public DeviceNote? Seen(string device) =>
        DeviceMixer.IsSame(device, Before) ? null
        : DeviceMixer.IsSame(device, Now) ? this with { Last = null }
        : DeviceMixer.IsSame(device, Last) ? new(Before, device)
        : null;
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(DeviceDocument))]
internal sealed partial class DeviceJsonContext : JsonSerializerContext;
