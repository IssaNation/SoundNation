using System.Collections.Specialized;
using FluentAvalonia.UI.Controls;
using SoundNation.Core.Library;

namespace SoundNation.App.Soundboard;

/// <summary>
/// The tiles on the page, in their order. It tells the grid each sound's ID, so when the list changes every
/// sound keeps its control, and with it the keyboard focus.
/// </summary>
internal sealed class TileList : List<TileViewModel>, INotifyCollectionChanged, IFAKeyIndexMapping
{
    private Dictionary<SoundId, int>? _indexes;

    /// <inheritdoc/>
    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    /// <summary>
    /// Raised before the tiles change, other than by some more at the end.
    /// </summary>
    public event EventHandler? Changing;

    /// <summary>
    /// Raised when everybody has heard of the change that <see cref="Changing"/> announced.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Shows these tiles.
    /// </summary>
    /// <param name="tiles">The tiles.</param>
    public void Show(List<TileViewModel> tiles)
    {
        ArgumentNullException.ThrowIfNull(tiles);

        var same = 0;
        while (same < Count && same < tiles.Count && this[same] == tiles[same])
        {
            same++;
        }

        if (same == Count && Count > 0)
        {
            // An import adds one sound after another. The tiles that are there stay untouched.
            if (tiles.Count > same)
            {
                var added = tiles.GetRange(same, tiles.Count - same);
                AddRange(added);
                _indexes = null;
                CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Add, added, same));
            }

            return;
        }

        if (Count == 0 && tiles.Count == 0)
        {
            return;
        }

        Changing?.Invoke(this, EventArgs.Empty);
        Clear();
        AddRange(tiles);
        _indexes = null;
        CollectionChanged?.Invoke(this, new(NotifyCollectionChangedAction.Reset));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Gets where a sound is, or -1.
    /// </summary>
    public int IndexOf(SoundId id)
    {
        if (_indexes is null)
        {
            _indexes = new(Count);
            for (var i = 0; i < Count; i++)
            {
                _indexes[this[i].Id] = i;
            }
        }

        return _indexes.GetValueOrDefault(id, -1);
    }

    /// <inheritdoc/>
    public string KeyFromIndex(int index) => this[index].Id.ToString();

    /// <inheritdoc/>
    public int IndexFromKey(string key) => Guid.TryParse(key, out var id) ? IndexOf(new SoundId(id)) : -1;
}
