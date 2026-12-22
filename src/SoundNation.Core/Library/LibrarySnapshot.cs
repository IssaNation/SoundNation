using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace SoundNation.Core.Library;

/// <summary>
/// The library at one moment. It never changes, so it can be read from any thread.
/// </summary>
public sealed class LibrarySnapshot
{
    // Built on first use. Many changes in a row, such as a dragged volume, then build it only when
    // somebody looks.
    private Dictionary<SoundId, int>? _soundIndexes;

    internal LibrarySnapshot(LibraryDocument document) => Document = document;

    /// <summary>Gets a library without sounds and boards, for the time until one is open.</summary>
    public static LibrarySnapshot Empty { get; } = new(new());

    /// <summary>Gets the sounds in the order they were added.</summary>
    public ImmutableArray<Sound> Sounds => Document.Sounds;

    /// <summary>Gets the boards in the order of their tabs.</summary>
    public ImmutableArray<Board> Boards => Document.Boards;

    internal LibraryDocument Document { get; }

    /// <summary>
    /// Gets a sound.
    /// </summary>
    /// <param name="id">The sound's ID.</param>
    /// <param name="sound">The sound, if there is one.</param>
    /// <returns>Whether the library has the sound.</returns>
    public bool TryGetSound(SoundId id, [NotNullWhen(true)] out Sound? sound)
    {
        var index = IndexOf(id);
        sound = index < 0 ? null : Sounds[index];
        return sound is not null;
    }

    /// <summary>
    /// Gets a board.
    /// </summary>
    /// <param name="id">The board's ID.</param>
    /// <param name="board">The board, if there is one.</param>
    /// <returns>Whether the library has the board.</returns>
    public bool TryGetBoard(BoardId id, [NotNullWhen(true)] out Board? board)
    {
        board = Boards.FirstOrDefault(candidate => candidate.Id == id);
        return board is not null;
    }

    /// <summary>
    /// Gets the sounds whose file has this content.
    /// </summary>
    /// <param name="sha256">The file's SHA-256 in lower case.</param>
    /// <returns>The sounds; several can share a file.</returns>
    public IEnumerable<Sound> SoundsWithContent(string sha256) => Sounds.Where(sound => sound.Media?.Sha256 == sha256);

    internal int IndexOf(SoundId id)
    {
        var indexes = Volatile.Read(ref _soundIndexes);
        if (indexes is null)
        {
            indexes = new(Sounds.Length);
            for (var i = 0; i < Sounds.Length; i++)
            {
                indexes.Add(Sounds[i].Id, i);
            }

            Volatile.Write(ref _soundIndexes, indexes);
        }

        return indexes.GetValueOrDefault(id, -1);
    }

    /// <summary>
    /// Tells whether a sound uses this media file.
    /// </summary>
    internal bool Uses(SoundMedia media) => Sounds.Any(sound => sound.Media?.FileName == media.FileName);

    /// <summary>
    /// Tells whether a sound has this picture.
    /// </summary>
    internal bool Uses(SoundImage image) => Sounds.Any(sound => sound.Image?.Sha256 == image.Sha256);
}
