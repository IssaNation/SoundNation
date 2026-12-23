using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

/// <summary>
/// A settings store in memory, so tests never touch the user's settings file. It can be told to
/// fail, or to hold saves until released, to test error handling and ordering.
/// </summary>
internal sealed class InMemorySettingsStore(AppSettings? initial = null) : ISettingsStore
{
    private readonly List<AppSettings> _saved = [];

    public AppSettings Stored { get; private set; } = initial ?? new AppSettings();

    public IReadOnlyList<AppSettings> Saved => _saved;

    public Exception? FailWith { get; set; }

    public TaskCompletionSource? HoldSaves { get; set; }

    /// <summary>Gets or sets what to do after each save.</summary>
    public Action? AfterSave { get; set; }

    public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Stored);

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        if (HoldSaves is { } hold)
        {
            await hold.Task;
        }

        if (FailWith is { } failure)
        {
            throw failure;
        }

        lock (_saved)
        {
            _saved.Add(settings);
            Stored = settings;
        }

        AfterSave?.Invoke();
    }
}
