using System.Collections.Immutable;

namespace SoundNation.Core.Mixer;

/// <summary>
/// All that decides which volume and mute an app gets from SoundNation. It never changes; a new one takes its place.
/// </summary>
public sealed record MixerWish
{
    /// <summary>Gets the faders and the choices for single apps.</summary>
    public MixerSettings Settings { get; init; } = new();

    /// <summary>Gets a value indicating whether everything is muted at once.</summary>
    public bool IsAllMuted { get; init; }

    /// <summary>Gets the keys of apps that are games as far as this run has seen, because they filled the screen.</summary>
    public ImmutableHashSet<string> SeenGames { get; init; } = [];

    /// <summary>
    /// Gets the ID of the device that others hear. What plays there is somebody's voice and never changed.
    /// </summary>
    public string? OthersDeviceId { get; init; }

    /// <summary>
    /// Gets the channel of an app: the one the user chose, or else the one it belongs into.
    /// </summary>
    /// <param name="key">The app's key.</param>
    /// <param name="path">Where its program is, if known.</param>
    public MixerChannel ChannelOf(string key, string? path) =>
        Settings.App(key).Channel ?? AppSorting.Sort(key, path) ?? (SeenGames.Contains(key) ? MixerChannel.Game : MixerChannel.Other);

    /// <summary>
    /// Works out what an app gets. Its volume is multiplied by the first value; with the second one it is muted.
    /// </summary>
    /// <param name="key">The app's key.</param>
    /// <param name="path">Where its program is, if known.</param>
    public (float Gain, bool IsMuted) For(string key, string? path)
    {
        var app = Settings.App(key);
        if (app.IsLeftAlone)
        {
            return (1, false);
        }

        var channel = ChannelOf(key, path);
        var level = Settings[channel];
        var share = channel switch
        {
            MixerChannel.Game => 100 - Math.Max(0, Settings.EffectiveBalance),
            MixerChannel.Chat => 100 + Math.Min(0, Settings.EffectiveBalance),
            _ => 100,
        };

        // Whole numbers as long as possible, so that all faders at 100 % give exactly 1.
        return (app.Mix.Percent * level.Percent * share / 1_000_000f, IsAllMuted || app.Mix.IsMuted || level.IsMuted);
    }
}
