using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Text;
using System.Text.RegularExpressions;
using SoundNation.Core.Localization;

namespace SoundNation.App.Tests;

/// <summary>
/// A made-up language: every text of the app in brackets, with accents and a good third longer. It shows which text
/// does not come from <see cref="Texts"/>, and what does not fit once it is translated.
/// </summary>
/// <remarks>
/// It is on for the whole process, so the classes that use it are in <see cref="Collection"/>.
/// </remarks>
internal sealed partial class PseudoLanguage : ResourceManager, IDisposable
{
    /// <summary>The collection of the test classes that may turn it on. It runs while no other test does.</summary>
    public const string Collection = "Texts of the whole process";

    /// <summary>The name of the language among the themes that a page is drawn in.</summary>
    public const string Theme = "pseudo";

    private const string Plain = "aceinouyACEINOUY";
    private const string Accented = "àçéîñöûýÀÇÉÎÑÖÛÝ";
    private const string Filler = " löñg wörds müst fît tôö";

    // The generated class makes its manager when it is first asked for a text, and has nothing to set another one.
    private static readonly FieldInfo Manager =
        typeof(Texts).GetField("resourceMan", BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("The class Texts is generated differently now.");

    private PseudoLanguage()
        : base(typeof(Texts).FullName!, typeof(Texts).Assembly) => Manager.SetValue(null, this);

    /// <summary>Gets a value indicating whether the app speaks it.</summary>
    public static bool IsOn => Manager.GetValue(null) is PseudoLanguage;

    /// <summary>
    /// Turns it on until the result is disposed, if a test asks for it in place of a theme.
    /// </summary>
    public static PseudoLanguage? For(string theme) => theme == Theme ? new() : null;

    /// <summary>
    /// Takes away what comes from <see cref="Texts"/>, with what was filled in there.
    /// </summary>
    public static string RemoveTexts(string text)
    {
        // The innermost first: a text can be filled into another one.
        for (string before = ""; before != text;)
        {
            before = text;
            text = InBrackets.Replace(text, "");
        }

        return text;
    }

    public override string? GetString(string name, CultureInfo? culture)
    {
        if (base.GetString(name, culture) is not { } text)
        {
            return null;
        }

        var result = new StringBuilder("⟦");
        var isPlaceholder = false;
        foreach (var character in text)
        {
            isPlaceholder = character == '{' || (isPlaceholder && character != '}');
            var index = isPlaceholder ? -1 : Plain.IndexOf(character, StringComparison.Ordinal);
            result.Append(index < 0 ? character : Accented[index]);
        }

        // Not a number with its unit, which is as long everywhere.
        var words = Placeholder.Replace(text, "").Any(char.IsLetter) ? text.Length + 2 : 0;
        for (var more = words / 3; more > 0; more -= Filler.Length)
        {
            result.Append(Filler.AsSpan(0, Math.Min(more, Filler.Length)));
        }

        return result.Append('⟧').ToString();
    }

    public void Dispose() => Manager.SetValue(null, null);

    [GeneratedRegex("⟦[^⟦⟧]*⟧")]
    private static partial Regex InBrackets { get; }

    [GeneratedRegex("{[^}]*}")]
    private static partial Regex Placeholder { get; }
}

[CollectionDefinition(PseudoLanguage.Collection, DisableParallelization = true)]
public sealed class PseudoLanguageTestGroup;
