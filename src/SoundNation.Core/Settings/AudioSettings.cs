using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Settings;

/// <summary>
/// The audio devices and levels, stored in the settings file under <c>audio</c>.
/// </summary>
/// <remarks>
/// A value that is not set is <see langword="null"/>. A device that is not set stays off; nothing ever
/// falls back to another device. For the rest, read the <c>Effective</c> and <c>Mix</c> properties.
/// </remarks>
public sealed record AudioSettings
{
    /// <summary>The length of the output buffers, in milliseconds, unless another is chosen.</summary>
    public const int DefaultBufferMilliseconds = 40;

    /// <summary>The level of the microphone queue, in milliseconds, unless another is chosen.</summary>
    public const int DefaultMicrophoneQueueMilliseconds = 50;

    // The microphone starts muted, also after a reset: nobody hears the user before the user says so.
    private static readonly ChannelMix DefaultMicrophoneMix = new(Level: 1, Muted: true, Me: 0, Others: 1);
    private static readonly ChannelMix DefaultSoundsMix = new(Level: 1, Muted: false, Me: 1, Others: 1);

    /// <summary>Gets the device the user hears.</summary>
    public AudioDeviceChoice? Me { get; init; }

    /// <summary>
    /// Gets whether <see cref="Me"/> is always the device that Windows plays to. If it is not, the user has chosen one for SoundNation alone.
    /// While neither is chosen, it goes along with a switch if it was the same device before.
    /// </summary>
    public bool? MeFollowsOutput { get; init; }

    /// <summary>Gets the device others hear, normally a virtual cable.</summary>
    public AudioDeviceChoice? Others { get; init; }

    /// <summary>Gets the microphone.</summary>
    public AudioDeviceChoice? Microphone { get; init; }

    /// <summary>Gets where the user's voice comes from.</summary>
    public VoiceSourceChoice? VoiceSource { get; init; }

    /// <summary>Gets the pair of devices the user allowed although it looks like a feedback loop, if any.</summary>
    public FeedbackApproval? AllowedFeedbackPair { get; init; }

    /// <summary>Gets the length of the output buffers in milliseconds.</summary>
    public int? BufferMilliseconds { get; init; }

    /// <summary>Gets the level of the microphone queue in milliseconds.</summary>
    public int? MicrophoneQueueMilliseconds { get; init; }

    /// <summary>Gets the levels, mutes and sends.</summary>
    public AudioChannels Channels
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>Gets the effects on the user's voice.</summary>
    public VoiceSettings Voice
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>Gets the voice changer.</summary>
    public VoiceChangerSettings Changer
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>
    /// Gets where the user's voice comes from. Nowhere unless something is chosen: a microphone is opened
    /// only after the user turned it on, so also not after a reset.
    /// </summary>
    [JsonIgnore]
    public VoiceSourceChoice EffectiveVoiceSource => VoiceSource ?? VoiceSourceChoice.None;

    /// <summary>Gets the length of the output buffers. The default if none in the engine's range is chosen.</summary>
    [JsonIgnore]
    public TimeSpan EffectiveBufferDuration =>
        TimeSpan.FromMilliseconds(BufferMilliseconds is >= 10 and <= 500 ? BufferMilliseconds.Value : DefaultBufferMilliseconds);

    /// <summary>Gets the level of the microphone queue. The default if none in the engine's range is chosen.</summary>
    [JsonIgnore]
    public TimeSpan EffectiveMicrophoneQueueDuration =>
        TimeSpan.FromMilliseconds(MicrophoneQueueMilliseconds is >= 25 and <= 200 ? MicrophoneQueueMilliseconds.Value : DefaultMicrophoneQueueMilliseconds);

    /// <summary>Gets the values to run the microphone channel with.</summary>
    [JsonIgnore]
    public ChannelMix MicrophoneMix => Channels.Microphone.Resolve(DefaultMicrophoneMix);

    /// <summary>Gets the values to run the sounds channel with.</summary>
    [JsonIgnore]
    public ChannelMix SoundsMix => Channels.Sounds.Resolve(DefaultSoundsMix);

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }

    /// <summary>
    /// Tells whether the user allowed using this microphone together with this device for others.
    /// </summary>
    /// <param name="othersDeviceId">The ID of the device others hear.</param>
    /// <param name="microphoneDeviceId">The ID of the microphone.</param>
    /// <returns>Whether exactly this pair was allowed.</returns>
    public bool IsFeedbackPairAllowed(string othersDeviceId, string microphoneDeviceId) =>
        AllowedFeedbackPair is { OthersDeviceId: { } others, MicrophoneDeviceId: { } microphone }
        && string.Equals(others, othersDeviceId, StringComparison.OrdinalIgnoreCase)
        && string.Equals(microphone, microphoneDeviceId, StringComparison.OrdinalIgnoreCase);
}
