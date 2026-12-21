using Avalonia.Styling;

namespace SoundNation.App.Startup;

/// <summary>
/// The command-line switches the app understands. Unknown arguments are ignored, so switches meant
/// for other components (such as the updater) pass through harmlessly.
/// </summary>
internal sealed record StartupArguments
{
    /// <summary>
    /// Starts with the window hidden and only the tray icon showing, for example when started with Windows.
    /// </summary>
    public const string MinimizedSwitch = "--minimized";

    /// <summary>
    /// Forces the light or dark theme instead of following Windows: <c>--theme=light</c> or
    /// <c>--theme=dark</c>. Meant for screenshots and testing both themes without changing Windows' setting.
    /// </summary>
    public const string ThemeSwitch = "--theme=";

    public bool StartMinimized { get; init; }

    /// <summary>
    /// Gets the forced theme, or <see langword="null"/> to follow Windows.
    /// </summary>
    public ThemeVariant? Theme { get; init; }

    public static StartupArguments Parse(IEnumerable<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var result = new StartupArguments();
        foreach (var arg in args)
        {
            if (string.Equals(arg, MinimizedSwitch, StringComparison.OrdinalIgnoreCase))
            {
                result = result with { StartMinimized = true };
            }
            else if (arg.StartsWith(ThemeSwitch, StringComparison.OrdinalIgnoreCase))
            {
                var value = arg[ThemeSwitch.Length..];
                var theme = value.ToUpperInvariant() switch
                {
                    "LIGHT" => ThemeVariant.Light,
                    "DARK" => ThemeVariant.Dark,
                    _ => null,
                };
                result = result with { Theme = theme };
            }
        }

        return result;
    }
}
