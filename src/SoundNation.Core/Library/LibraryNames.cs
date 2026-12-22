using System.Globalization;
using System.Text;
using SoundNation.Core.Localization;

namespace SoundNation.Core.Library;

/// <summary>
/// Cleans the names of sounds, boards and imported files, which can come from anywhere.
/// </summary>
internal static class LibraryNames
{
    public const int MaxLength = 200;

    /// <summary>
    /// Removes control characters and the invisible characters that reorder text, trims the name and
    /// limits its length without cutting a character such as an emoji in half.
    /// </summary>
    public static string Clean(string? name, int maxLength = MaxLength)
    {
        var kept = new StringBuilder();

        // Enumerating runes also replaces half surrogate pairs, which UTF-8 cannot hold.
        foreach (var rune in (name ?? "").EnumerateRunes())
        {
            if (!Rune.IsControl(rune) && rune.Value is not ((>= 0x202A and <= 0x202E) or (>= 0x2066 and <= 0x2069)))
            {
                kept.Append(rune.ToString());
            }
        }

        var cleaned = kept.ToString().Trim();
        if (cleaned.Length <= maxLength)
        {
            return cleaned;
        }

        var length = 0;
        while (true)
        {
            var next = StringInfo.GetNextTextElementLength(cleaned, length);
            if (length + next > maxLength)
            {
                return cleaned[..length].TrimEnd();
            }

            length += next;
        }
    }

    /// <summary>
    /// Gets the name for a sound: the given one, else the imported file's name, else "Sound".
    /// </summary>
    public static string ForSound(string? name, SoundMedia? media)
    {
        if (Clean(name) is { Length: > 0 } cleaned)
        {
            return cleaned;
        }

        return Clean(Path.GetFileNameWithoutExtension(ForFile(media?.OriginalFileName))) is { Length: > 0 } fromFile ? fromFile : Texts.Library_SoundName;
    }

    /// <summary>
    /// Gets the name for a board: the given one, else "Board" and its position.
    /// </summary>
    public static string ForBoard(string? name, int index) =>
        Clean(name) is { Length: > 0 } cleaned ? cleaned : Texts.Library_BoardName.With(index + 1);

    /// <summary>
    /// Gets the first character, as people count them, or <see langword="null"/> if there is none. An emoji
    /// can be a sequence of many code points.
    /// </summary>
    public static string? ForEmoji(string? text) =>
        Clean(text) is { Length: > 0 } cleaned ? StringInfo.GetNextTextElement(cleaned) : null;

    /// <summary>
    /// Gets the name of an imported file without any folder, or <see langword="null"/> if none is left.
    /// </summary>
    public static string? ForFile(string? fileName) =>
        Clean(fileName?[(fileName.LastIndexOfAny(['/', '\\', ':']) + 1)..]) is { Length: > 0 } cleaned ? cleaned : null;
}
