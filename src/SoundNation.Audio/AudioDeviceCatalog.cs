using System.Runtime.InteropServices;

namespace SoundNation.Audio;

/// <summary>
/// Lists this PC's audio endpoints through WASAPI. Read-only: it never opens a stream and never
/// changes a device or a Windows setting.
/// </summary>
/// <remarks>
/// Change notifications start with the first successful <see cref="Enumerate"/>. When the Windows
/// audio service is missing (as on CI machines) <see cref="Enumerate"/> returns an empty list and
/// tries again on its next call, so a service that starts later is picked up.
/// </remarks>
public sealed class AudioDeviceCatalog : IAudioDeviceCatalog, IDisposable
{
    private readonly Func<IAudioEndpointSource> _createSource;
    private readonly Lock _gate = new();
    private IAudioEndpointSource? _source;
    private bool _disposed;

    /// <summary>
    /// Creates a catalog backed by the Windows Core Audio device API.
    /// </summary>
    public AudioDeviceCatalog()
        : this(static () => new WasapiEndpointSource())
    {
    }

    internal AudioDeviceCatalog(Func<IAudioEndpointSource> createSource)
    {
        _createSource = createSource;
    }

    /// <inheritdoc/>
    public event EventHandler? DevicesChanged;

    /// <inheritdoc/>
    public IReadOnlyList<AudioDeviceInfo> Enumerate() => TryEnumerate() ?? [];

    /// <inheritdoc/>
    public IReadOnlyList<AudioDeviceInfo>? TryEnumerate()
    {
        // A second time only if what failed was from before: after the audio service restarts, objects obtained from the old one keep
        // failing. The new ones also raise the events from then on.
        return TryEnumerate(out var isOld) ?? (isOld ? TryEnumerate(out _) : null);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        IAudioEndpointSource? source;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            source = _source;
            _source = null;
        }

        // Disposed outside the lock: unregistering waits for a notification that is being
        // delivered, and that notification must not wait for the lock.
        source?.Dispose();
    }

    private IReadOnlyList<AudioDeviceInfo>? TryEnumerate(out bool isOld)
    {
        IAudioEndpointSource? dropped = null;
        isOld = false;
        try
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                isOld = _source is not null;
                try
                {
                    if (_source is null)
                    {
                        var source = _createSource();
                        dropped = source;
                        source.StartWatching(OnEndpointsChanged);
                        _source = source;
                        dropped = null;
                    }

                    return _source.GetActiveEndpoints();
                }
                catch (Exception exception) when (IsAudioServiceUnavailable(exception))
                {
                    // Drop the source so the next call starts from scratch.
                    dropped ??= _source;
                    _source = null;
                    return null;
                }
            }
        }
        finally
        {
            // On another thread: unregistering waits for a notification that is being delivered, and
            // this call may come from the handler of that very notification.
            if (dropped is not null)
            {
                _ = Task.Run(dropped.Dispose);
            }
        }
    }

    // COMException covers HRESULTs from Core Audio (service not running, class not registered,
    // device invalidated). Access denied and "no such interface" surface as their own types.
    private static bool IsAudioServiceUnavailable(Exception exception) =>
        exception is COMException or UnauthorizedAccessException or InvalidCastException;

    private void OnEndpointsChanged() => DevicesChanged?.Invoke(this, EventArgs.Empty);
}
