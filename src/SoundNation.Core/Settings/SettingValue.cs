namespace SoundNation.Core.Settings;

/// <summary>
/// Checks for numbers in the settings file.
/// </summary>
internal static class SettingValue
{
    /// <summary>
    /// Turns infinity and "not a number" into "not set". A hand edit such as 1e999 reads as infinity,
    /// and JSON cannot hold it, so every later save would fail.
    /// </summary>
    public static double? FiniteOrNull(double? value) => value is { } number && double.IsFinite(number) ? number : null;
}
