namespace SoundNation.Core.VoiceChanging.Fetching;

/// <summary>
/// Why something could not be fetched.
/// </summary>
public enum FetchProblem
{
    /// <summary>It could.</summary>
    None,

    /// <summary>There is no connection, or it broke off again and again. What is there already stays for the next try.</summary>
    Connection,

    /// <summary>A proxy between this PC and the internet wants a name and a password.</summary>
    Proxy,

    /// <summary>The server does not have the file any more, or does not give it.</summary>
    Gone,

    /// <summary>The file is not the one that it should be.</summary>
    Changed,

    /// <summary>There is too little space on the disk.</summary>
    DiskFull,

    /// <summary>A file could not be written, moved or deleted. A virus scanner can be the reason.</summary>
    Disk,
}

/// <summary>
/// Something could not be fetched.
/// </summary>
/// <param name="problem">Why.</param>
/// <param name="message">The same in technical words, without a path of the user's, for the log.</param>
/// <param name="innerException">What happened.</param>
public sealed class FetchException(FetchProblem problem, string message, Exception? innerException = null) : Exception(message, innerException)
{
    private const int DiskFull = unchecked((int)0x80070070);
    private const int HandleDiskFull = unchecked((int)0x80070027);

    /// <summary>Gets why.</summary>
    public FetchProblem Problem => problem;

    /// <summary>
    /// Makes one of what went wrong with a file on this PC.
    /// </summary>
    /// <param name="exception">What happened: an <see cref="IOException"/>, <see cref="UnauthorizedAccessException"/> or <see cref="InvalidDataException"/>.</param>
    public static FetchException FromDisk(Exception exception) => new(
        exception.HResult is DiskFull or HandleDiskFull ? FetchProblem.DiskFull : FetchProblem.Disk,
        $"{exception.GetType().Name} 0x{exception.HResult:X8} on the disk.",
        exception);
}
