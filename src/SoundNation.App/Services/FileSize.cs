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
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.0} MB",
        _ => $"{Math.Max(1, bytes >> 10)} KB",
    };
}
