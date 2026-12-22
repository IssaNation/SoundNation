using SoundNation.Audio;

namespace SoundNation.App.Hotkeys;

/// <summary>
/// The two short tones that tell the user what a hotkey did to the microphone, without looking at the window.
/// </summary>
internal sealed class MuteTone
{
    // Never to others.
    private static readonly PlayOptions OnlyMe = new() { OthersSend = 0, WithoutBoost = true };

    private readonly Lazy<SoundClip> _clip;

    private MuteTone(double first, double second) => _clip = new(() => Create(first, second));

    /// <summary>Gets the falling tone for muted.</summary>
    public static MuteTone Muted { get; } = new(660, 440);

    /// <summary>Gets the rising tone for not muted.</summary>
    public static MuteTone Unmuted { get; } = new(440, 660);

    /// <summary>
    /// Plays the tone for the user alone. Does nothing without a device for them.
    /// </summary>
    /// <param name="engine">The engine.</param>
    public void Play(IAudioEngine engine) => engine.PlaySound(_clip.Value, OnlyMe);

    // Two notes of 80 ms at about -20 dBFS, each with a soft start and end.
    private static SoundClip Create(double first, double second)
    {
        const double Length = 0.08;
        var frames = AudioEngineFormat.ToFrames(TimeSpan.FromSeconds(Length));
        var samples = new float[frames * 2 * AudioEngineFormat.ChannelCount];
        for (var frame = 0; frame < frames * 2; frame++)
        {
            var time = (double)(frame % frames) / AudioEngineFormat.SampleRate;
            var shape = Math.Min(1, Math.Min(time, Length - time) / 0.01);
            var sample = (float)(0.1 * shape * Math.Sin(2 * Math.PI * (frame < frames ? first : second) * time));
            samples[frame * 2] = sample;
            samples[(frame * 2) + 1] = sample;
        }

        return SoundClip.FromInterleavedStereo(samples);
    }
}
