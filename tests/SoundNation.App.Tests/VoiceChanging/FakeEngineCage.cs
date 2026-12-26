using SoundNation.App.VoiceChanging;
using SoundNation.Audio.Tests.Fakes;
using SoundNation.Core.Workers;

namespace SoundNation.App.Tests.VoiceChanging;

/// <summary>
/// Runs a stand-in for the engine, and notes what is asked of it.
/// </summary>
internal sealed class FakeEngineCage : IEngineCage
{
    private readonly Lock _gate = new();
    private readonly List<string> _calls = [];
    private readonly List<FakeVoiceHelper> _helpers = [];

    /// <summary>Gets or sets what makes the process for each start.</summary>
    public Func<FakeVoiceHelper> Helper { get; set; } = () => new();

    /// <summary>Gets or sets what goes wrong at a start.</summary>
    public EngineException? StartFailure { get; set; }

    /// <summary>Gets or sets what goes wrong when a folder is opened.</summary>
    public EngineException? OpenFailure { get; set; }

    /// <summary>Gets what holds up the opening of a folder.</summary>
    public ManualResetEventSlim MayOpen { get; } = new(true);

    /// <summary>Gets what holds up the closing of a folder.</summary>
    public ManualResetEventSlim MayClose { get; } = new(true);

    /// <summary>Gets what was asked, in order.</summary>
    public string[] Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>Gets the processes that were started.</summary>
    public FakeVoiceHelper[] Helpers
    {
        get
        {
            lock (_gate)
            {
                return [.. _helpers];
            }
        }
    }

    public void Open(string engine)
    {
        MayOpen.Wait();
        if (OpenFailure is not null)
        {
            throw OpenFailure;
        }

        Note($"open {engine}");
    }

    public void Close(string engine)
    {
        MayClose.Wait();
        Note($"close {engine}");
    }

    public void Delete() => Note("delete");

    public IWorkerProcess Start(string engine)
    {
        lock (_gate)
        {
            _calls.Add($"start {engine}");
            if (StartFailure is not null)
            {
                throw StartFailure;
            }

            var helper = Helper();
            _helpers.Add(helper);
            return helper.Process;
        }
    }

    // With whether every process that was started had ended.
    private void Note(string call)
    {
        lock (_gate)
        {
            _calls.Add(_helpers.TrueForAll(helper => helper.Process.IsDisposed) ? call : $"{call} while a process runs");
        }
    }
}
