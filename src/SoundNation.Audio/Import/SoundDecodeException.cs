namespace SoundNation.Audio.Import;

/// <summary>
/// A file could not be decoded. <see cref="Exception.Message"/> is written for the user;
/// <see cref="TechnicalDetail"/> is for logs and bug reports.
/// </summary>
public sealed class SoundDecodeException : Exception
{
    /// <summary>
    /// Creates the exception.
    /// </summary>
    /// <param name="failure">Why the file could not be decoded.</param>
    /// <param name="message">What to tell the user.</param>
    /// <param name="technicalDetail">What went wrong inside, if there is more to say.</param>
    /// <param name="innerException">The decoder's own exception, if there was one.</param>
    public SoundDecodeException(
        SoundDecodeFailure failure,
        string message,
        string? technicalDetail = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Failure = failure;
        TechnicalDetail = technicalDetail;
    }

    /// <summary>Gets why the file could not be decoded.</summary>
    public SoundDecodeFailure Failure { get; }

    /// <summary>Gets the technical detail, for logs.</summary>
    public string? TechnicalDetail { get; }

    // What the message was made of, to make it again in another process.
    internal DecodeProblem Problem { get; init; }

    internal string Format { get; init; } = "";

    internal int Number { get; init; }
}
