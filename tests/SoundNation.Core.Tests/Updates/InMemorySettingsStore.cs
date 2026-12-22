using SoundNation.Core.Settings;

namespace SoundNation.Core.Tests.Updates;

/// <summary>
/// A settings store in memory. It uses the interface's default <see cref="ISettingsStore.UpdateAsync"/>.
/// </summary>
internal sealed class InMemorySettingsStore : ISettingsStore
{
    private readonly Lock _gate = new();
    private AppSettings _settings;
    private int _saves;

    public InMemorySettingsStore(AppSettings? settings = null) => _settings = settings ?? new AppSettings();

    public AppSettings Current
    {
        get
        {
            lock (_gate)
            {
                return _settings;
            }
        }

        set
        {
            lock (_gate)
            {
                _settings = value;
            }
        }
    }

    public int Saves => Volatile.Read(ref _saves);

    /// <summary>
    /// Gets or sets an exception every save throws, to simulate a settings file another program holds open.
    /// </summary>
    public Exception? SaveFailure { get; set; }

    /// <summary>
    /// Gets or sets what happens during every save that works.
    /// </summary>
    public Action? OnSave { get; set; }

    public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        if (SaveFailure is { } failure)
        {
            return Task.FromException(failure);
        }

        Current = settings;
        OnSave?.Invoke();
        Interlocked.Increment(ref _saves);
        return Task.CompletedTask;
    }
}
