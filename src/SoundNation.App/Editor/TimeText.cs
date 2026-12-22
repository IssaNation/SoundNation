using System.Globalization;

namespace SoundNation.App.Editor;

/// <summary>
/// Times in a sound as text: minutes, seconds and thousandths, such as 1:02.500.
/// </summary>
internal static class TimeText
{
    /// <summary>
    /// Gets a time as text.
    /// </summary>
    /// <param name="seconds">The time, not negative.</param>
    public static string Format(double seconds)
    {
        var total = (long)Math.Round(seconds * 1000);
        var separator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        return string.Create(CultureInfo.InvariantCulture, $"{total / 60_000}:{total / 1000 % 60:00}{separator}{total % 1000:000}");
    }

    /// <summary>
    /// Reads a time that the user typed: seconds, or minutes and seconds, with a point, a comma or what the region uses.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="seconds">The time in seconds, in whole thousandths.</param>
    /// <returns>Whether it is a time.</returns>
    public static bool TryParse(string? text, out double seconds)
    {
        seconds = 0;
        var parts = (text ?? "").Replace(CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, ".", StringComparison.Ordinal).Split(':');
        var minutes = 0;
        if (parts.Length > 2
            || (parts.Length == 2 && !int.TryParse(parts[0].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out minutes))
            || !double.TryParse(parts[^1].Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rest)
            || !double.IsFinite(rest))
        {
            return false;
        }

        seconds = Math.Round((minutes * 60d) + rest, 3);
        return true;
    }
}
