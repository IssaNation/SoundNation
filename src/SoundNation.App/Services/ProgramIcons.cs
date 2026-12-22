using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SoundNation.Platform.Windows.Shell;

namespace SoundNation.App.Services;

/// <summary>
/// The icons of programs. Each is read once, in the background, and kept.
/// </summary>
/// <remarks>On the UI thread only.</remarks>
internal sealed class ProgramIcons
{
    // As shown, and sharp on a screen with twice the scaling.
    private const int Pixels = 48;

    private readonly Dictionary<string, Task<Bitmap?>> _icons = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets the icon of a program. The task has already completed if the icon is in memory.
    /// </summary>
    /// <param name="path">The full path of the program.</param>
    /// <returns>The icon, or <see langword="null"/> if it has none or it cannot be read. Do not dispose it.</returns>
    public Task<Bitmap?> GetAsync(string path)
    {
        if (!_icons.TryGetValue(path, out var icon))
        {
            icon = Task.Run(() => Load(path));
            _icons.Add(path, icon);
        }

        return icon;
    }

    private static Bitmap? Load(string path)
    {
        if (ProgramIcon.Load(path, Pixels) is not { } icon)
        {
            return null;
        }

        var pixels = GCHandle.Alloc(icon.Pixels, GCHandleType.Pinned);
        try
        {
            return new(PixelFormat.Bgra8888, AlphaFormat.Unpremul, pixels.AddrOfPinnedObject(), new(icon.Width, icon.Height), new(96, 96), icon.Width * 4);
        }
        finally
        {
            pixels.Free();
        }
    }
}
