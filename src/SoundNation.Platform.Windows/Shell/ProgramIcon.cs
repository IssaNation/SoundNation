using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace SoundNation.Platform.Windows.Shell;

/// <summary>
/// The icon of a program, as the pixels of a picture.
/// </summary>
/// <param name="Width">How many pixels are in a row.</param>
/// <param name="Height">How many rows there are.</param>
/// <param name="Pixels">Blue, green, red and alpha of each pixel, row by row from the top, not premultiplied with alpha.</param>
public sealed record ProgramIcon(int Width, int Height, byte[] Pixels)
{
    private static readonly Lock OneAtATime = new();

    /// <summary>
    /// Reads the icon that Explorer shows for a program. It reads the file, so call it in the background.
    /// </summary>
    /// <param name="path">The full path of the program.</param>
    /// <param name="size">How many pixels wide and high it should be.</param>
    /// <returns>The icon, or <see langword="null"/> if there is none.</returns>
    public static ProgramIcon? Load(string path, int size)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);

        if (ShellNativeMethods.SHCreateItemFromParsingName(path, 0, typeof(IShellItemImageFactory).GUID, out var item) < 0
            || item is null
            || GetImage(item, size, out var bitmap) < 0)
        {
            return null;
        }

        try
        {
            return Read(bitmap);
        }
        finally
        {
            _ = ShellNativeMethods.DeleteObject(bitmap);
        }
    }

    // Asked for several icons at once, Windows answers some with "not yet" (E_PENDING), or with the plain icon of any program.
    internal static int GetImage(IShellItemImageFactory item, int size, out nint bitmap)
    {
        lock (OneAtATime)
        {
            return item.GetImage(new(size, size), ShellNativeMethods.IconOnly, out bitmap);
        }
    }

    private static ProgramIcon? Read(nint bitmap)
    {
        if (ShellNativeMethods.GetObjectW(bitmap, Marshal.SizeOf<ShellNativeMethods.Bitmap>(), out var info) == 0 || info.Width <= 0 || info.Height == 0)
        {
            return null;
        }

        var height = Math.Abs(info.Height);
        var pixels = new byte[info.Width * height * 4];

        // A negative height asks for the top row first.
        var header = new ShellNativeMethods.BitmapHeader
        {
            Size = Marshal.SizeOf<ShellNativeMethods.BitmapHeader>(),
            Width = info.Width,
            Height = -height,
            Planes = 1,
            BitCount = 32,
        };
        var screen = ShellNativeMethods.GetDC(0);
        var rows = ShellNativeMethods.GetDIBits(screen, bitmap, 0, (uint)height, pixels, ref header, 0);
        _ = ShellNativeMethods.ReleaseDC(0, screen);

        // Without any alpha nothing would be seen.
        for (var i = 3; rows == height && i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0)
            {
                return new(info.Width, height, pixels);
            }
        }

        return null;
    }
}

/// <summary>Windows' interface of the same name.</summary>
[GeneratedComInterface]
[Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
internal partial interface IShellItemImageFactory
{
    [PreserveSig]
    int GetImage(ShellNativeMethods.Size size, int flags, out nint bitmap);
}

internal static partial class ShellNativeMethods
{
    /// <summary>The icon of a file, never a preview of what is in it.</summary>
    internal const int IconOnly = 4;

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int SHCreateItemFromParsingName(string path, nint context, in Guid interfaceId, out IShellItemImageFactory? item);

    [LibraryImport("gdi32.dll")]
    internal static partial int GetObjectW(nint handle, int size, out Bitmap bitmap);

    [LibraryImport("gdi32.dll")]
    internal static partial int GetDIBits(nint context, nint bitmap, uint start, uint lines, [Out] byte[] pixels, ref BitmapHeader header, uint usage);

    [LibraryImport("gdi32.dll")]
    internal static partial int DeleteObject(nint handle);

    [LibraryImport("user32.dll")]
    internal static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    internal static partial int ReleaseDC(nint window, nint context);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Size(int Width, int Height);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Bitmap
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public nint Bits;
    }

    /// <summary>BITMAPINFOHEADER.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct BitmapHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
    }
}
