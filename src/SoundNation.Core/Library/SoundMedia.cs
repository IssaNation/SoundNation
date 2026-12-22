using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Library;

/// <summary>
/// The library's own copy of an imported sound file. The copy is named by the SHA-256 of its content,
/// so the library holds no paths, and a damaged or replaced copy is noticed.
/// </summary>
public sealed record SoundMedia
{
    private const int HashLength = 64;

    /// <summary>Gets the SHA-256 of the file's content: 64 lower-case hexadecimal digits.</summary>
    public string Sha256 { get; init; } = "";

    /// <summary>Gets the extension with its dot, in lower case. One of <see cref="MediaFormats"/>.</summary>
    public string Extension { get; init; } = "";

    /// <summary>Gets the length of the file in bytes.</summary>
    public long ByteLength { get; init; }

    /// <summary>
    /// Gets the name the imported file had, without its folder. For display and export only; it is
    /// never used to open a file.
    /// </summary>
    public string? OriginalFileName { get; init; }

    /// <summary>
    /// Gets a value indicating whether this describes a file the library can hold. Only a checked hash
    /// and a known extension make up a file name, so a library file from elsewhere cannot point outside
    /// the media folder.
    /// </summary>
    [JsonIgnore]
    public bool IsValid =>
        Sha256 is { Length: HashLength }
        && Sha256.All(char.IsAsciiHexDigitLower)
        && Extension is not null
        && MediaFormats.Normalize(Extension) == Extension
        && ByteLength >= 0;

    /// <summary>Gets the name of the copy in the media folder.</summary>
    [JsonIgnore]
    public string FileName => Sha256 + Extension;

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}
