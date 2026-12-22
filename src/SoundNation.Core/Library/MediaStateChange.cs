using System.Collections.Immutable;

namespace SoundNation.Core.Library;

/// <summary>
/// A change in whether sounds can be played.
/// </summary>
/// <param name="State">The new state of their file.</param>
/// <param name="Sounds">The sounds that use the file.</param>
public sealed record MediaStateChange(MediaState State, ImmutableArray<SoundId> Sounds);
