namespace SoundNation.Core.VoiceChanging.Fetching;

/// <summary>
/// A file on the internet of which every byte is known.
/// </summary>
/// <param name="Url">Its address, which begins with https.</param>
/// <param name="Size">How many bytes it has.</param>
/// <param name="Sha256">The SHA256 of them, in small letters.</param>
public sealed record RemoteFile(string Url, long Size, string Sha256);
