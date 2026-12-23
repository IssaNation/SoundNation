namespace SoundNation.Audio;

/// <summary>
/// The engine's side of an <see cref="IExternalVoiceTransport"/>: microphone blocks to read and changed
/// blocks to write back, in the format of <see cref="VoiceBlockFormat"/>.
/// </summary>
/// <remarks>
/// <para>
/// Return one output block for every input block, in order, with the input block's session, sequence
/// number and capture time. When an input block carries <see cref="VoiceBlockMarks.SessionStart"/>, clear
/// all audio history first and put the mark on the matching output block too.
/// </para>
/// <para>
/// The engine starts a new session at every mute, unmute, source change, microphone reopen, stall and
/// reset, when others are connected again, when the output is older than
/// <see cref="IExternalVoiceTransport.Delay"/> allows, and when the transport asks for one. It drops output of older sessions, output that
/// comes too late, and everything before the session's marked block, so that nothing said before the change
/// can be heard after it. While the microphone is muted no blocks are sent.
/// </para>
/// <para>
/// Reading and writing never block. Each may be used by one thread at a time; it can be the same thread
/// for both.
/// </para>
/// </remarks>
public interface IExternalVoiceLink
{
    /// <summary>Gets the current session's number.</summary>
    uint Session { get; }

    /// <summary>Gets a handle that is signalled after each new input block. It belongs to the link: do not dispose it.</summary>
    WaitHandle InputAvailable { get; }

    /// <summary>Takes the next microphone block. Blocks of older sessions are skipped.</summary>
    /// <param name="header">The block's header.</param>
    /// <param name="samples">Receives the samples; at least <see cref="VoiceBlockFormat.FrameCount"/> long.</param>
    /// <returns><see langword="false"/> when there is none.</returns>
    bool TryReadInput(out VoiceBlockHeader header, Span<float> samples);

    /// <summary>Hands back a changed block.</summary>
    /// <param name="header">The header of the input block it was made from.</param>
    /// <param name="samples">Exactly <see cref="VoiceBlockFormat.FrameCount"/> samples. Values that are not finite numbers are played as silence.</param>
    /// <returns><see langword="false"/> when the queue is full or the link is closed; the block is dropped.</returns>
    bool TryWriteOutput(in VoiceBlockHeader header, ReadOnlySpan<float> samples);

    /// <summary>
    /// Begins a new session, so that nothing that was said until now is heard any more. For a transport that changes into
    /// another voice. Any thread.
    /// </summary>
    void BeginSession();

    /// <summary>Reports the transport's state, for display. Any thread.</summary>
    /// <param name="health">The state.</param>
    /// <param name="detail">What is wrong or being waited for, or <see langword="null"/>.</param>
    void ReportHealth(ExternalSourceHealth health, string? detail = null);
}
