namespace SoundNation.Audio;

/// <summary>
/// The header of one voice block.
/// </summary>
/// <param name="Version"><see cref="VoiceBlockFormat.Version"/>. A block with another version is dropped.</param>
/// <param name="Marks">Marks on the block.</param>
/// <param name="Session">The voice session the audio belongs to.</param>
/// <param name="Sequence">The block's number within its session. Each output block carries the number of the input block it was made from.</param>
/// <param name="CaptureTime">When the input block's first sample was recorded: the performance counter in 100 ns units.</param>
public readonly record struct VoiceBlockHeader(
    ushort Version,
    VoiceBlockMarks Marks,
    uint Session,
    long Sequence,
    long CaptureTime);
