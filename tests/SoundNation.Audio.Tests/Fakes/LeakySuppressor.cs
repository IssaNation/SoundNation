using SoundNation.Audio.VoiceInput.Effects;

namespace SoundNation.Audio.Tests.Fakes;

/// <summary>
/// Noise suppression that takes no noise out, but remembers more than it should: it adds a tenth of the loudest sample since its last
/// reset to everything. So a reset that is missing shows for good.
/// </summary>
internal sealed class LeakySuppressor : INoiseSuppressor
{
    public const float Trace = 0.1f;

    private readonly float[] _delayed = new float[INoiseSuppressor.FrameLength * INoiseSuppressor.DelayFrames];
    private float _loudest;

    /// <summary>Gets the strength of the last frame.</summary>
    public float Strength { get; private set; }

    public void Reset()
    {
        Array.Clear(_delayed);
        _loudest = 0f;
    }

    public void Process(ReadOnlySpan<float> input, Span<float> output, float strength)
    {
        Strength = strength;
        _loudest = Math.Max(_loudest, TestAudio.Peak(input));
        for (var i = 0; i < output.Length; i++)
        {
            Assert.True(float.IsFinite(input[i]));
            output[i] = _delayed[i] + (Trace * _loudest);
        }

        _delayed.AsSpan(INoiseSuppressor.FrameLength).CopyTo(_delayed);
        input.CopyTo(_delayed.AsSpan(INoiseSuppressor.FrameLength));
    }
}
