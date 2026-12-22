namespace SoundNation.Audio.Wasapi;

/// <summary>
/// Counts the calls that are inside something shared, so that it is released only after the last one has
/// left. A call that never returns keeps it for good, which is better than pulling it away from under it.
/// </summary>
/// <param name="release">Releases it. Called once, by the thread that gives it up or by the last call to leave.</param>
internal sealed class SharedUse(Action release)
{
    private readonly Lock _gate = new();
    private int _inside;
    private bool _givenUp;

    /// <summary>Begins a call. Not after <see cref="GiveUp"/>.</summary>
    public void Enter()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_givenUp, this);
            _inside++;
        }
    }

    /// <summary>Ends a call.</summary>
    public void Leave()
    {
        lock (_gate)
        {
            if (--_inside > 0 || !_givenUp)
            {
                return;
            }
        }

        release();
    }

    /// <summary>Releases it now, or as soon as nobody is inside.</summary>
    public void GiveUp()
    {
        lock (_gate)
        {
            if (_givenUp)
            {
                return;
            }

            _givenUp = true;
            if (_inside > 0)
            {
                return;
            }
        }

        release();
    }
}
