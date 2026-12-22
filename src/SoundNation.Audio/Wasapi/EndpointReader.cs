using System.Buffers.Binary;
using NAudio.CoreAudioApi;
using SoundNation.Audio.Endpoints;

namespace SoundNation.Audio.Wasapi;

/// <summary>
/// Reads what Windows knows about an endpoint from its property store, without activating an audio client.
/// </summary>
internal static class EndpointReader
{
    // WAVEFORMATEX starts with wFormatTag (2 bytes), nChannels (2) and nSamplesPerSec (4).
    private const int ChannelsOffset = 2;
    private const int SampleRateOffset = 4;
    private const int FormatHeaderLength = 8;

    public static EndpointDescription Describe(MMDevice device)
    {
        var properties = device.Properties;
        var (sampleRate, channelCount) = ReadSharedModeFormat(properties);
        var direction = device.DataFlow == DataFlow.Capture ? AudioDeviceDirection.Capture : AudioDeviceDirection.Render;

        // Not MMDevice.DeviceFriendlyName: it returns "Unknown" when the property is missing, and two
        // unknown devices must not look like the same one.
        properties.TryGetValue<string>(PropertyKeys.PKEY_DeviceInterface_FriendlyName, out var deviceName);
        var info = new AudioDeviceInfo(device.ID, device.FriendlyName, direction, sampleRate, channelCount) { DeviceName = deviceName };
        return new EndpointDescription(info, device.State == DeviceState.Active);
    }

    /// <summary>
    /// Checks whether a changed property is one that <see cref="Describe"/> reads: a name or the shared-mode format. Volume changes raise the same
    /// notification, many times a second while a slider moves.
    /// </summary>
    public static bool IsDescribedBy(PropertyKey key) =>
        IsSameKey(key, PropertyKeys.PKEY_Device_FriendlyName)
        || IsSameKey(key, PropertyKeys.PKEY_DeviceInterface_FriendlyName)
        || IsSameKey(key, PropertyKeys.PKEY_AudioEngine_DeviceFormat);

    private static (int SampleRate, int ChannelCount) ReadSharedModeFormat(PropertyStore properties)
    {
        if (properties.TryGetValue<object>(PropertyKeys.PKEY_AudioEngine_DeviceFormat, out var value)
            && value is byte[] format
            && format.Length >= FormatHeaderLength)
        {
            int channelCount = BinaryPrimitives.ReadUInt16LittleEndian(format.AsSpan(ChannelsOffset));
            var sampleRate = BinaryPrimitives.ReadInt32LittleEndian(format.AsSpan(SampleRateOffset));
            return (sampleRate, channelCount);
        }

        return (0, 0);
    }

    private static bool IsSameKey(PropertyKey left, PropertyKey right) =>
        left.formatId == right.formatId && left.propertyId == right.propertyId;
}
