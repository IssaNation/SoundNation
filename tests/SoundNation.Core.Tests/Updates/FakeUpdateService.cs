using System.Collections.Concurrent;
using SoundNation.Core.Updates;

namespace SoundNation.Core.Tests.Updates;

/// <summary>
/// An update service that never touches the network or starts an installer; it records what it is asked to do.
/// </summary>
internal sealed class FakeUpdateService : IUpdateService
{
    private readonly ConcurrentQueue<AvailableUpdate> _downloads = new();
    private readonly ConcurrentQueue<UpdateChannel> _checkedChannels = new();
    private readonly ConcurrentQueue<IReadOnlyList<string>> _startArguments = new();
    private int _applyOnExitCalls;
    private volatile AvailableUpdate? _pendingUpdate;

    public FakeUpdateService(string currentVersion = "0.0.1") => CurrentVersion = currentVersion;

    public string CurrentVersion { get; }

    public UpdateChannel Channel { get; set; }

    public string SourceDescription => "test feed";

    public AvailableUpdate? PendingUpdate
    {
        get => _pendingUpdate;
        set => _pendingUpdate = value;
    }

    /// <summary>
    /// Gets or sets what a check does; by default it finds nothing.
    /// </summary>
    public Func<CancellationToken, Task<AvailableUpdate?>> OnCheck { get; set; } = _ => Task.FromResult<AvailableUpdate?>(null);

    /// <summary>
    /// Gets or sets what a download does after it is recorded; by default it makes the update pending.
    /// </summary>
    public Func<AvailableUpdate, IProgress<int>?, CancellationToken, Task>? OnDownload { get; set; }

    public bool ApplyResult { get; set; } = true;

    public Exception? ApplyFailure { get; set; }

    public Exception? DiscardFailure { get; set; }

    public int CheckCalls => _checkedChannels.Count;

    public IReadOnlyList<UpdateChannel> CheckedChannels => [.. _checkedChannels];

    public IReadOnlyList<AvailableUpdate> Downloads => [.. _downloads];

    public int ApplyOnExitCalls => Volatile.Read(ref _applyOnExitCalls);

    public IReadOnlyList<IReadOnlyList<string>> ApplyThenStartCalls => [.. _startArguments];

    public FakeUpdateService WithUpdate(string version, bool isDowngrade = false)
    {
        OnCheck = _ => Task.FromResult<AvailableUpdate?>(new AvailableUpdate(version, isDowngrade));
        return this;
    }

    public Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken)
    {
        _checkedChannels.Enqueue(Channel);
        return OnCheck(cancellationToken);
    }

    public Task DownloadAsync(AvailableUpdate update, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        _downloads.Enqueue(update);
        return (OnDownload ?? MakePending)(update, progress, cancellationToken);
    }

    public void DiscardPending()
    {
        if (DiscardFailure is { } failure)
        {
            throw failure;
        }

        PendingUpdate = null;
    }

    public bool ApplyOnExit()
    {
        Interlocked.Increment(ref _applyOnExitCalls);
        return ApplyFailure is { } failure ? throw failure : ApplyResult;
    }

    public bool ApplyOnExitThenStart(IReadOnlyList<string> arguments)
    {
        _startArguments.Enqueue(arguments);
        return ApplyFailure is { } failure ? throw failure : ApplyResult;
    }

    private Task MakePending(AvailableUpdate update, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        PendingUpdate = update;
        return Task.CompletedTask;
    }
}
