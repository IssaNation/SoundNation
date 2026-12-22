using SoundNation.App.Services;
using SoundNation.Audio;

namespace SoundNation.App.Setup;

/// <summary>
/// Two short, soft notes that only the user hears, to find out whether the right device was chosen.
/// </summary>
internal static class TestChime
{
    // Every other sound comes from the library and through Playback. This one is made here, and never goes to others.
    private static readonly PlayOptions OnlyMe = new() { OthersSend = 0, WithoutBoost = true };

    // Below this the sounds' own level makes a test pointless.
    private const float MinLevel = 0.05f;

    private static SoundClip? _clip;

    /// <summary>
    /// Plays the notes. The device the user hears must be running.
    /// </summary>
    /// <param name="services">The app's services.</param>
    /// <returns>Whether they play.</returns>
    public static bool Play(AppServices services)
    {
        var isPlaying = services.Engine.PlaySound(_clip ??= Create(), OnlyMe).Refusal == PlayRefusal.None;
        services.Poll.Wake();
        return isPlaying;
    }

    /// <summary>
    /// Gets a value indicating whether a test sound could be heard at the level the user set for sounds.
    /// </summary>
    /// <param name="audio">The levels.</param>
    /// <param name="output">The side it is for.</param>
    public static bool IsLoudEnough(AudioControl audio, AudioOutputs output)
    {
        var sounds = audio.Sounds;
        return !sounds.Muted && sounds.Level * (output == AudioOutputs.Me ? sounds.Me : sounds.Others) >= MinLevel;
    }

    private static SoundClip Create()
    {
        const double Second = 0.18;
        var samples = new float[AudioEngineFormat.ToFrames(TimeSpan.FromSeconds(0.8)) * AudioEngineFormat.ChannelCount];
        Add(660, 0);
        Add(880, Second);
        return SoundClip.FromInterleavedStereo(samples);

        // About -20 dBFS, with a soft start and dying away like a bell.
        void Add(double frequency, double start)
        {
            for (var frame = AudioEngineFormat.ToFrames(TimeSpan.FromSeconds(start)); frame < samples.Length / 2; frame++)
            {
                var time = ((double)frame / AudioEngineFormat.SampleRate) - start;
                var sample = 0.1 * Math.Min(time / 0.01, 1) * Math.Exp(-time * 9) * Math.Sin(2 * Math.PI * frequency * time);
                samples[frame * 2] += (float)sample;
                samples[(frame * 2) + 1] += (float)sample;
            }
        }
    }
}
