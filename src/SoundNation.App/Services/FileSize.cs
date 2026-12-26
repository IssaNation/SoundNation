using SoundNation.Core.Localization;

namespace SoundNation.App.Services;

/// <summary>
/// Sizes of files in words.
/// </summary>
internal static class FileSize
{
    /// <summary>
    /// Writes a size the way the user reads it elsewhere, such as "3.4 MB".
    /// </summary>
    public static string Describe(long bytes) => bytes switch
    {
        >= 1L << 30 => Texts.Common_Gigabytes.With(bytes / (double)(1L << 30)),
        >= 1L << 20 => Texts.Common_Megabytes.With(bytes / (double)(1L << 20)),
        _ => Texts.Common_Kilobytes.With(bytes == 0 ? 0 : Math.Max(1, bytes >> 10)),
    };
}
