using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace SoundNation.App.Editor;

/// <summary>
/// One of the two handles in <see cref="WaveformEditor"/>: a grip on the side of the line that is cut off. The arrow keys
/// move it. The line and the pointer are the picture's business.
/// </summary>
internal sealed class TrimHandle : Control
{
    /// <summary>The width, all of it on the side that is cut off.</summary>
    public const double Thickness = 12;

    /// <summary>The room above it in the picture, where the knobs of the fades are.</summary>
    public const double RoomAbove = 18;

    private const double GripHeight = 40;

    static TrimHandle()
    {
        FocusableProperty.OverrideDefaultValue<TrimHandle>(true);
    }

    public TrimHandle(bool isEnd) => IsEnd = isEnd;

    /// <summary>Gets a value indicating whether this is the end of the part, not its start.</summary>
    public bool IsEnd { get; }

    /// <summary>Gets or sets what this changes.</summary>
    public TrimViewModel? Trim { get; set; }

    public double Value => (IsEnd ? Trim?.End : Trim?.Start) ?? 0;

    public double Minimum => IsEnd ? Trim?.MinEnd ?? 0 : 0;

    public double Maximum => (IsEnd ? Trim?.Length : Trim?.MaxStart) ?? 0;

    /// <summary>Moves it as near to a time as possible.</summary>
    public void MoveTo(double seconds)
    {
        if (IsEnd)
        {
            Trim?.MoveEnd(seconds);
        }
        else
        {
            Trim?.MoveStart(seconds);
        }
    }

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;

        // In the middle of the picture.
        var grip = new Rect(IsEnd ? 0 : 2, (size.Height - RoomAbove - GripHeight) / 2, size.Width - 2, GripHeight);
        context.DrawRectangle(
            WaveformEditor.FindBrush(this, WaveformEditor.PartBrush),
            null,
            new RoundedRect(grip, IsEnd ? new CornerRadius(0, 4, 4, 0) : new(4, 0, 0, 4)));
        context.FillRectangle(
            WaveformEditor.FindBrush(this, WaveformEditor.BackBrush),
            new(grip.Center.X - 1, grip.Center.Y - 7, 2, 14));
    }

    /// <summary>
    /// Shows the value as it is now, also to screen readers.
    /// </summary>
    /// <param name="before">The value until now.</param>
    public void Refresh(double before)
    {
        if (before != Value && ControlAutomationPeer.FromElement(this) is TrimHandleAutomationPeer peer)
        {
            peer.RaiseValueChanged(before);
        }
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var step = e.KeyModifiers switch
        {
            KeyModifiers.None => 0.01,
            KeyModifiers.Shift => 0.1,
            KeyModifiers.Control => 1,
            _ => 0,
        };
        double? target = e.Key switch
        {
            _ when e.Handled || step == 0 => null,
            Key.Left or Key.Down => Value - step,
            Key.Right or Key.Up => Value + step,
            Key.Home => Minimum,
            Key.End => Maximum,
            _ => null,
        };
        if (target is { } seconds)
        {
            e.Handled = true;
            MoveTo(seconds);
        }
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new TrimHandleAutomationPeer(this);
}
