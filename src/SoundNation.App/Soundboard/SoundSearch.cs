using System.Globalization;

namespace SoundNation.App.Soundboard;

/// <summary>
/// Finds sounds by name: every word has to be somewhere in the name, whatever its case and accents.
/// </summary>
internal static class SoundSearch
{
    private const CompareOptions Loosely = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth;

    /// <summary>
    /// Gets the words of what the user typed.
    /// </summary>
    public static string[] WordsOf(string? text) =>
        (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Tells whether a name has all the words.
    /// </summary>
    public static bool Matches(string name, string[] words)
    {
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        return Array.TrueForAll(words, word => compare.IndexOf(name, word, Loosely) >= 0);
    }
}
