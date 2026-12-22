namespace SoundNation.App.Diagnostics;

/// <summary>
/// The last net under the diagnostics: replaces what would tell whose PC it is. Nothing of it should be there in
/// the first place.
/// </summary>
/// <param name="userName">The name of the user's Windows account.</param>
/// <param name="computerName">The name of the PC.</param>
/// <param name="profilePath">The user's profile folder.</param>
internal sealed class PersonalData(string userName, string computerName, string profilePath)
{
    // A name this short is part of many words, so only the whole word is replaced.
    private const int ShortName = 3;

    /// <summary>Gets that of this PC and user.</summary>
    public static PersonalData Current { get; } = new(
        Environment.UserName,
        Environment.MachineName,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <summary>
    /// Replaces the user name, the computer name and the profile folder wherever they are, whatever their case.
    /// </summary>
    public string RemoveFrom(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        // The path first: it holds a name. The folder can have another name than the account, and one can be the
        // start of the other, so the longer one goes first.
        text = Replace(text, profilePath, "[profile]");
        text = Replace(text, profilePath.Replace('\\', '/'), "[profile]");
        var folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(profilePath));
        foreach (var name in folderName.Length > userName.Length ? [folderName, userName] : new[] { userName, folderName })
        {
            text = Replace(text, name, "[user]");
        }

        return Replace(text, computerName, "[computer]");
    }

    private static string Replace(string text, string value, string with)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return text;
        }

        if (value.Length >= ShortName)
        {
            return text.Replace(value, with, StringComparison.OrdinalIgnoreCase);
        }

        for (var at = text.IndexOf(value, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(value, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = at + value.Length;
            var isWord = (at == 0 || !char.IsLetterOrDigit(text[at - 1])) && (end == text.Length || !char.IsLetterOrDigit(text[end]));
            if (isWord)
            {
                text = text[..at] + with + text[end..];
                at += with.Length - 1;
            }
        }

        return text;
    }
}
