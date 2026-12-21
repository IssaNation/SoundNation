namespace SoundNation.Audio.Tests;

/// <summary>
/// An endpoint source whose behavior each test sets, standing in for Windows Core Audio.
/// </summary>
internal sealed class FakeEndpointSource : IAudioEndpointSource
{
    private Action? _onChanged;

    public Func<IReadOnlyList<AudioDeviceInfo>> GetEndpoints { get; set; } = static () => [];

    public bool IsDisposed { get; private set; }

    public bool IsWatching => _onChanged is not null;

    public IReadOnlyList<AudioDeviceInfo> GetActiveEndpoints() => GetEndpoints();

    public void StartWatching(Action onChanged) => _onChanged = onChanged;

    public void RaiseChanged() => _onChanged?.Invoke();

    public void Dispose() => IsDisposed = true;
}
