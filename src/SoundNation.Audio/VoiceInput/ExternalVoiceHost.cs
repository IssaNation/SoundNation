using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.VoiceInput;

/// <summary>
/// Starts and stops the external voice transport, one change after the other, and gives every start its
/// own link. Control side.
/// </summary>
/// <remarks>
/// The transport is other people's code: it can hang and fail anywhere, also in a property. So all of it
/// runs on the pool, within a time limit and under no lock, and what it declares is read only once.
/// </remarks>
internal sealed class ExternalVoiceHost
{
    private const int MaxChunkFrames = VoiceBlockFormat.SampleRate / 2;

    private static readonly TimeSpan MaxLatency = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan CallLimit = TimeSpan.FromSeconds(2);

    private readonly VoiceRouting _routing;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();

    // Under _gate. The link in the routing is put there and taken away under it too.
    private Task _work = Task.CompletedTask;
    private IExternalVoiceTransport? _wanted;
    private int _wantedEpoch;

    // Changed only by the work in progress.
    private IExternalVoiceTransport? _transport;
    private Timing? _timing;
    private ExternalVoiceLink? _link;
    private ExternalVoiceLink.HealthReport? _withoutLink;

    public ExternalVoiceHost(VoiceRouting routing, TimeProvider time)
    {
        _routing = routing;
        _time = time;
    }

    /// <summary>Gets what the transport last said about itself, or <see langword="null"/> without one.</summary>
    public ExternalVoiceLink.HealthReport? Health => Volatile.Read(ref _link)?.Health ?? Volatile.Read(ref _withoutLink);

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
    /// The one before it is cut off from the voice before this returns, however long it takes to stop.
    /// </summary>
    /// <param name="transport">The transport to run.</param>
    /// <param name="epoch">
    /// Which capture threads may use its link; see <see cref="ExternalVoiceLink.Epoch"/>. With another one
    /// than before, the transport is stopped and started, so that it gets a new link.
    /// </param>
    /// <returns>A task that completes when the change is made. It does not fail.</returns>
    public Task SwitchAsync(IExternalVoiceTransport? transport, int epoch)
    {
        lock (_gate)
        {
            if (transport == _wanted && (transport is null || epoch == _wantedEpoch))
            {
                return _work;
            }

            _wanted = transport;
            _wantedEpoch = epoch;
            if (_routing.Link is not null)
            {
                Publish(null);
            }

            return _work = SwitchAfterAsync(_work, transport, epoch);
        }
    }

    private async Task SwitchAfterAsync(Task previous, IExternalVoiceTransport? transport, int epoch)
    {
        await previous.ConfigureAwait(false);
        if (_link is { } oldLink)
        {
            // If it fails to stop, cutting its link off is all that can be done about it.
            var old = _transport!;
            await CallAsync(() => old.Disconnect()).ConfigureAwait(false);
            await CallAsync(oldLink.Close).ConfigureAwait(false);
        }

        if (transport != _transport)
        {
            _transport = transport;
            _timing = null;
        }

        Volatile.Write(ref _withoutLink, transport is null ? null : new(ExternalSourceHealth.Starting, null));
        Volatile.Write(ref _link, null);
        if (transport is null)
        {
            return;
        }

        if (_timing is null)
        {
            Timing? timing = null;
            var problem = await CallAsync(() => timing = new Timing(transport.ChunkFrames, transport.MaxLatency)).ConfigureAwait(false);
            if ((problem ?? timing!.Problem) is { } wrong)
            {
                Volatile.Write(ref _withoutLink, new(ExternalSourceHealth.Failed, wrong));
                return;
            }

            _timing = timing;
        }

        var link = new ExternalVoiceLink(_routing.Session, epoch, _timing!.ChunkFrames, _timing.MaxLatency);
        Volatile.Write(ref _link, link);
        if (await CallAsync(() => transport.Connect(link)).ConfigureAwait(false) is { } failure)
        {
            // Without a published link the voice bus reports the source as missing. It is silent.
            link.ReportHealth(ExternalSourceHealth.Failed, failure);
            await CallAsync(link.Close).ConfigureAwait(false);
            return;
        }

        lock (_gate)
        {
            // If something else is wanted by now, that change comes next and stops this one again.
            if (_wanted == transport && _wantedEpoch == epoch)
            {
                Publish(link);
            }
        }
    }

    // Runs the transport's code, or code that touches what the transport was given and may have broken.
    // Returns what went wrong, or null.
    private async Task<string?> CallAsync(Action call)
    {
        try
        {
            var (completed, problem) = await TimeLimit.RunAsync(
                () =>
                {
                    try
                    {
                        call();
                        return null;
                    }
                    catch (Exception exception)
                    {
                        // An exception of its own can fail or hang as well when it is asked for its message.
                        return exception.Message ?? string.Empty;
                    }
                },
                CallLimit,
                _time).ConfigureAwait(false);
            return completed ? problem : "The voice changer did not answer in time.";
        }
        catch (Exception)
        {
            return "The voice changer failed.";
        }
    }

    // Under _gate, so that a link that was cut off cannot come back.
    private void Publish(ExternalVoiceLink? link)
    {
        _routing.Link = link;
        _routing.Session.Begin(AudioClock.Now(_time));
    }

    private sealed record Timing(int ChunkFrames, TimeSpan MaxLatency)
    {
        public string? Problem => this switch
        {
            _ when ChunkFrames is < VoiceBlockFormat.FrameCount or > MaxChunkFrames || ChunkFrames % VoiceBlockFormat.FrameCount != 0 =>
                $"The voice changer's chunk must be a multiple of {VoiceBlockFormat.FrameCount} samples, up to {MaxChunkFrames}; it is {ChunkFrames}.",
            _ when MaxLatency <= TimeSpan.Zero || MaxLatency > ExternalVoiceHost.MaxLatency =>
                "The voice changer's latency must be above zero and at most one second.",
            _ when MaxLatency < AudioEngineFormat.ToDuration(ChunkFrames) =>
                "The voice changer's latency includes collecting a chunk, so it cannot be shorter than one.",
            _ => null,
        };
    }
}
