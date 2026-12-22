namespace SoundNation.Audio.Import.Decoding;

/// <summary>
/// The packets that end on one Ogg page.
/// </summary>
/// <param name="Packets">The packets. Can be empty on the last page.</param>
/// <param name="GranulePosition">The codec's position after the last of them, or a negative number when the page has none.</param>
/// <param name="IsLast">Whether the page ends the stream.</param>
/// <param name="FollowsLoss">Whether a page went missing or was damaged since the previous group.</param>
internal sealed record OggPacketGroup(IReadOnlyList<byte[]> Packets, long GranulePosition, bool IsLast, bool FollowsLoss);
