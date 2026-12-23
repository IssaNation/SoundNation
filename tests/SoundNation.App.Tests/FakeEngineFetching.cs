using SoundNation.App.VoiceChanging;
using SoundNation.Core.VoiceChanging.Fetching;
using SoundNation.Platform.Windows.Graphics;

namespace SoundNation.App.Tests;

/// <summary>
/// Fetches no engine: it notes what it is told, and the test says what becomes of it.
/// </summary>
/// <param name="changer">Forgets the engine when that is deleted.</param>
internal sealed class FakeEngineFetching(FakeVoiceChanging changer) : IEngineFetching
{
    public const string UsualHome = @"C:\Data\SoundNation\VoiceEngine";

    public event EventHandler? Changed;

    public FetchState State { get; private set; }

    public FetchProblem Problem { get; private set; }

    public InstallProgress Progress { get; private set; }

    public TimeSpan? TimeLeft { get; private set; }

    public bool IsOwn { get; set; }

    /// <summary>Gets what was asked of it.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>Gets or sets what it finds out about a folder and the graphics card.</summary>
    public Func<string?, Task<EngineOffer>> Look { get; set; } = folder => Task.FromResult(Offer(folder));

    /// <summary>Gets or sets a value indicating whether something stays when it deletes.</summary>
    public bool LeavesSomething { get; set; }

    public static EngineOffer Offer(string? folder, PlaceProblem problem = PlaceProblem.None, NvidiaCheck card = NvidiaCheck.Suitable, long? free = 120L << 30) =>
        new(new(folder is null ? UsualHome : Path.Combine(folder, "SoundNation voice engine"), problem, 8L << 30, free), card);

    /// <summary>
    /// Goes to a state.
    /// </summary>
    public void Show(FetchState state, InstallProgress progress = default, TimeSpan? left = null, FetchProblem problem = FetchProblem.None)
    {
        (State, Progress, TimeLeft, Problem) = (state, progress, left, problem);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public Task<EngineOffer> LookAsync(string? folder)
    {
        Calls.Add($"Look {folder}".TrimEnd());
        return Look(folder);
    }

    public void Start(string home)
    {
        Calls.Add($"Start {home}");
        Show(FetchState.Running, new(InstallStep.Downloading, 0, EngineList.Current.DownloadBytes));
    }

    public void Continue()
    {
        Calls.Add("Continue");
        Show(FetchState.Running, Progress);
    }

    public void Pause()
    {
        Calls.Add("Pause");
        Show(FetchState.Paused, Progress);
    }

    public async Task<bool> DeleteAsync()
    {
        Calls.Add("Delete");
        if (IsOwn)
        {
            await changer.RemoveEngineAsync();
            IsOwn = false;
        }

        Show(LeavesSomething ? FetchState.Paused : FetchState.None, LeavesSomething ? new(InstallStep.Downloading, 0, EngineList.Current.DownloadBytes) : default);
        return !LeavesSomething;
    }
}
