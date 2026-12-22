namespace SoundNation.Audio.Tests;

/// <summary>
/// An endpoint source whose behavior each test sets, standing in for Windows Core Audio.
/// </summary>
internal sealed class FakeEndpointSource : IAudioEndpointSource
{
    private Action? _onChanged;
    private volatile bool _isDisposed;

    public Func<IReadOnlyList<AudioDeviceInfo>> GetEndpoints { get; set; } = static () => [];

    /// <summary>
    /// Runs first when the source is disposed, for example to wait as unregistering from Windows can.
    /// </summary>
    public Action? Disposing { get; set; }

    public bool IsDisposed => _isDisposed;

    public bool IsWatching => _onChanged is not null;

    public IReadOnlyList<AudioDeviceInfo> GetActiveEndpoints() => GetEndpoints();

    public void StartWatching(Action onChanged) => _onChanged = onChanged;

    public void RaiseChanged() => _onChanged?.Invoke();

    public void Dispose()
    {
        Disposing?.Invoke();
        _isDisposed = true;
    }
}
