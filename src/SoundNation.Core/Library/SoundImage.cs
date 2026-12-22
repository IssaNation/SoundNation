using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Library;

/// <summary>
/// The library's own copy of a picture for a sound: a small PNG file named by the SHA-256 of its content.
/// </summary>
public sealed record SoundImage
{
    /// <summary>Gets the SHA-256 of the file's content: 64 lower-case hexadecimal digits.</summary>
    public string Sha256 { get; init; } = "";

    /// <summary>
    /// Gets a value indicating whether this describes a file the library can hold, so that a library file
    /// from elsewhere cannot point outside the picture folder.
    /// </summary>
    [JsonIgnore]
    public bool IsValid => ContentFolder.IsHash(Sha256);

    /// <summary>Gets the name of the copy in the picture folder.</summary>
    [JsonIgnore]
    public string FileName => Sha256 + ImageStore.Extension;

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}
