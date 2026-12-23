using System.Collections.Immutable;
using SoundNation.Core.VoiceChanging;

namespace SoundNation.App.VoiceChanging;

/// <summary>
/// The voice changer: its engine, the voices, and whether the user speaks with one of them.
/// </summary>
/// <remarks>
/// <para>On the UI thread only. While it <see cref="IsOn"/>, the real voice is never heard, whatever the <see cref="State"/> is.</para>
/// <para>It is only heard while the microphone is on; see <see cref="Services.AudioControl.IsMicrophoneOn"/>. While that is off, nothing is
/// loaded either.</para>
/// </remarks>
internal interface IVoiceChanging
{
    /// <summary>Raised after anything here has changed.</summary>
    event EventHandler? Changed;

    /// <summary>Raised when another voice is heard, or none any more, and the user has to know. A microphone that is muted makes no difference.</summary>
    event EventHandler<VoiceCue>? Cue;

    /// <summary>Gets what it is doing.</summary>
    VoiceChangingState State { get; }

    /// <summary>Gets why it does not work.</summary>
    VoiceChangingProblem Problem { get; }

    /// <summary>
    /// Gets a value indicating whether parts of the voice were missing just now although it is <see cref="VoiceChangingState.Ready"/>: the
    /// graphics card has too much to do.
    /// </summary>
    bool HasGaps { get; }

    /// <summary>Gets a value indicating whether others get the changed voice, or nothing, instead of the real one.</summary>
    bool IsOn { get; }

    /// <summary>Gets a value indicating whether there is an engine and a voice, so that it can be turned on.</summary>
    bool CanBeOn { get; }

    /// <summary>Gets the full path of the engine's folder, or <see langword="null"/>.</summary>
    string? EngineFolder { get; }

    /// <summary>Gets the voices, by name.</summary>
    ImmutableArray<StoredVoice> Voices { get; }

    /// <summary>Gets the chosen voice, or <see langword="null"/> if none is chosen or it is gone.</summary>
    StoredVoice? Voice { get; }

    /// <summary>Gets how the chosen voice is used.</summary>
    VoiceTuning Tuning { get; }

    /// <summary>Gets a value indicating whether the voice comes sooner, for more work of the graphics card.</summary>
    bool HasShortDelay { get; }

    /// <summary>Gets a value indicating whether the engine stays loaded while it is off.</summary>
    bool KeepsReady { get; }

    /// <summary>
    /// Turns it on or off. It is not turned on while it cannot be; see <see cref="CanBeOn"/>.
    /// </summary>
    void SetOn(bool on);

    /// <summary>
    /// Tries again after it failed.
    /// </summary>
    void Retry();

    /// <summary>
    /// Uses an engine, after the user has agreed that its folder gets one more permission.
    /// </summary>
    /// <param name="folder">The engine's folder, as <see cref="EngineFolder.Find"/> gives it.</param>
    /// <returns>Whether it can be used. If not, everything is as it was before.</returns>
    Task<bool> UseEngineAsync(string folder);

    /// <summary>
    /// Forgets the engine and takes the permission back. The engine's files stay. If it was on, it is off then and the microphone is muted.
    /// </summary>
    Task RemoveEngineAsync();

    /// <summary>
    /// Speaks with another voice.
    /// </summary>
    /// <param name="id">The ID of the voice.</param>
    void Choose(string id);

    /// <summary>
    /// Uses the chosen voice in another way, at once. It is saved a little later, so this is also for a slider while it is moved.
    /// </summary>
    void Tune(VoiceTuning tuning);

    /// <summary>
    /// Copies voices into the folder of voices. The first one is chosen if none is.
    /// </summary>
    /// <param name="voices">The voices.</param>
    /// <param name="progress">Gets how much of all of them is copied, from 0 to 1.</param>
    /// <param name="cancellation">Ends it. The voices that are complete stay.</param>
    /// <returns>How many could be copied.</returns>
    Task<int> AddAsync(ImmutableArray<NewVoice> voices, IProgress<double>? progress, CancellationToken cancellation);

    /// <summary>
    /// Gives a voice another name.
    /// </summary>
    /// <returns>Whether it could be written.</returns>
    bool Rename(string id, string name);

    /// <summary>
    /// Deletes a voice with its files. If it was the one in use and the changer was on, it is off then and the microphone is muted.
    /// </summary>
    /// <returns>Whether all of it is gone.</returns>
    Task<bool> RemoveAsync(string id);

    /// <summary>
    /// Sets whether the voice comes sooner. The engine starts again for that.
    /// </summary>
    void SetShortDelay(bool isShort);

    /// <summary>
    /// Sets whether the engine stays loaded while it is off.
    /// </summary>
    void SetKeepsReady(bool keeps);
}
