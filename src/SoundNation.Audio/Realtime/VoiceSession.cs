namespace SoundNation.Audio.Realtime;

/// <summary>
/// The number of the current voice session, shared by the control side, the capture thread and both
/// output threads. Every change after which older speech must not be heard (mute, unmute, a new source,
/// a reopened microphone, a reset, a stalled voice changer) begins a new session.
/// </summary>
/// <remarks>
/// <para>
/// Beginning a session invalidates all voice audio on its way to the outputs at once. An output plays
/// nothing until the capture thread has marked its queue with the new number, and then drops everything
/// written before that mark (<see cref="AudioRingBuffer.MarkSession"/>). The capture thread in turn drops
/// what the microphone recorded before the session began (<see cref="StartedAt"/>).
/// </para>
/// <para>
/// The order of writes matters. The control side changes a setting, such as the source, before it begins
/// the session, and the capture thread reads the session before the setting: it can then never put audio
/// from the old source into the new session.
/// </para>
/// </remarks>
internal sealed class VoiceSession
{
    private int _id;
    private long _startedAt;

    /// <summary>Gets the current session's number.</summary>
    public int Id => Volatile.Read(ref _id);

    /// <summary>Gets when the current session began, on the <see cref="AudioClock"/>. It never goes back.</summary>
    public long StartedAt => Volatile.Read(ref _startedAt);

    /// <summary>Begins a new session. Any thread; it neither locks nor allocates.</summary>
    /// <param name="now">The time, on the <see cref="AudioClock"/>.</param>
    public void Begin(long now)
    {
        // Two threads can begin sessions at once, and the one with the older time can come last. The
        // later time stands, or speech from between the two would count as part of the session.
        var startedAt = Volatile.Read(ref _startedAt);
        while (startedAt < now)
        {
            var seen = Interlocked.CompareExchange(ref _startedAt, now, startedAt);
            if (seen == startedAt)
            {
                break;
            }

            startedAt = seen;
        }

        // The time first: whoever sees the new number then sees a time at least as new.
        Interlocked.Increment(ref _id);
    }
}
