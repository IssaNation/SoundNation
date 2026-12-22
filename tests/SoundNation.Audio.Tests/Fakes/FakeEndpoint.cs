using SoundNation.Audio.Endpoints;

namespace SoundNation.Audio.Tests.Fakes;

/// <summary>
/// One device of a <see cref="FakeEndpointSystem"/>.
/// </summary>
internal sealed class FakeEndpoint(string id, string name, string? deviceName, AudioDeviceDirection direction)
{
    public string Id { get; } = id;

    public string? DeviceName { get; set; } = deviceName;

    public bool IsActive { get; set; } = true;

    public int SampleRate { get; set; } = 48000;

    /// <summary>Gets or sets the error that opening it fails with.</summary>
    public Exception? OpenError { get; set; }

    /// <summary>Gets or sets the most streams that were ever open on it at the same time.</summary>
    public int MostOpenAtOnce { get; set; }

    public HangingGate DescribeGate { get; } = new();

    public HangingGate OpenGate { get; } = new();

    public HangingGate CloseGate { get; } = new();

    public EndpointDescription Describe() =>
        new(new AudioDeviceInfo(Id, name, direction, SampleRate, 2) { DeviceName = DeviceName }, IsActive);
}
