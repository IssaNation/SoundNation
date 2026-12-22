using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using SoundNation.Core.Settings;

namespace SoundNation.Core.Mixer;

/// <summary>
/// The faders of the mixer and what the user chose for single apps, stored in the settings file under <c>mixer</c>.
/// </summary>
/// <remarks>A value that is not set is <see langword="null"/> and changes nothing. Read the levels through
/// <see cref="this[MixerChannel]"/>, <see cref="EffectiveBalance"/> and <see cref="App"/>.</remarks>
public sealed record MixerSettings
{
    /// <summary>Gets the channel for games.</summary>
    public MixerChannelSettings Game
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>Gets the channel for voice chat.</summary>
    public MixerChannelSettings Chat
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>Gets the channel for browsers and players.</summary>
    public MixerChannelSettings Media
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>Gets the channel for everything else.</summary>
    public MixerChannelSettings Other
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>Gets the balance between game and chat, -100 to 100.</summary>
    public int? Balance { get; init; }

    /// <summary>Gets what the user chose for single apps, by <see cref="MixerApp.Key"/>.</summary>
    public ImmutableDictionary<string, MixerAppSettings> Apps
    {
        get;
        init => field = value ?? ImmutableDictionary<string, MixerAppSettings>.Empty;
    } = ImmutableDictionary<string, MixerAppSettings>.Empty;

    /// <summary>Gets the balance to use.</summary>
    [JsonIgnore]
    public int EffectiveBalance => Math.Clamp(Balance ?? 0, -100, 100);

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }

    /// <summary>Gets the level of a channel.</summary>
    /// <param name="channel">The channel.</param>
    public MixLevel this[MixerChannel channel] => channel switch
    {
        MixerChannel.Game => Game.Mix,
        MixerChannel.Chat => Chat.Mix,
        MixerChannel.Media => Media.Mix,
        _ => Other.Mix,
    };

    /// <summary>Gets what the user chose for an app.</summary>
    /// <param name="key">The app's key.</param>
    public MixerAppSettings App(string key) => Apps.GetValueOrDefault(key) ?? MixerAppSettings.Nothing;

    /// <summary>Sets the level of a channel.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="mix">The level.</param>
    /// <returns>The new settings.</returns>
    public MixerSettings With(MixerChannel channel, MixLevel mix) => channel switch
    {
        MixerChannel.Game => this with { Game = Game.With(mix) },
        MixerChannel.Chat => this with { Chat = Chat.With(mix) },
        MixerChannel.Media => this with { Media = Media.With(mix) },
        _ => this with { Other = Other.With(mix) },
    };

    /// <summary>Changes what the user chose for an app.</summary>
    /// <param name="key">The app's key.</param>
    /// <param name="change">Returns the new choices.</param>
    /// <returns>The new settings.</returns>
    public MixerSettings With(string key, Func<MixerAppSettings, MixerAppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);

        var app = change(App(key));
        return this with { Apps = app == MixerAppSettings.Nothing ? Apps.Remove(key) : Apps.SetItem(key, app) };
    }

    /// <summary>
    /// Puts all levels, mutes and the balance to where they change nothing. Apps stay in their channels, and those that
    /// are left alone still are.
    /// </summary>
    /// <returns>The new settings.</returns>
    public MixerSettings Neutral()
    {
        var neutral = Enum.GetValues<MixerChannel>().Aggregate(this, (settings, channel) => settings.With(channel, MixLevel.Neutral));
        return Apps.Keys.Aggregate(neutral, (settings, key) => settings.With(key, app => app.With(MixLevel.Neutral))) with { Balance = null };
    }
}

/// <summary>
/// The fader and the mute of a channel in the settings file.
/// </summary>
public sealed record MixerChannelSettings
{
    /// <summary>Gets the level, 0 to 100.</summary>
    public int? Percent { get; init; }

    /// <summary>Gets whether it is muted.</summary>
    public bool? Muted { get; init; }

    /// <summary>Gets the level to use.</summary>
    [JsonIgnore]
    public MixLevel Mix => MixerAppSettings.Resolve(Percent, Muted);

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }

    internal MixerChannelSettings With(MixLevel mix) =>
        mix == Mix ? this : this with { Percent = mix.Percent == 100 ? null : mix.Percent, Muted = mix.IsMuted ? true : null };
}

/// <summary>
/// What the user chose for one app, in the settings file.
/// </summary>
public sealed record MixerAppSettings
{
    /// <summary>Nothing chosen.</summary>
    internal static readonly MixerAppSettings Nothing = new();

    /// <summary>Gets the channel, or <see langword="null"/> to sort the app by itself.</summary>
    [JsonConverter(typeof(LenientEnumConverter<MixerChannel>.Optional))]
    public MixerChannel? Channel { get; init; }

    /// <summary>Gets the app's own level, 0 to 100.</summary>
    public int? Percent { get; init; }

    /// <summary>Gets whether the app itself is muted.</summary>
    public bool? Muted { get; init; }

    /// <summary>Gets whether SoundNation must not change the app.</summary>
    public bool? LeftAlone { get; init; }

    /// <summary>Gets the level to use.</summary>
    [JsonIgnore]
    public MixLevel Mix => Resolve(Percent, Muted);

    /// <summary>Gets a value indicating whether SoundNation must not change the app.</summary>
    [JsonIgnore]
    public bool IsLeftAlone => LeftAlone ?? false;

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }

    /// <summary>Sets the app's own level.</summary>
    /// <param name="mix">The level.</param>
    /// <returns>The new choices.</returns>
    public MixerAppSettings With(MixLevel mix) =>
        mix == Mix ? this : this with { Percent = mix.Percent == 100 ? null : mix.Percent, Muted = mix.IsMuted ? true : null };

    // A level out of range is a mistake, not a wish for silence.
    internal static MixLevel Resolve(int? percent, bool? muted) => new(percent is >= 0 and <= 100 ? percent.Value : 100, muted ?? false);
}
