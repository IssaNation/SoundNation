namespace SoundNation.Audio;

/// <summary>
/// The sample layout of a WAV file's data chunk, as <see cref="WavReader"/> understands it.
/// </summary>
/// <param name="Channels">1 or 2.</param>
/// <param name="BytesPerSample">1 to 4.</param>
/// <param name="IsFloat">Whether samples are IEEE floats rather than integers.</param>
internal readonly record struct WavSampleFormat(int Channels, int BytesPerSample, bool IsFloat);
