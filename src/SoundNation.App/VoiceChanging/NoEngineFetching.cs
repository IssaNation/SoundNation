using SoundNation.Core.VoiceChanging.Fetching;
using SoundNation.Platform.Windows.Graphics;

namespace SoundNation.App.VoiceChanging;

/// <summary>
/// Fetches nothing.
/// </summary>
internal sealed class NoEngineFetching : IEngineFetching
{
    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public FetchState State => FetchState.None;

    public FetchProblem Problem => FetchProblem.None;

    public InstallProgress Progress => default;

    public TimeSpan? TimeLeft => null;

    public bool IsOwn => false;

    public Task<EngineOffer> LookAsync(string? folder) => Task.FromResult(new EngineOffer(new(folder ?? string.Empty, PlaceProblem.NotOnThisPC, 0, null), NvidiaCheck.None));

    public void Start(string home)
    {
    }

    public void Continue()
    {
    }

    public void Pause()
    {
    }

    public Task<bool> DeleteAsync() => Task.FromResult(true);
}
