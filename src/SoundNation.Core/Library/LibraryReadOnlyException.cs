namespace SoundNation.Core.Library;

/// <summary>
/// Thrown when a library that was opened read-only is changed.
/// </summary>
public sealed class LibraryReadOnlyException : IOException
{
    /// <summary>Creates the exception.</summary>
    /// <param name="reason">Why the library is read-only.</param>
    public LibraryReadOnlyException(LibraryReadOnlyReason reason)
        : base($"The sound library is read-only ({reason}).")
    {
        Reason = reason;
    }

    /// <summary>Gets why the library is read-only.</summary>
    public LibraryReadOnlyReason Reason { get; }
}
