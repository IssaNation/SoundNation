using System.Buffers.Binary;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace SoundNation.Audio;

/// <summary>
/// Reads endpoints through the Windows Core Audio device API (IMMDeviceEnumerator).
/// It only reads endpoint properties; it never activates an audio client or opens a stream.
/// </summary>
internal sealed class WasapiEndpointSource : IAudioEndpointSource
{
    // WAVEFORMATEX starts with wFormatTag (2 bytes), nChannels (2) and nSamplesPerSec (4).
    private const int ChannelsOffset = 2;
    private const int SampleRateOffset = 4;
    private const int FormatHeaderLength = 8;

    private readonly MMDeviceEnumerator _enumerator = new();
    private MMDeviceNotificationClient? _notifications;

    public IReadOnlyList<AudioDeviceInfo> GetActiveEndpoints()
    {
        var endpoints = new List<AudioDeviceInfo>();
        AddActiveEndpoints(DataFlow.Render, AudioDeviceDirection.Render, endpoints);
        AddActiveEndpoints(DataFlow.Capture, AudioDeviceDirection.Capture, endpoints);
        return endpoints;
    }

    public void StartWatching(Action onChanged)
    {
        // Events are raised directly on the Windows audio thread rather than posted to a
        // SynchronizationContext: the catalog has no UI thread of its own.
        var notifications = _enumerator.CreateNotificationClient(useSynchronizationContext: false);
        notifications.DeviceAdded += (_, _) => onChanged();
        notifications.DeviceRemoved += (_, _) => onChanged();
        notifications.DeviceStateChanged += (_, _) => onChanged();
        notifications.DefaultDeviceChanged += (_, _) => onChanged();
        notifications.PropertyValueChanged += (_, e) =>
        {
            // Volume changes also raise this event, many times a second while a slider moves;
            // only a new name or a new shared-mode format changes what the catalog reports.
            if (IsSameKey(e.PropertyKey, PropertyKeys.PKEY_Device_FriendlyName)
                || IsSameKey(e.PropertyKey, PropertyKeys.PKEY_AudioEngine_DeviceFormat))
            {
                onChanged();
            }
        };
        _notifications = notifications;
    }

    public void Dispose()
    {
        _notifications?.Dispose();
        _enumerator.Dispose();
    }

    private void AddActiveEndpoints(DataFlow flow, AudioDeviceDirection direction, List<AudioDeviceInfo> endpoints)
    {
        using var devices = _enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active);
        foreach (var device in devices)
        {
            using (device)
            {
                if (TryDescribe(device, direction) is { } endpoint)
                {
                    endpoints.Add(endpoint);
                }
            }
        }
    }

    private static AudioDeviceInfo? TryDescribe(MMDevice device, AudioDeviceDirection direction)
    {
        try
        {
            var (sampleRate, channelCount) = ReadSharedModeFormat(device.Properties);
            return new AudioDeviceInfo(device.ID, device.FriendlyName, direction, sampleRate, channelCount);
        }
        catch (COMException)
        {
            // The endpoint disappeared between being listed and being read. Skipping it is
            // correct: a change notification for it follows.
            return null;
        }
    }

    private static (int SampleRate, int ChannelCount) ReadSharedModeFormat(PropertyStore properties)
    {
        // The shared-mode format lives in the endpoint's property store, so it can be read
        // without activating an IAudioClient on the device.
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
