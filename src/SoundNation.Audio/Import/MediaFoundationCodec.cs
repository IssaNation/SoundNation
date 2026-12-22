namespace SoundNation.Audio.Import;

/// <summary>
/// An audio decoder installed in Windows' Media Foundation.
/// </summary>
/// <param name="Name">Its name, for example "MP3 Decoder MFT".</param>
/// <param name="Formats">The formats it decodes, for example "MP3".</param>
public sealed record MediaFoundationCodec(string Name, IReadOnlyList<string> Formats);
