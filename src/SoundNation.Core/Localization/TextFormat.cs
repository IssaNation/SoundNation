using System.Globalization;

namespace SoundNation.Core.Localization;

/// <summary>
/// Fills in the placeholders of <see cref="Texts"/>. Numbers and dates follow the user's Windows region, whatever
/// the language of the text is.
/// </summary>
public static class TextFormat
{
    /// <summary>
    /// Fills in a text.
    /// </summary>
    /// <param name="text">The text, with <c>{0}</c>, <c>{1}</c> and so on.</param>
    /// <param name="values">Whole values, such as a name or a number, and never a part of a sentence.</param>
    /// <returns>The text to show.</returns>
    public static string With(this string text, params ReadOnlySpan<object?> values) =>
        string.Format(CultureInfo.CurrentCulture, text, values);

    /// <summary>
    /// Picks the text for a number of things, and fills it in.
    /// </summary>
    /// <param name="count">The number, which becomes <c>{0}</c>.</param>
    /// <param name="one">The text for one.</param>
    /// <param name="other">The text for every other number.</param>
    /// <param name="values">What becomes <c>{1}</c> and so on.</param>
    /// <returns>The text to show.</returns>
    public static string Count(long count, string one, string other, params ReadOnlySpan<object?> values) =>
        (count == 1 ? one : other).With([count, .. values]);
}
