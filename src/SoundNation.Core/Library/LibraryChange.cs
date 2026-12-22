using System.Collections.Immutable;

namespace SoundNation.Core.Library;

/// <summary>
/// A change to the library.
/// </summary>
/// <param name="Kind">What changed.</param>
/// <param name="Sounds">The sounds it changed.</param>
/// <param name="Boards">The boards it changed.</param>
public sealed record LibraryChange(LibraryChangeKind Kind, ImmutableArray<SoundId> Sounds, ImmutableArray<BoardId> Boards);
