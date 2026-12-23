using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.VoiceChanging.Fetching;

/// <summary>
/// The parts that the voice changer's engine is put together from. The list comes with the app; <c>tools/voice-engine</c> makes it.
/// </summary>
/// <param name="Id">Which engine comes of it. A download that was begun with another list is not finished with this one.</param>
/// <param name="Without">What is left out of the archives: folders, with a slash at both ends, and ends of names.</param>
/// <param name="LongestPath">How many characters the longest path in the engine's folder has.</param>
/// <param name="Parts">The parts, in the order in which they are fetched.</param>
public sealed record EngineList(string Id, ImmutableArray<string> Without, int LongestPath, ImmutableArray<EnginePart> Parts)
{
    private static readonly Lazy<EngineList> List = new(() => FetchingJsonContext.Read("engine.json", FetchingJsonContext.Default.EngineList));

    /// <summary>Gets the list that this version of the app has.</summary>
    public static EngineList Current => List.Value;

    /// <summary>Gets how many bytes are downloaded for all of it.</summary>
    [JsonIgnore]
    public long DownloadBytes => Parts.Sum(part => part.Size);

    /// <summary>Gets how many bytes it has on the disk.</summary>
    [JsonIgnore]
    public long InstalledBytes => Parts.Sum(part => part.Folder is null ? part.Size : part.Unpacked);

    /// <summary>
    /// Tells whether a file of an archive belongs into the engine.
    /// </summary>
    /// <param name="path">The path in the archive, with slashes.</param>
    internal bool Wants(string path) =>
        !path.EndsWith('/') && !Without.Any(rule => rule.EndsWith('/') ? $"/{path}".Contains(rule, StringComparison.Ordinal) : path.EndsWith(rule, StringComparison.Ordinal));
}

/// <summary>
/// A part of the engine: an archive that is unpacked into <see cref="Folder"/>, or one file that becomes <see cref="File"/>.
/// </summary>
/// <param name="Name">What it is called where it comes from.</param>
/// <param name="Version">Its version.</param>
/// <param name="License">Its license, as SPDX writes it.</param>
/// <param name="Url">Its address.</param>
/// <param name="Size">How many bytes are downloaded.</param>
/// <param name="Sha256">The SHA256 of them, in small letters.</param>
/// <param name="Folder">Where the archive goes in the engine's folder, with slashes, or <see langword="null"/> for a single file.</param>
/// <param name="Unpacked">How many bytes the archive has without what is left out.</param>
/// <param name="File">What a single file becomes in the engine's folder, with slashes.</param>
public sealed record EnginePart(string Name, string Version, string License, string Url, long Size, string Sha256, string? Folder, long Unpacked, string? File)
{
    /// <summary>Gets what has to be downloaded.</summary>
    [JsonIgnore]
    public RemoteFile Remote => new(Url, Size, Sha256);
}

/// <summary>
/// Free voices that can be fetched. The list comes with the app; <c>tools/voice-engine</c> makes it.
/// </summary>
/// <param name="Origin">Where they are from, with <c>{0}</c> for the speaker.</param>
/// <param name="License">The licenses of the voices and of what they were made from.</param>
/// <param name="Voices">The voices.</param>
public sealed record VoiceCatalog(string Origin, string License, ImmutableArray<CatalogVoice> Voices)
{
    private static readonly Lazy<VoiceCatalog> List = new(() => FetchingJsonContext.Read("voices.json", FetchingJsonContext.Default.VoiceCatalog));

    /// <summary>Gets the list that this version of the app has.</summary>
    public static VoiceCatalog Current => List.Value;
}

/// <summary>
/// A free voice that can be fetched.
/// </summary>
/// <param name="Speaker">What the recordings call the speaker, such as <c>p262</c>.</param>
/// <param name="Name">What the voice is like, such as "Woman, Scottish (Edinburgh)".</param>
/// <param name="Model">The voice.</param>
/// <param name="Index">The index that belongs to it.</param>
public sealed record CatalogVoice(string Speaker, string Name, RemoteFile Model, RemoteFile Index)
{
    /// <summary>Gets how many bytes both files have.</summary>
    [JsonIgnore]
    public long Bytes => Model.Size + Index.Size;
}

/// <summary>
/// What is in the folder that SoundNation keeps an engine in, and what of it is finished.
/// </summary>
/// <param name="Engine">The <see cref="EngineList.Id"/> of the engine.</param>
/// <param name="Finished">The SHA256 of each part that is completely unpacked.</param>
internal sealed record EngineMarker(string Engine, ImmutableArray<string> Finished)
{
    /// <summary>Gets what somebody should know who finds the folder.</summary>
    public string Note { get; init; } = "SoundNation made this folder for its voice changer. It deletes the engine in it when you remove the engine in the app.";
}

// Source-generated serialization: no reflection, so it is trim- and Native AOT-safe.
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(EngineList))]
[JsonSerializable(typeof(VoiceCatalog))]
[JsonSerializable(typeof(EngineMarker))]
internal sealed partial class FetchingJsonContext : JsonSerializerContext
{
    /// <summary>
    /// Reads a list that is built into this assembly.
    /// </summary>
    public static T Read<T>(string name, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        using var stream = typeof(FetchingJsonContext).Assembly.GetManifestResourceStream($"{typeof(FetchingJsonContext).Namespace}.{name}")!;
        return JsonSerializer.Deserialize(stream, type)!;
    }
}
