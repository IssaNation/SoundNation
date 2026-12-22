using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace SoundNation.App.Controls;

/// <summary>
/// Marks a text that a screen reader says when it changes, wherever the user is: <c>LiveText.IsOn="True"</c>. What is
/// there when a page opens is not said, only what comes or changes after that. One that is hidden while there is
/// nothing to say has to be empty then.
/// </summary>
/// <remarks>
/// Avalonia's own live regions reach a screen reader only from a control that it has looked at before. A message that
/// was hidden until now is not one of them, so it stays silent. This raises <see cref="SaidEvent"/> instead, which the
/// window passes on to Windows.
/// </remarks>
internal static class LiveText
{
    /// <summary>Defines whether changes of a text are said.</summary>
    public static readonly AttachedProperty<bool> IsOnProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, bool>("IsOn", typeof(LiveText));

    /// <summary>Defines the event that carries what is to be said up to the window.</summary>
    public static readonly RoutedEvent<SaidEventArgs> SaidEvent =
        RoutedEvent.Register<SaidEventArgs>("Said", RoutingStrategies.Bubble, typeof(LiveText));

    /// <summary>
    /// Defines whether a text changes with each key that is typed. It is said once the user pauses then.
    /// </summary>
    public static readonly AttachedProperty<bool> FollowsTypingProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, bool>("FollowsTyping", typeof(LiveText));

    private static readonly AttachedProperty<Watcher?> WatcherProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, Watcher?>("Watcher", typeof(LiveText));

    static LiveText() => IsOnProperty.Changed.AddClassHandler<TextBlock>((block, _) =>
    {
        if (GetIsOn(block) && block.GetValue(WatcherProperty) is null)
        {
            block.SetValue(WatcherProperty, new Watcher(block));
        }
    });

    public static bool GetIsOn(TextBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.GetValue(IsOnProperty);
    }

    public static void SetIsOn(TextBlock block, bool value)
    {
        ArgumentNullException.ThrowIfNull(block);
        block.SetValue(IsOnProperty, value);
    }

    public static bool GetFollowsTyping(TextBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.GetValue(FollowsTypingProperty);
    }

    public static void SetFollowsTyping(TextBlock block, bool value)
    {
        ArgumentNullException.ThrowIfNull(block);
        block.SetValue(FollowsTypingProperty, value);
    }

    /// <summary>
    /// Says something that no text shows, or that is new as a whole.
    /// </summary>
    /// <param name="source">The control it is about.</param>
    /// <param name="text">What to say.</param>
    public static void Say(Interactive source, string text)
    {
        ArgumentNullException.ThrowIfNull(source);
        source.RaiseEvent(new SaidEventArgs(text));
    }

    /// <summary>What is to be said.</summary>
    /// <param name="text">The text.</param>
    internal sealed class SaidEventArgs(string text) : RoutedEventArgs(SaidEvent)
    {
        public string Text { get; } = text;
    }

    // What one text said last, or showed when it came.
    private sealed class Watcher
    {
        private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(700);

        private readonly TextBlock _block;
        private DispatcherTimer? _typing;
        private object? _context;
        private string? _known;
        private bool _isWaiting;

        public Watcher(TextBlock block)
        {
            _block = block;
            block.PropertyChanged += (_, e) =>
            {
                if (e.Property == TextBlock.TextProperty)
                {
                    LookSoon();
                }
            };
            block.AttachedToVisualTree += (_, _) => Learn();
            Learn();
        }

        private void Learn() => (_context, _known) = (_block.DataContext, _block.IsEffectivelyVisible ? _block.Text : null);

        // Once everything that changes together has changed.
        private void LookSoon()
        {
            if (GetFollowsTyping(_block))
            {
                _typing ??= new(TypingPause, DispatcherPriority.Background, (_, _) => Look());
                _typing.Stop();
                _typing.Start();
            }
            else if (!_isWaiting && _block.IsAttachedToVisualTree())
            {
                _isWaiting = true;
                Dispatcher.UIThread.Post(Look, DispatcherPriority.Background);
            }
        }

        private void Look()
        {
            _isWaiting = false;
            _typing?.Stop();

            // The window comes back from the notification area with all that it showed before. Or it is a row of a list
            // that shows something else now.
            if (TopLevel.GetTopLevel(_block) is not { IsVisible: true } || _context != _block.DataContext || !_block.IsEffectivelyVisible)
            {
                Learn();
                return;
            }

            if (_block.Text is { Length: > 0 } text && text != _known && GetIsOn(_block))
            {
                Say(_block, text);
            }

            _known = _block.Text;
        }
    }
}
