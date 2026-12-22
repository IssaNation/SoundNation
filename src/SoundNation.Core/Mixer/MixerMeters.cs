using System.Collections.Immutable;

namespace SoundNation.Core.Mixer;

/// <summary>
/// How loud the apps are at one moment. Linear peaks; 1 is full scale.
/// </summary>
/// <param name="Channels">The loudest app of each channel, in the order of <see cref="MixerChannel"/>.</param>
/// <param name="Apps">Each app by its key. One that is not in it is silent.</param>
public sealed record MixerMeters(ImmutableArray<float> Channels, ImmutableDictionary<string, float> Apps);
