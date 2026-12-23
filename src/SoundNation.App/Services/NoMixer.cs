using SoundNation.Core.Mixer;

namespace SoundNation.App.Services;

/// <summary>
/// A mixer that has no apps and does nothing.
/// </summary>
internal sealed class NoMixer : IMixer
{
    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public MixerState State => MixerState.Empty;

    public void SetChannel(MixerChannel channel, MixLevel mix)
    {
    }

    public void SaveSliders()
    {
    }

    public void SetBalance(int balance)
    {
    }

    public void SetAllMuted(bool isMuted)
    {
    }

    public void SetApp(string key, MixLevel mix)
    {
    }

    public void Move(string key, MixerChannel channel)
    {
    }

    public void SetLeftAlone(string key, bool isLeftAlone)
    {
    }

    public void SetDevice(string key, string? deviceId)
    {
    }

    public Task LookAtDeviceAsync(string? key) => Task.CompletedTask;

    public Task<bool> KeepDeviceAsync(string program) => Task.FromResult(true);

    public Task<bool> RestoreAsync() => Task.FromResult(true);

    public IDisposable WatchMeters(Action<MixerMeters> receive) => new Nothing();

    private sealed class Nothing : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
