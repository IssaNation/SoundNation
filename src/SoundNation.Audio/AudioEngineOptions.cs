namespace SoundNation.Audio;

/// <summary>
/// The devices an <see cref="IAudioEngine"/> uses, by <see cref="AudioDeviceInfo.Id"/>.
/// </summary>
public sealed record AudioEngineOptions
{
    /// <summary>
    /// The buffer duration used unless another is given. NAudio's own default of 200 ms is too
    /// long for a soundboard; 50 ms leaves headroom for .NET garbage-collection pauses.
    /// </summary>
    public static readonly TimeSpan DefaultBufferDuration = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// Gets the render endpoint for what others hear, normally the input side of a virtual cable.
    /// </summary>
    public required string OthersDeviceId { get; init; }

    /// <summary>
    /// Gets the render endpoint for what you hear, normally your headphones.
    /// </summary>
    public required string MeDeviceId { get; init; }

    /// <summary>
    /// Gets the capture endpoint passed through to others, or <see langword="null"/> for no microphone.
    /// </summary>
    public string? MicrophoneDeviceId { get; init; }

    /// <summary>
    /// Gets the WASAPI buffer duration for each device.
    /// </summary>
    public TimeSpan BufferDuration { get; init; } = DefaultBufferDuration;
}
