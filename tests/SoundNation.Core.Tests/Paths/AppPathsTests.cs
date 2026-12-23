using SoundNation.Core.Paths;

namespace SoundNation.Core.Tests.Paths;

public sealed class AppPathsTests
{
    // Every path is built under one made-up root and the file system is faked, so nothing is read
    // or written and the tests run on any OS.
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "SoundNation.Tests", "paths");
    private static readonly string Roaming = Path.Combine(Root, "Roaming");
    private static readonly string Local = Path.Combine(Root, "Local");
    private static readonly string InstallRoot = Path.Combine(Local, "IssaNation.SoundNation");
    private static readonly string InstalledProgram = Path.Combine(InstallRoot, "current");
    private static readonly string BuildFolder = Path.Combine(Root, "repo", "bin", "Release");

    // What Velopack's installer leaves on disk: Update.exe in the install folder, its manifest in 'current'.
    private static readonly string[] InstallFiles =
    [
        Path.Combine(InstallRoot, AppPaths.UpdaterFileName),
        Path.Combine(InstalledProgram, AppPaths.InstallManifestFileName),
    ];

    [Fact]
    public void ABuildFolderKeepsDataInTheProfileFolders()
    {
        var paths = Create(BuildFolder);

        Assert.Equal(AppLayout.Unpackaged, paths.Layout);
        Assert.False(paths.IsPortable);
        Assert.Equal(Path.Combine(Roaming, "SoundNation"), paths.SettingsDirectory);
        Assert.Equal(Path.Combine(Roaming, "SoundNation", "settings.json"), paths.SettingsFilePath);
        Assert.Equal(Path.Combine(Local, "SoundNation", "Library"), paths.LibraryDirectory);
        Assert.Equal(Path.Combine(Local, "SoundNation", "Logs"), paths.LogsDirectory);
        Assert.Equal(Path.Combine(Local, "SoundNation", "mixer-journal.json"), paths.MixerJournalPath);
        Assert.Equal(Path.Combine(Local, "SoundNation", "mixer-devices.json"), paths.MixerDevicesPath);
        Assert.Equal(Path.Combine(Local, "SoundNation", "Voices"), paths.VoicesDirectory);
        Assert.Equal(Path.Combine(Local, "SoundNation", "VoiceEngine"), paths.VoiceEngineDirectory);
        Assert.Equal(Path.Combine(Local, "SoundNation", "VoiceDownloads"), paths.VoiceDownloadsDirectory);
    }

    [Fact]
    public void AnInstalledCopyKeepsDataInTheProfileFolders()
    {
        var paths = Create(InstalledProgram, InstallFiles);

        Assert.Equal(AppLayout.Installed, paths.Layout);
        Assert.False(paths.IsPortable);
        Assert.Equal(Path.Combine(Roaming, "SoundNation"), paths.SettingsDirectory);
        Assert.Equal(Path.Combine(Local, "SoundNation", "Library"), paths.LibraryDirectory);
        Assert.Equal(Path.Combine(Local, "SoundNation", "Logs"), paths.LogsDirectory);
    }

    [Fact]
    public void NoDataFolderOfAnInstalledCopyIsInsideTheInstallFolder()
    {
        // The uninstaller deletes the whole install folder, and updates replace 'current'.
        var paths = Create(InstalledProgram, InstallFiles);

        var installFolder = InstallRoot + Path.DirectorySeparatorChar;
        Assert.All(
            [
                paths.SettingsDirectory, paths.SettingsFilePath, paths.LibraryDirectory, paths.LogsDirectory, paths.MixerJournalPath, paths.MixerDevicesPath,
                paths.VoicesDirectory, paths.VoiceEngineDirectory, paths.VoiceDownloadsDirectory,
            ],
            path => Assert.False(path.StartsWith(installFolder, StringComparison.OrdinalIgnoreCase), path));
    }

    [Fact]
    public void APortableMarkerInsideAnInstallIsIgnored()
    {
        // Data kept in 'current' would be deleted by the next update.
        var paths = Create(InstalledProgram, [.. InstallFiles, Path.Combine(InstalledProgram, AppPaths.PortableMarkerFileName)]);

        Assert.Equal(AppLayout.Installed, paths.Layout);
        Assert.Equal(Path.Combine(Roaming, "SoundNation"), paths.SettingsDirectory);
    }

    [Fact]
    public void APortableMarkerBesideTheProgramKeepsAllDataInTheDataFolderBesideIt()
    {
        var unzipped = Path.Combine(Root, "USB", "SoundNation");
        var paths = Create(unzipped, Path.Combine(unzipped, AppPaths.PortableMarkerFileName));

        var data = Path.Combine(unzipped, AppPaths.PortableDataFolderName);
        Assert.Equal(AppLayout.Portable, paths.Layout);
        Assert.True(paths.IsPortable);
        Assert.Equal(data, paths.SettingsDirectory);
        Assert.Equal(Path.Combine(data, "settings.json"), paths.SettingsFilePath);
        Assert.Equal(Path.Combine(data, "Library"), paths.LibraryDirectory);
        Assert.Equal(Path.Combine(data, "Logs"), paths.LogsDirectory);
    }

    [Fact]
    public void ATrailingSeparatorOnTheProgramFolderMakesNoDifference()
    {
        // AppContext.BaseDirectory ends with a separator.
        var paths = Create(InstalledProgram + Path.DirectorySeparatorChar, InstallFiles);

        Assert.Equal(AppLayout.Installed, paths.Layout);
    }

    [Fact]
    public void TheFolderNameNamesTheDataFolders()
    {
        // A test build packed as IssaNation.SoundNation.UpdateTest uses its own folders.
        var paths = new AppPaths(InstalledProgram, Roaming, Local, "SoundNation.UpdateTest", _ => false);

        Assert.Equal(Path.Combine(Roaming, "SoundNation.UpdateTest"), paths.SettingsDirectory);
        Assert.Equal(Path.Combine(Local, "SoundNation.UpdateTest", "Library"), paths.LibraryDirectory);
    }

    [Theory]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("Sound\0Nation")]
    [InlineData(" ")]
    public void AFolderNameThatIsNotOneFolderIsRejected(string folderName)
    {
        Assert.ThrowsAny<ArgumentException>(() => new AppPaths(BuildFolder, Roaming, Local, folderName, _ => false));
    }

    [Fact]
    public void AFolderNameWithASeparatorIsRejected()
    {
        var folderName = "Sound" + Path.DirectorySeparatorChar + "Nation";

        Assert.Throws<ArgumentException>(() => new AppPaths(BuildFolder, Roaming, Local, folderName, _ => false));
    }

    [Fact]
    public void APortableCopyWithAnUnrelatedUpdateExeOneFolderUpStaysPortable()
    {
        // The portable zip unpacked in Downloads, where some other program's Update.exe already is.
        var downloads = Path.Combine(Root, "Downloads");
        var unzipped = Path.Combine(downloads, "SoundNation-0.2.0-portable");
        var paths = Create(
            unzipped,
            Path.Combine(downloads, AppPaths.UpdaterFileName),
            Path.Combine(unzipped, AppPaths.PortableMarkerFileName));

        Assert.Equal(AppLayout.Portable, paths.Layout);
        Assert.Equal(Path.Combine(unzipped, AppPaths.PortableDataFolderName), paths.SettingsDirectory);
        Assert.Equal(Path.Combine(unzipped, AppPaths.PortableDataFolderName, "Logs"), paths.LogsDirectory);
    }

    [Fact]
    public void AnUpdateExeOneFolderUpWithoutVelopacksManifestIsNotAnInstall()
    {
        var folder = Path.Combine(Root, "Tools", "SoundNation");
        var paths = Create(folder, Path.Combine(Root, "Tools", AppPaths.UpdaterFileName));

        Assert.Equal(AppLayout.Unpackaged, paths.Layout);
    }

    [Fact]
    public void VelopacksManifestWithoutUpdateExeOneFolderUpIsNotAnInstall()
    {
        var paths = Create(InstalledProgram, Path.Combine(InstalledProgram, AppPaths.InstallManifestFileName));

        Assert.Equal(AppLayout.Unpackaged, paths.Layout);
    }

    [Fact]
    public void DetectLayoutReadsRealFiles()
    {
        using var directory = new TemporaryDirectory();
        var current = Directory.CreateDirectory(directory.Combine("current")).FullName;
        Assert.Equal(AppLayout.Unpackaged, AppPaths.DetectLayout(current, File.Exists));

        File.WriteAllText(Path.Combine(current, AppPaths.PortableMarkerFileName), string.Empty);
        Assert.Equal(AppLayout.Portable, AppPaths.DetectLayout(current, File.Exists));

        // Some other program's Update.exe one folder up does not make it an install.
        File.WriteAllText(directory.Combine(AppPaths.UpdaterFileName), string.Empty);
        Assert.Equal(AppLayout.Portable, AppPaths.DetectLayout(current, File.Exists));

        File.WriteAllText(Path.Combine(current, AppPaths.InstallManifestFileName), string.Empty);
        Assert.Equal(AppLayout.Installed, AppPaths.DetectLayout(current, File.Exists));
    }

    [Fact]
    public void ForCurrentProcessFindsTheTestHostUnpackaged()
    {
        var paths = AppPaths.ForCurrentProcess("SoundNation");

        Assert.Equal(AppLayout.Unpackaged, paths.Layout);
        Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SoundNation"),
            paths.SettingsDirectory);
    }

    private static AppPaths Create(string programDirectory, params string[] existingFiles)
    {
        var files = new HashSet<string>(existingFiles, StringComparer.OrdinalIgnoreCase);
        return new AppPaths(programDirectory, Roaming, Local, "SoundNation", files.Contains);
    }
}
