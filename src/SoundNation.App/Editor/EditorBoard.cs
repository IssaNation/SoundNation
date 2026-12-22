using CommunityToolkit.Mvvm.ComponentModel;
using SoundNation.Core.Library;

namespace SoundNation.App.Editor;

/// <summary>
/// A board in the editor, and whether the sound is to be on it.
/// </summary>
internal sealed partial class EditorBoard : ObservableObject
{
    private readonly bool _wasOn;

    public EditorBoard(Board board, SoundId sound)
    {
        ArgumentNullException.ThrowIfNull(board);

        Id = board.Id;
        Name = board.Name;
        _wasOn = IsOn = board.Items.Any(item => item.Sound == sound);
    }

    public BoardId Id { get; }

    public string Name { get; }

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    /// <summary>Gets a value indicating whether the user changed it. Only then is the board touched.</summary>
    public bool IsChanged => IsOn != _wasOn;
}
