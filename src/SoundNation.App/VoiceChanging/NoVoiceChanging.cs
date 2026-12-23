using System.Collections.Immutable;
using SoundNation.Core.VoiceChanging;

namespace SoundNation.App.VoiceChanging;

/// <summary>
/// A voice changer that has no engine and does nothing.
/// </summary>
internal sealed class NoVoiceChanging : IVoiceChanging
{
    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public event EventHandler<VoiceCue>? Cue
    {
        add { }
        remove { }
    }

    public VoiceChangingState State => VoiceChangingState.NoEngine;

    public VoiceChangingProblem Problem => VoiceChangingProblem.None;

    public bool HasGaps => false;

    public bool IsOn => false;

    public bool CanBeOn => false;

    public string? EngineFolder => null;

    public ImmutableArray<StoredVoice> Voices => [];

    public StoredVoice? Voice => null;

    public VoiceTuning Tuning => VoiceTuning.Default;

    public bool HasShortDelay => false;

    public bool KeepsReady => false;

    public void SetOn(bool on)
    {
    }

    public void Retry()
    {
    }

    public Task<bool> UseEngineAsync(string folder) => Task.FromResult(false);

    public Task RemoveEngineAsync() => Task.CompletedTask;

    public void Choose(string id)
    {
    }

    public void Tune(VoiceTuning tuning)
    {
    }

    public Task<int> AddAsync(ImmutableArray<NewVoice> voices, IProgress<double>? progress, CancellationToken cancellation) => Task.FromResult(0);

    public bool Rename(string id, string name) => false;

    public Task<bool> RemoveAsync(string id) => Task.FromResult(false);

    public void SetShortDelay(bool isShort)
    {
    }

    public void SetKeepsReady(bool keeps)
    {
    }
}
