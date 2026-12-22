namespace SoundNation.Audio;

/// <summary>
/// What an <see cref="EngineEvent"/> reports.
/// </summary>
public enum EngineEventKind
{
    /// <summary>A sound has ended on every output it was playing on.</summary>
    VoiceEnded,

    /// <summary>
    /// The voice changer stopped delivering audio for 100 ms. The voice is silent until it recovers; the
    /// raw microphone is never put in its place.
    /// </summary>
    VoiceBusStalled,

    /// <summary>The voice changer delivers again after a stall, or after it did not respond.</summary>
    VoiceBusRecovered,

    /// <summary>The voice changer has not answered in time since a new session began: for the latency it declared plus two seconds, there was no answer or only outdated ones.</summary>
    VoiceBusNotResponding,
}
