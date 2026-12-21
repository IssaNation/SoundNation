namespace SoundNation.Lab;

/// <summary>A command line that cannot run: the message says what to fix. Exit code 2.</summary>
internal sealed class LabUsageException : Exception
{
    public LabUsageException()
    {
    }

    public LabUsageException(string message)
        : base(message)
    {
    }

    public LabUsageException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
