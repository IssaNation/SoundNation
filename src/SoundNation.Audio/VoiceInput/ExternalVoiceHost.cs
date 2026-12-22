using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.VoiceInput;

/// <summary>
/// Starts and stops the external voice transport, one change after the other, and gives every start its
/// own link. Control side.
/// </summary>
internal sealed class ExternalVoiceHost
{
    private static readonly TimeSpan CallLimit = TimeSpan.FromSeconds(2);

    private readonly VoiceRouting _routing;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private Task _work = Task.CompletedTask;

    // Changed only by the work in progress.
    private IExternalVoiceTransport? _transport;
    private ExternalVoiceLink? _link;

    public ExternalVoiceHost(VoiceRouting routing, TimeProvider time)
    {
        _routing = routing;
        _time = time;
    }

    /// <summary>Gets what the transport last said about itself, or <see langword="null"/> without one.</summary>
    public ExternalVoiceLink.HealthReport? Health => Volatile.Read(ref _link)?.Health;

    /// <summary>Gets a value indicating whether every change has been made, for tests.</summary>
    public bool IsIdle
    {
        get
        {
            lock (_gate)
            {
                return _work.IsCompleted;
            }
        }
    }

    /// <summary>
    /// Makes <paramref name="transport"/> the running one, or stops the running one with <see langword="null"/>.
    /// </summary>
    /// <param name="transport">The transport to run.</param>
    /// <param name="restart">
    /// Whether to stop and start it even if it runs already, so that it gets a new link. Needed when a
    /// capture thread that would not end may still write to the old one.
    /// </param>
    /// <returns>A task that completes when the change is made. It does not fail.</returns>
    public Task SwitchAsync(IExternalVoiceTransport? transport, bool restart = false)
    {
        lock (_gate)
        {
            return _work = SwitchAfterAsync(_work, transport, restart);
        }
    }

    private async Task SwitchAfterAsync(Task previous, IExternalVoiceTransport? transport, bool restart)
    {
        await previous.ConfigureAwait(false);
        if (transport == _transport && !restart)
        {
            return;
        }

        if (_transport is { } old)
        {
            Publish(null);
            try
            {
                await TimeLimit.RunAsync(old.Disconnect, CallLimit, _time).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // It failed to stop; cutting its link off below is all that can be done about it.
            }

            _link?.Close();
        }

        _transport = transport;
        Volatile.Write(ref _link, null);
        if (transport is null)
        {
            return;
        }

        var link = new ExternalVoiceLink(_routing.Session, transport.ChunkFrames, transport.MaxLatency);
        Volatile.Write(ref _link, link);
        try
        {
            if (await TimeLimit.RunAsync(() => transport.Connect(link), CallLimit, _time).ConfigureAwait(false))
            {
                Publish(link);
                return;
            }

            link.ReportHealth(ExternalSourceHealth.Failed, "The voice changer did not start in time.");
        }
        catch (Exception exception)
        {
            link.ReportHealth(ExternalSourceHealth.Failed, exception.Message);
        }

        // Without a published link the voice bus reports the source as missing. It is silent.
        link.Close();
    }

    private void Publish(ExternalVoiceLink? link)
    {
        _routing.Link = link;
        _routing.Session.Begin(AudioClock.Now(_time));
    }
}
