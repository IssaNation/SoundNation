using Avalonia;
using SoundNation.Core.Settings;

namespace SoundNation.App.Startup;

/// <summary>
/// Chooses how the UI is drawn. Avalonia fixes this when it starts, so a change to low-impact mode
/// takes effect at the next start.
/// </summary>
internal static class RenderingOptions
{
    /// <summary>
    /// Gets the Windows platform options for the given settings: the GPU (Avalonia's standard path,
    /// through ANGLE and Direct3D 11) with drawing on the CPU as the fallback, or only the CPU in
    /// low-impact mode, which then uses no GPU memory.
    /// </summary>
    public static Win32PlatformOptions ForSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return new Win32PlatformOptions
        {
            RenderingMode = settings.LowImpactMode
                ? [Win32RenderingMode.Software]
                : [Win32RenderingMode.AngleEgl, Win32RenderingMode.Software],
        };
    }
}
