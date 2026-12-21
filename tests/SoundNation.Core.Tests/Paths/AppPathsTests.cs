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
    }

    [Fact]
    public void AnInstalledCopyKeepsDataInTheProfileFolders()
    {
        var paths = Create(InstalledProgram, Path.Combine(InstallRoot, "Update.exe"));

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
        var paths = Create(InstalledProgram, Path.Combine(InstallRoot, "Update.exe"));

        var installFolder = InstallRoot + Path.DirectorySeparatorChar;
        Assert.All(
            [paths.SettingsDirectory, paths.SettingsFilePath, paths.LibraryDirectory, paths.LogsDirectory],
            path => Assert.False(path.StartsWith(installFolder, StringComparison.OrdinalIgnoreCase), path));
    }

    [Fact]
    public void APortableMarkerInsideAnInstallIsIgnored()
    {
        // Data kept in 'current' would be deleted by the next update.
        var paths = Create(
            InstalledProgram,
            Path.Combine(InstallRoot, "Update.exe"),
            Path.Combine(InstalledProgram, AppPaths.PortableMarkerFileName));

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
    public void TheSelfUpdatingPortableZipKeepsAllDataBesideUpdateExeWhereUpdatesLeaveItAlone()
    {
        var zipRoot = Path.Combine(Root, "USB", "SoundNation");
        var paths = Create(
            Path.Combine(zipRoot, "current"),
            Path.Combine(zipRoot, "Update.exe"),
            Path.Combine(zipRoot, ".portable"));

        var data = Path.Combine(zipRoot, AppPaths.PortableDataFolderName);
        Assert.Equal(AppLayout.SelfUpdatingPortable, paths.Layout);
        Assert.True(paths.IsPortable);
        Assert.Equal(data, paths.SettingsDirectory);
        Assert.Equal(Path.Combine(data, "Library"), paths.LibraryDirectory);
        Assert.Equal(Path.Combine(data, "Logs"), paths.LogsDirectory);
    }

    [Fact]
    public void ATrailingSeparatorOnTheProgramFolderMakesNoDifference()
    {
        // AppContext.BaseDirectory ends with a separator.
        var paths = Create(InstalledProgram + Path.DirectorySeparatorChar, Path.Combine(InstallRoot, "Update.exe"));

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
    public void DetectLayoutReadsRealFiles()
    {
        using var directory = new TemporaryDirectory();
        var current = Directory.CreateDirectory(directory.Combine("current")).FullName;
        Assert.Equal(AppLayout.Unpackaged, AppPaths.DetectLayout(current, File.Exists));

        File.WriteAllText(Path.Combine(current, AppPaths.PortableMarkerFileName), string.Empty);
        Assert.Equal(AppLayout.Portable, AppPaths.DetectLayout(current, File.Exists));

        File.WriteAllText(directory.Combine("Update.exe"), string.Empty);
        Assert.Equal(AppLayout.Installed, AppPaths.DetectLayout(current, File.Exists));

        File.WriteAllText(directory.Combine(".portable"), string.Empty);
        Assert.Equal(AppLayout.SelfUpdatingPortable, AppPaths.DetectLayout(current, File.Exists));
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
