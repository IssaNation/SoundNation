namespace SoundNation.Core.Settings;

/// <summary>
/// The values to run an engine channel with. Levels are linear, from 0 to <see cref="ChannelSettings.MaxLevel"/>.
/// </summary>
/// <param name="Level">The channel's level.</param>
/// <param name="Muted">Whether the channel is muted.</param>
/// <param name="Me">How much of it the user hears.</param>
/// <param name="Others">How much of it others hear.</param>
public readonly record struct ChannelMix(float Level, bool Muted, float Me, float Others);
