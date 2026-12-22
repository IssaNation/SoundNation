namespace SoundNation.App.Startup;

/// <summary>
/// Keeps the settings for one copy of the app at a time. The single-instance slot does that within a Windows session;
/// this file does it when the same user is signed in twice, for example at the PC and through a remote desktop. Two copies
/// would save over each other, and one could bring back a microphone that the other has turned off.
/// </summary>
internal sealed class DataLock : IDisposable
{
    /// <summary>The name of the file, beside the settings file.</summary>
    public const string FileName = "settings.lock";

    private const int SharingViolation = unchecked((int)0x80070020);

    private readonly FileStream? _file;

    private DataLock(FileStream? file) => _file = file;

    /// <summary>
    /// Takes the settings for this copy.
    /// </summary>
    /// <param name="settingsDirectory">The folder of the settings file.</param>
    /// <returns>What to dispose when this copy has saved for the last time, or <see langword="null"/> if another copy has
    /// the settings. A folder where no file can be made does not keep the app from starting: nothing can be saved over
    /// there either.</returns>
    public static DataLock? TryTake(string settingsDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsDirectory);
        try
        {
            Directory.CreateDirectory(settingsDirectory);
            return new(new(Path.Combine(settingsDirectory, FileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
        }
        catch (IOException exception) when (exception.HResult == SharingViolation)
        {
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new(file: null);
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _file?.Dispose();
}
