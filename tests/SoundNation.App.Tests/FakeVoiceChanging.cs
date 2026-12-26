using System.Collections.Immutable;
using SoundNation.App.VoiceChanging;
using SoundNation.Core.VoiceChanging;

namespace SoundNation.App.Tests;

/// <summary>
/// A voice changer without an engine behind it: it does what it is told at once, and the test says what becomes of it.
/// </summary>
internal sealed class FakeVoiceChanging : IVoiceChanging
{
    public static readonly StoredVoice Mia =
        new("mia", "Mia", @"C:\Voices\mia.pth", @"C:\Voices\mia.index", new(12, 2, 0.75, 0.25)) { Bytes = 130L << 20 };

    public static readonly StoredVoice Robot = new("robot", "Robot", @"C:\Voices\robot.pth", null, VoiceTuning.Default) { Bytes = 55L << 20 };

    private EventHandler<VoiceCue>? _cue;

    public event EventHandler? Changed;

    public event EventHandler<VoiceCue>? Cue
    {
        add => _cue += value;
        remove => _cue -= value;
    }

    public VoiceChangingState State { get; private set; }

    public VoiceChangingProblem Problem { get; private set; }

    public bool HasGaps { get; private set; }

    public bool IsOn { get; private set; }

    public bool CanBeOn => EngineFolder is not null && Voice is not null;

    public string? EngineFolder { get; private set; }

    public ImmutableArray<StoredVoice> Voices { get; private set; } = [];

    public StoredVoice? Voice { get; private set; }

    public VoiceTuning Tuning { get; private set; } = VoiceTuning.Default;

    public bool HasShortDelay { get; private set; }

    public bool KeepsReady { get; private set; }

    /// <summary>Gets what was asked of it, except to tune.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>Gets how often it was tuned.</summary>
    public int Tunings { get; private set; }

    /// <summary>Gets or sets a value indicating whether engines, names and voices are refused.</summary>
    public bool Refuses { get; set; }

    /// <summary>Gets the voices that were added, as the user wants them.</summary>
    public ImmutableArray<NewVoice> Added { get; private set; } = [];

    /// <summary>Gets or sets what goes on while voices are copied, and how many of them could be.</summary>
    public Func<ImmutableArray<NewVoice>, IProgress<double>?, CancellationToken, Task<int>>? Copy { get; set; }

    /// <summary>
    /// Goes to a state. From <see cref="VoiceChangingState.NoVoice"/> on it has an engine, and beyond that a voice too, the first one.
    /// </summary>
    public void Show(VoiceChangingState state, VoiceChangingProblem problem = VoiceChangingProblem.None, bool? isOn = null)
    {
        (State, Problem) = (state, problem);
        if (state >= VoiceChangingState.NoVoice)
        {
            EngineFolder ??= @"D:\Programs\Voices and more\Retrieval-based-Voice-Conversion-WebUI\RVC1006Nvidia";
        }

        if (state > VoiceChangingState.NoVoice && Voice is null)
        {
            Voices = [Mia, Robot];
            (Voice, Tuning) = (Mia, Mia.Tuning);
        }

        IsOn = isOn ?? state is VoiceChangingState.Starting or VoiceChangingState.Loading or VoiceChangingState.Ready or VoiceChangingState.Failed;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Loses parts of the voice, or does not any more.</summary>
    public void Lose(bool hasGaps)
    {
        HasGaps = hasGaps;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Has these voices, and none of them chosen.</summary>
    public void Have(params ImmutableArray<StoredVoice> voices)
    {
        (Voices, Voice) = (voices, null);
        Show(VoiceChangingState.NoVoice);
    }

    /// <summary>Tells what the user has to know.</summary>
    public void Raise(VoiceCue cue) => _cue?.Invoke(this, cue);

    public void SetOn(bool on)
    {
        Calls.Add(on ? "On" : "Off");
        if (!on || CanBeOn)
        {
            Show(on ? VoiceChangingState.Starting : State is VoiceChangingState.Starting or VoiceChangingState.Loading or VoiceChangingState.Ready or VoiceChangingState.Failed ? VoiceChangingState.Off : State, isOn: on);
        }
    }

    public void Retry()
    {
        Calls.Add("Retry");
        Show(VoiceChangingState.Starting);
    }

    public Task<bool> UseEngineAsync(string folder)
    {
        Calls.Add($"Use {folder}");
        if (!Refuses)
        {
            EngineFolder = folder;
            Show(Voice is null ? VoiceChangingState.NoVoice : VoiceChangingState.Off);
        }

        return Task.FromResult(!Refuses);
    }

    public Task RemoveEngineAsync()
    {
        Calls.Add("Remove engine");
        EngineFolder = null;
        Show(VoiceChangingState.NoEngine);
        return Task.CompletedTask;
    }

    public void Choose(string id)
    {
        Calls.Add($"Choose {id}");
        Voice = Voices.Single(voice => voice.Id == id);
        Tuning = Voice.Tuning.Clamp();
        Show(State == VoiceChangingState.NoVoice ? VoiceChangingState.Off : State, Problem, IsOn);
    }

    public void Tune(VoiceTuning tuning)
    {
        Tunings++;
        Tuning = tuning;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task<int> AddAsync(ImmutableArray<NewVoice> voices, IProgress<double>? progress, CancellationToken cancellation)
    {
        Added = voices;
        var count = Copy is null ? voices.Length : await Copy(voices, progress, cancellation);
        var added = voices.Take(count).Select((voice, index) => new StoredVoice($"new-{index}", voice.Name, voice.Model, voice.Index, voice.Tuning) { Origin = voice.Origin, Bytes = voice.Bytes });
        Voices = [.. Voices.Concat(added).OrderBy(voice => voice.Name, StringComparer.Ordinal)];
        if (Voice is null && !Voices.IsEmpty)
        {
            Choose(Voices[0].Id);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return count;
    }

    public bool Rename(string id, string name)
    {
        Calls.Add($"Rename {id}");
        if (!Refuses)
        {
            var renamed = Voices.Single(voice => voice.Id == id) with { Name = name };
            Voices = [.. Voices.Select(voice => voice.Id == id ? renamed : voice)];
            Voice = Voice?.Id == id ? renamed : Voice;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return !Refuses;
    }

    public Task<bool> RemoveAsync(string id)
    {
        Calls.Add($"Remove {id}");
        if (!Refuses)
        {
            Have(Voices.RemoveAll(voice => voice.Id == id));
        }

        return Task.FromResult(!Refuses);
    }

    public void SetShortDelay(bool isShort)
    {
        Calls.Add(isShort ? "Short" : "Long");
        HasShortDelay = isShort;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetKeepsReady(bool keeps)
    {
        Calls.Add(keeps ? "Keep" : "Let go");
        KeepsReady = keeps;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
