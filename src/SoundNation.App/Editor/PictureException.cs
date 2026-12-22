namespace SoundNation.App.Editor;

/// <summary>
/// A picture cannot be used. The message is a sentence for the user.
/// </summary>
internal sealed class PictureException : Exception
{
    public PictureException(string message)
        : base(message)
    {
    }

    public PictureException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
