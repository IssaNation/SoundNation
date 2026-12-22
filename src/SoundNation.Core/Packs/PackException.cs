namespace SoundNation.Core.Packs;

/// <summary>
/// Thrown when a sound pack is refused or cannot be made.
/// </summary>
public sealed class PackException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="problem">What is wrong.</param>
    /// <param name="detail">What exactly, for the log. No names from the pack.</param>
    /// <param name="innerException">What caused it, if anything did.</param>
    public PackException(PackProblem problem, string detail, Exception? innerException = null)
        : base($"{problem}: {detail}", innerException)
    {
        Problem = problem;
    }

    /// <summary>Gets what is wrong.</summary>
    public PackProblem Problem { get; }

    /// <summary>Gets the sound that is to blame, if a single one is.</summary>
    public string? SoundName { get; init; }

    /// <summary>Gets what to tell the user about that sound.</summary>
    public string? Reason { get; init; }
}
