using System.Diagnostics;

namespace SoundNation.Core.Mixer;

/// <summary>
/// Finds what a program is called.
/// </summary>
public static class ProgramName
{
    /// <summary>
    /// Reads the name out of a program's file.
    /// </summary>
    /// <param name="path">The path of the program.</param>
    /// <returns>The name its maker gave it, or else that of the file.</returns>
    public static string Of(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        string? name = null;
        try
        {
            name = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }

        return string.IsNullOrEmpty(name) ? Path.GetFileNameWithoutExtension(path) : name;
    }
}
