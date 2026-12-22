using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using SoundNation.Audio.Wasapi;

namespace SoundNation.Audio;

/// <summary>
/// Reads endpoints through the Windows Core Audio device API (IMMDeviceEnumerator).
/// It only reads endpoint properties; it never activates an audio client or opens a stream.
/// </summary>
internal sealed class WasapiEndpointSource : IAudioEndpointSource
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private MMDeviceNotificationClient? _notifications;

    public IReadOnlyList<AudioDeviceInfo> GetActiveEndpoints()
    {
        var endpoints = new List<AudioDeviceInfo>();
        AddActiveEndpoints(DataFlow.Render, endpoints);
        AddActiveEndpoints(DataFlow.Capture, endpoints);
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
            if (EndpointReader.IsDescribedBy(e.PropertyKey))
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

    private void AddActiveEndpoints(DataFlow flow, List<AudioDeviceInfo> endpoints)
    {
        using var devices = _enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active);
        foreach (var device in devices)
        {
            using (device)
            {
                if (TryDescribe(device) is { } endpoint)
                {
                    endpoints.Add(endpoint);
                }
            }
        }
    }

    private static AudioDeviceInfo? TryDescribe(MMDevice device)
    {
        try
        {
            return EndpointReader.Describe(device).Device;
        }
        catch (COMException)
        {
            // The endpoint disappeared between being listed and being read. Skipping it is
            // correct: a change notification for it follows.
            return null;
        }
    }
}
