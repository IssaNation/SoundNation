using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Settings;

/// <summary>
/// How the main window was left, stored in the settings file under <c>window</c>.
/// </summary>
/// <remarks>
/// A value that is not set, or that no window can have, is <see langword="null"/>. There is no position:
/// the window opens in the middle of the screen, so it can never open where no screen is any more.
/// </remarks>
public sealed record WindowSettings
{
    /// <summary>The value of <see cref="LastBoard"/> that means the user's favorites.</summary>
    public const string Favorites = "favorites";

    /// <summary>The width of a sound's tile unless another is chosen.</summary>
    public const double DefaultTileSize = 184;

    /// <summary>The smallest width of a tile.</summary>
    public const double MinTileSize = 120;

    /// <summary>The largest width of a tile.</summary>
    public const double MaxTileSize = 260;

    private const double MaxWindowLength = 20_000;

    /// <summary>Gets the width of the window when it is not maximised, before the screen's scaling.</summary>
    public double? Width
    {
        get;
        init => field = value is > 0 and <= MaxWindowLength ? value : null;
    }

    /// <summary>Gets the height of the window when it is not maximised, before the screen's scaling.</summary>
    public double? Height
    {
        get;
        init => field = value is > 0 and <= MaxWindowLength ? value : null;
    }

    /// <summary>Gets a value indicating whether the window was maximised.</summary>
    public bool Maximized { get; init; }

    /// <summary>
    /// Gets a value indicating whether the window opens on the mixer, because that was shown after the soundboard.
    /// </summary>
    public bool OpensOnMixer { get; init; }

    /// <summary>
    /// Gets what the soundboard showed last: the ID of a board, <see cref="Favorites"/>, or
    /// <see langword="null"/> for all sounds.
    /// </summary>
    public string? LastBoard { get; init; }

    /// <summary>Gets the width of the tiles.</summary>
    public double? TileSize
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <summary>Gets the width to show tiles with, in the allowed range.</summary>
    [JsonIgnore]
    public double EffectiveTileSize => Math.Clamp(TileSize ?? DefaultTileSize, MinTileSize, MaxTileSize);

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}
