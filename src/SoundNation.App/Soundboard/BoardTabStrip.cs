using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace SoundNation.App.Soundboard;

/// <summary>
/// The tabs. Unlike in other tab strips none may be selected, which is so while the page shows the results of a search.
/// </summary>
internal sealed class BoardTabStrip : TabStrip
{
    public BoardTabStrip() => SelectionMode = SelectionMode.Single;

    /// <inheritdoc/>
    protected override Type StyleKeyOverride => typeof(TabStrip);
}
