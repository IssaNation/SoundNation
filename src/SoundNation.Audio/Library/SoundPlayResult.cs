namespace SoundNation.Audio.Library;

/// <summary>
/// The answer to <see cref="LibrarySoundPlayer.Play"/>.
/// </summary>
/// <param name="Outcome">What happened.</param>
public sealed record SoundPlayResult(SoundPlayOutcome Outcome)
{
    /// <summary>Gets the voice of a sound that started.</summary>
    public VoiceId Voice { get; init; }

    /// <summary>Gets the outputs it started on. An output whose device is missing is left out.</summary>
    public AudioOutputs PlayingOn { get; init; }

    /// <summary>Gets why the engine refused the sound.</summary>
    public PlayRefusal Refusal { get; init; }

    /// <summary>Gets why the sound could not be loaded.</summary>
    public SoundLoadOutcome? LoadOutcome { get; init; }

    /// <summary>Gets what to tell the user when the file could not be loaded, if there is more to say than the outcome.</summary>
    public string? Message { get; init; }

    /// <summary>
    /// Gets, for a sound that is <see cref="SoundPlayOutcome.Loading"/>, the final answer, once loading has
    /// ended. There is no need to wait for it.
    /// </summary>
    public Task<SoundPlayResult>? Later { get; init; }
}
