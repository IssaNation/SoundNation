namespace SoundNation.Audio.Import;

/// <summary>
/// A warning about a file that was decoded.
/// </summary>
/// <param name="Kind">What the warning is about.</param>
/// <param name="Message">The warning in plain English, for the user.</param>
public sealed record SoundDecodeWarning(SoundDecodeWarningKind Kind, string Message)
{
    // The number in the message, to make it again in another process.
    internal long Number { get; init; }
}
