namespace SoundNation.Audio.Import.Workers;

/// <summary>
/// A process that decodes did not do its work: it ended, or answered something that makes no sense. The message is for
/// the log, after the words "The process that decodes files".
/// </summary>
internal sealed class WorkerFailedException(string message, Exception? innerException = null) : Exception(message, innerException)
{
    public static WorkerFailedException BadAnswer() => new("gave an answer that makes no sense");
}
