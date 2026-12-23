using SoundNation.Audio.Realtime;
using SoundNation.Core.Settings;

namespace SoundNation.Audio.Mixing;

/// <summary>
/// The channel levels, mutes and sends, shared by the control side and both audio threads.
/// </summary>
/// <remarks>
/// <para>
/// The settings of a channel are one immutable object that is replaced as a whole, so an audio thread
/// always sees a combination that was really set, without a lock or a queue. The audio threads ramp to a
/// new gain over one block (<see cref="SmoothedGain"/>), so changes never click.
/// </para>
/// <para>
/// For the microphone, the gain also is the permission to be heard. An output that was closed to it (a mute,
/// or a level or send of zero) and opens again plays only what was recorded after that: the settings carry
/// the time, and for others a new voice session begins before the gain comes up.
/// </para>
/// </remarks>
internal sealed class MixerParameters
{
    private readonly VoiceSession _voice;
    private readonly TimeProvider _time;

    // Hearing your own microphone is opt-in; the soundboard plays to both by default.
    private ChannelSettings _microphone = new(Level: 1f, IsMuted: false, ToMe: 0f, ToOthers: 1f);
    private ChannelSettings _sounds = new(Level: 1f, IsMuted: false, ToMe: 1f, ToOthers: 1f);

    public MixerParameters(VoiceSession voice, TimeProvider time)
    {
        _voice = voice;
        _time = time;
    }

    /// <summary>Gets everything that is set for the microphone, as one consistent whole.</summary>
    public ChannelSettings Microphone => Volatile.Read(ref _microphone);

    public float GetLevel(EngineChannel channel) => Get(channel).Level;

    public void SetLevel(EngineChannel channel, float level) => Set(channel, Get(channel) with { Level = level });

    public bool IsMuted(EngineChannel channel) => Get(channel).IsMuted;

    public void SetMuted(EngineChannel channel, bool muted) => Set(channel, Get(channel) with { IsMuted = muted });

    /// <summary>Gets the send level from a channel to one output (<see cref="AudioOutputs.Me"/> or <see cref="AudioOutputs.Others"/>).</summary>
    public float GetSend(EngineChannel channel, AudioOutputs output) => Get(channel).SendTo(output);

    /// <summary>Sets the send level from a channel to each output in <paramref name="outputs"/>.</summary>
    public void SetSend(EngineChannel channel, AudioOutputs outputs, float level)
    {
        var current = Get(channel);
        Set(channel, current with
        {
            ToMe = outputs.HasFlag(AudioOutputs.Me) ? level : current.ToMe,
            ToOthers = outputs.HasFlag(AudioOutputs.Others) ? level : current.ToOthers,
        });
    }

    /// <summary>Sets the level, the mute and both sends of a channel at once, so that nothing in between is ever heard.</summary>
    public void SetMix(EngineChannel channel, ChannelMix mix) =>
        Set(channel, Get(channel) with { Level = mix.Level, IsMuted = mix.Muted, ToMe = mix.Me, ToOthers = mix.Others });

    /// <summary>The gain from a channel to one output: level times send, or 0 when muted.</summary>
    public float GetEffectiveGain(EngineChannel channel, AudioOutputs output) => Get(channel).GainTo(output);

    private ChannelSettings Get(EngineChannel channel) => channel switch
    {
        EngineChannel.Microphone => Volatile.Read(ref _microphone),
        EngineChannel.Sounds => Volatile.Read(ref _sounds),
        _ => throw new ArgumentOutOfRangeException(nameof(channel)),
    };

    // Control side only, which is a single writer.
    private void Set(EngineChannel channel, ChannelSettings next)
    {
        if (channel != EngineChannel.Microphone)
        {
            Volatile.Write(ref _sounds, next);
            return;
        }

        var current = _microphone;
        var now = AudioClock.Now(_time);
        if (current.GainTo(AudioOutputs.Me) == 0f && next.GainTo(AudioOutputs.Me) != 0f)
        {
            next = next with { MeOpenedAt = now };
        }

        // A new session comes before the gain, so that whoever sees the gain up sees the session too. After a
        // mute there is one as well, for a voice changer to let go of what it has.
        var othersOpen = current.GainTo(AudioOutputs.Others) == 0f && next.GainTo(AudioOutputs.Others) != 0f;
        if (othersOpen)
        {
            next = next with { OthersOpenedAt = now };
        }

        if (othersOpen || (current.IsMuted && !next.IsMuted))
        {
            _voice.Begin(now);
        }

        Volatile.Write(ref _microphone, next);
        if (next.IsMuted && !current.IsMuted)
        {
            _voice.Begin(now);
        }
    }

    /// <summary>
    /// The settings of one channel.
    /// </summary>
    /// <param name="Level">The level.</param>
    /// <param name="IsMuted">Whether it is muted.</param>
    /// <param name="ToMe">The send to me.</param>
    /// <param name="ToOthers">The send to others.</param>
    internal sealed record ChannelSettings(float Level, bool IsMuted, float ToMe, float ToOthers)
    {
        /// <summary>Gets when me was last opened to the channel, on the <see cref="AudioClock"/>.</summary>
        public long MeOpenedAt { get; init; } = long.MinValue;

        /// <summary>Gets when others was last opened to the channel, on the <see cref="AudioClock"/>.</summary>
        public long OthersOpenedAt { get; init; } = long.MinValue;

        public float SendTo(AudioOutputs output) => output switch
        {
            AudioOutputs.Me => ToMe,
            AudioOutputs.Others => ToOthers,
            _ => throw new ArgumentOutOfRangeException(nameof(output), "A send goes to exactly one output."),
        };

        public float GainTo(AudioOutputs output) => IsMuted ? 0f : Level * SendTo(output);

        public long OpenedAt(AudioOutputs output) => output == AudioOutputs.Me ? MeOpenedAt : OthersOpenedAt;
    }
}
