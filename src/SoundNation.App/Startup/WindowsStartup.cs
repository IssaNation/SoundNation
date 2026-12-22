using SoundNation.Core;
using SoundNation.Core.Paths;
using SoundNation.Platform.Windows.Startup;

namespace SoundNation.App.Startup;

/// <summary>
/// Says what "Start with Windows" starts for this copy of the app.
/// </summary>
internal static class WindowsStartup
{
    /// <summary>
    /// Creates the entry of this copy. A test build has another product name, and so an entry of its own.
    /// </summary>
    /// <param name="info">The running product.</param>
    /// <param name="layout">How this copy was deployed.</param>
    /// <param name="baseDirectory">The folder of the running program.</param>
    /// <param name="registry">The registry.</param>
    public static StartWithWindows Create(AppInfo info, AppLayout layout, string baseDirectory, IStartupRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(info);

        // An update replaces the folder of an installed copy. The installer keeps a small program beside that
        // folder, named after the product, which starts the installed version and passes its arguments on.
        var folder = Path.TrimEndingDirectorySeparator(baseDirectory);
        var program = layout == AppLayout.Installed
            ? Path.Combine(Path.GetDirectoryName(folder)!, info.ProductName + ".exe")
            : Path.Combine(folder, "SoundNation.exe");
        return new(registry, info.ProductName, program, StartupArguments.MinimizedSwitch);
    }
}
