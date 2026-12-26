namespace SoundNation.Core.Paths;

/// <summary>
/// The folders where SoundNation keeps the user's data. None of them is ever inside the install
/// folder, so updates and uninstalling never delete the user's settings or library.
/// </summary>
public interface IAppPaths
{
    /// <summary>
    /// Gets how this copy was deployed, which decided the folders below.
    /// </summary>
    AppLayout Layout { get; }

    /// <summary>
    /// Gets a value indicating whether all data lives beside the program instead of in the user's
    /// profile folders.
    /// </summary>
    bool IsPortable { get; }

    /// <summary>
    /// Gets the folder for settings (roaming: it follows the user to other PCs on a domain).
    /// </summary>
    string SettingsDirectory { get; }

    /// <summary>
    /// Gets the full path of the settings file in <see cref="SettingsDirectory"/>.
    /// </summary>
    string SettingsFilePath { get; }

    /// <summary>
    /// Gets the folder for the sound library and boards (local to this PC).
    /// </summary>
    string LibraryDirectory { get; }

    /// <summary>
    /// Gets the folder for the voices of the voice changer (local to this PC). They are large, and in no backup.
    /// </summary>
    string VoicesDirectory { get; }

    /// <summary>
    /// Gets the folder for the engine of the voice changer, if SoundNation fetched it and the user chose no other place.
    /// </summary>
    string VoiceEngineDirectory { get; }

    /// <summary>
    /// Gets the folder for voices that are being downloaded. Nothing in there is worth keeping.
    /// </summary>
    string VoiceDownloadsDirectory { get; }

    /// <summary>
    /// Gets the full path of the file that says what SoundNation changed about the volume of other programs
    /// (local to this PC, whose volumes these are).
    /// </summary>
    string MixerJournalPath { get; }

    /// <summary>
    /// Gets the full path of the file that says what SoundNation changed about the playback device of other programs.
    /// </summary>
    string MixerDevicesPath { get; }

    /// <summary>
    /// Gets the folder for log files (local to this PC).
    /// </summary>
    string LogsDirectory { get; }
}
