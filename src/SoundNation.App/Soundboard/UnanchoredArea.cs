using Avalonia.Controls;

namespace SoundNation.App.Soundboard;

/// <summary>
/// What is between a <see cref="TileGrid"/> and its <see cref="ScrollViewer"/>, so that the page stays where the
/// user scrolled it to.
/// </summary>
/// <remarks>
/// A repeater asks the nearest provider to keep one of its controls in place on the screen while the rest moves.
/// The grid gives its controls to other sounds when the list changes, and that made the page jump by several
/// rows. The places of the tiles are known exactly, so nothing has to be kept in place.
/// </remarks>
internal sealed class UnanchoredArea : Decorator, IScrollAnchorProvider
{
    Control? IScrollAnchorProvider.CurrentAnchor => null;

    void IScrollAnchorProvider.RegisterAnchorCandidate(Control element)
    {
    }

    void IScrollAnchorProvider.UnregisterAnchorCandidate(Control element)
    {
    }
}
