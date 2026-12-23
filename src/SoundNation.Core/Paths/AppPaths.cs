namespace SoundNation.Core.Paths;

/// <summary>
/// Works out the data folders from the environment, which is passed in so the rules can be tested.
/// </summary>
/// <remarks>
/// <para>The layout is decided by files on disk, first match wins:</para>
/// <list type="number">
/// <item>Velopack's <c>Update.exe</c> one folder up and its manifest <c>sq.version</c> beside the program:
/// an install (<see cref="AppLayout.Installed"/>). Both are needed, as for Velopack itself: a file named
/// <c>Update.exe</c> is common, and the portable zip is often unpacked next to some other program's.
/// A <c>portable</c> marker beside an installed program is ignored, because every update replaces the
/// program's folder and would delete data kept in it.</item>
/// <item>A file named <c>portable</c> beside the program: the portable zip (<see cref="AppLayout.Portable"/>),
/// which has no updater.</item>
/// <item>Anything else: <see cref="AppLayout.Unpackaged"/>.</item>
/// </list>
/// <para>Installed and unpackaged copies keep settings in <c>%APPDATA%\SoundNation</c> and the library and
/// logs in <c>%LOCALAPPDATA%\SoundNation</c>. Portable copies keep everything in a <c>data</c> folder.</para>
/// </remarks>
public sealed class AppPaths : IAppPaths
{
    /// <summary>
    /// The name of the marker file that makes a copy portable. A portable copy has no updater.
    /// </summary>
    public const string PortableMarkerFileName = "portable";

    /// <summary>
    /// The name of the folder that holds all data in a portable copy.
    /// </summary>
    public const string PortableDataFolderName = "data";

    /// <summary>
    /// The name of the settings file in <see cref="SettingsDirectory"/>.
    /// </summary>
    public const string SettingsFileName = "settings.json";

    /// <summary>
    /// The name of Velopack's installer and updater, one folder above an installed program.
    /// </summary>
    public const string UpdaterFileName = "Update.exe";

    /// <summary>
    /// The name of Velopack's manifest beside an installed program. The portable zip has none.
    /// </summary>
    public const string InstallManifestFileName = "sq.version";

    /// <summary>
    /// The name of the file that says what was changed about the volume of other programs.
    /// </summary>
    public const string MixerJournalFileName = "mixer-journal.json";

    /// <summary>
    /// The name of the file that says what was changed about the playback device of other programs.
    /// </summary>
    public const string MixerDevicesFileName = "mixer-devices.json";

    private const string LibraryFolderName = "Library";
    private const string VoicesFolderName = "Voices";
    private const string VoiceEngineFolderName = "VoiceEngine";
    private const string VoiceDownloadsFolderName = "VoiceDownloads";
    private const string LogsFolderName = "Logs";

    /// <summary>
    /// Works out the data folders.
    /// </summary>
    /// <param name="executableDirectory">The folder that contains the running program.</param>
    /// <param name="roamingAppDataDirectory">The user's roaming application data folder (<c>%APPDATA%</c>).</param>
    /// <param name="localAppDataDirectory">The user's local application data folder (<c>%LOCALAPPDATA%</c>).</param>
    /// <param name="folderName">The name of SoundNation's own folder inside those two, normally "SoundNation".</param>
    /// <param name="fileExists">Tells whether a file exists; <see cref="File.Exists(string)"/> outside tests.</param>
    public AppPaths(
        string executableDirectory,
        string roamingAppDataDirectory,
        string localAppDataDirectory,
        string folderName,
        Func<string, bool> fileExists)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executableDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(roamingAppDataDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(localAppDataDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(folderName);
        ArgumentNullException.ThrowIfNull(fileExists);
        if (folderName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || folderName is "." or "..")
        {
            throw new ArgumentException("The folder name must be a single valid folder name.", nameof(folderName));
        }

        var programDirectory = Path.GetFullPath(executableDirectory);
        Layout = DetectLayout(programDirectory, fileExists);

        string localRoot;
        if (Layout == AppLayout.Portable)
        {
            SettingsDirectory = localRoot = Path.Combine(programDirectory, PortableDataFolderName);
        }
        else
        {
            SettingsDirectory = Path.Combine(Path.GetFullPath(roamingAppDataDirectory), folderName);
            localRoot = Path.Combine(Path.GetFullPath(localAppDataDirectory), folderName);
        }

        SettingsFilePath = Path.Combine(SettingsDirectory, SettingsFileName);
        LibraryDirectory = Path.Combine(localRoot, LibraryFolderName);
        VoicesDirectory = Path.Combine(localRoot, VoicesFolderName);
        VoiceEngineDirectory = Path.Combine(localRoot, VoiceEngineFolderName);
        VoiceDownloadsDirectory = Path.Combine(localRoot, VoiceDownloadsFolderName);
        MixerJournalPath = Path.Combine(localRoot, MixerJournalFileName);
        MixerDevicesPath = Path.Combine(localRoot, MixerDevicesFileName);
        LogsDirectory = Path.Combine(localRoot, LogsFolderName);
    }

    /// <inheritdoc/>
    public AppLayout Layout { get; }

    /// <inheritdoc/>
    public bool IsPortable => Layout == AppLayout.Portable;

    /// <inheritdoc/>
    public string SettingsDirectory { get; }

    /// <inheritdoc/>
    public string SettingsFilePath { get; }

    /// <inheritdoc/>
    public string LibraryDirectory { get; }

    /// <inheritdoc/>
    public string VoicesDirectory { get; }

    /// <inheritdoc/>
    public string VoiceEngineDirectory { get; }

    /// <inheritdoc/>
    public string VoiceDownloadsDirectory { get; }

    /// <inheritdoc/>
    public string MixerJournalPath { get; }

    /// <inheritdoc/>
    public string MixerDevicesPath { get; }

    /// <inheritdoc/>
    public string LogsDirectory { get; }

    /// <summary>
    /// Works out the data folders for the running process.
    /// </summary>
    /// <param name="folderName">The name of SoundNation's own data folder, normally the product name.</param>
    /// <returns>The data folders.</returns>
    public static AppPaths ForCurrentProcess(string folderName) =>
        new(
            AppContext.BaseDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            folderName,
            File.Exists);

    /// <summary>
    /// Decides how the program in <paramref name="executableDirectory"/> was deployed, using the rules
    /// described on <see cref="AppPaths"/>. It only looks for files; it changes nothing.
    /// </summary>
    /// <param name="executableDirectory">The folder that contains the running program.</param>
    /// <param name="fileExists">Tells whether a file exists; <see cref="File.Exists(string)"/> outside tests.</param>
    /// <returns>The layout.</returns>
    public static AppLayout DetectLayout(string executableDirectory, Func<string, bool> fileExists)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executableDirectory);
        ArgumentNullException.ThrowIfNull(fileExists);

        var programDirectory = Path.GetFullPath(executableDirectory);
        if (fileExists(Path.Combine(ParentOf(programDirectory), UpdaterFileName))
            && fileExists(Path.Combine(programDirectory, InstallManifestFileName)))
        {
            return AppLayout.Installed;
        }

        return fileExists(Path.Combine(programDirectory, PortableMarkerFileName))
            ? AppLayout.Portable
            : AppLayout.Unpackaged;
    }

    // AppContext.BaseDirectory ends with a separator; trim it so the parent is the folder one up.
    private static string ParentOf(string directory) =>
        Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(directory)) ?? directory;
}
