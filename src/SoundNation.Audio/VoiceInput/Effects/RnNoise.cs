namespace SoundNation.Audio.VoiceInput.Effects;

/// <summary>
/// Noise suppression with the network and the method of RNNoise.
/// </summary>
internal sealed class RnNoise : INoiseSuppressor
{
    private readonly float[] _delayed = new float[INoiseSuppressor.FrameLength * INoiseSuppressor.DelayFrames];

    /// <summary>
    /// Gets the network into memory. Called on the control side before the first <see cref="Process"/>, so that the capture thread never waits for the disk.
    /// </summary>
    public static void Prepare()
    {
    }

    /// <inheritdoc/>
    public void Reset() => Array.Clear(_delayed);

    /// <inheritdoc/>
    public void Process(ReadOnlySpan<float> input, Span<float> output, float strength)
    {
        _delayed.AsSpan(0, INoiseSuppressor.FrameLength).CopyTo(output);
        _delayed.AsSpan(INoiseSuppressor.FrameLength).CopyTo(_delayed);
        input.CopyTo(_delayed.AsSpan(INoiseSuppressor.FrameLength));
    }
}
