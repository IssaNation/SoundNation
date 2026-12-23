using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Microsoft.Win32.SafeHandles;

namespace SoundNation.Audio.Sessions;

/// <summary>
/// The interfaces of Windows for the volume of each app, bound with source-generated COM.
/// </summary>
/// <remarks>
/// NAudio has them too, but it hides who made a change, which decides whether SoundNation may touch a volume again, and it lists the sessions before
/// it asks to be told about new ones, so that one can be missed in between.
/// </remarks>
internal static unsafe partial class SessionInterop
{
    public const int StateActive = 1;
    public const int StateExpired = 2;

    /// <summary>The code with which Windows gives one process of a session that has several.</summary>
    public const int NoSingleProcess = 0x0889000D;

    private const uint ClsContextAll = 23;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int MaxPathLength = 32768;

    private static readonly Guid DeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly StrategyBasedComWrappers Wrappers = new();

    /// <summary>
    /// Gets what lists the sessions of a device. It opens no stream.
    /// </summary>
    /// <param name="deviceId">The ID of a playback device.</param>
    public static IAudioSessionManager2 GetSessionManager(string deviceId)
    {
        Check(CoCreateInstance(DeviceEnumerator, 0, ClsContextAll, typeof(IMMDeviceEnumerator).GUID, out var created));
        var enumerator = Wrap<IMMDeviceEnumerator>(created);
        try
        {
            Check(enumerator.GetDevice(deviceId, out var found));
            var device = Wrap<IMMDevice>(found);
            try
            {
                Check(device.Activate(typeof(IAudioSessionManager2).GUID, ClsContextAll, 0, out var manager));
                return Wrap<IAudioSessionManager2>(manager);
            }
            finally
            {
                Release(device);
            }
        }
        finally
        {
            Release(enumerator);
        }
    }

    /// <summary>
    /// Wraps a COM pointer and takes over its reference.
    /// </summary>
    public static T Wrap<T>(nint pointer)
        where T : class
    {
        try
        {
            // Of its own, so that releasing it releases nobody else's.
            return (T)Wrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.UniqueInstance);
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    /// <summary>Lets go of an object from <see cref="Wrap"/> now, instead of when memory is cleaned up.</summary>
    public static void Release(object wrapped) => ((ComObject)wrapped).FinalRelease();

    public static void Check(int result)
    {
        if (result < 0)
        {
            throw new SessionException(result);
        }
    }

    /// <summary>
    /// Finds out which program a process runs, with the least access there is.
    /// </summary>
    /// <param name="processId">The process.</param>
    /// <param name="isNative">Whether to give the path as the system names it, with the volume instead of a letter.</param>
    /// <returns>Its path, or <see langword="null"/> if Windows does not say.</returns>
    public static string? FindProgram(uint processId, bool isNative = false)
    {
        using var process = OpenProcess(ProcessQueryLimitedInformation, inheritHandle: false, processId);
        if (process.IsInvalid)
        {
            return null;
        }

        var buffer = new char[MaxPathLength];
        var length = (uint)buffer.Length;
        fixed (char* path = buffer)
        {
            return QueryFullProcessImageName(process, isNative ? 1u : 0, path, &length) ? new string(buffer, 0, (int)length) : null;
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid classId, nint outer, uint context, in Guid interfaceId, out nint created);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, char* name, uint* size);
}

/// <summary>
/// Windows refused a call about the volume of apps. One type for all codes, which .NET would turn into several.
/// </summary>
internal sealed class SessionException : Exception
{
    public SessionException(int result)
        : base($"Windows refused a call about the volume of apps: 0x{result:X8}.") => HResult = result;
}

// The methods are in the order of Windows' headers, up to the last one that is used. Their names say all there is to say.
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
internal partial interface IMMDeviceEnumerator
{
    [PreserveSig]
    int EnumAudioEndpoints(int dataFlow, uint stateMask, out nint devices);

    [PreserveSig]
    int GetDefaultAudioEndpoint(int dataFlow, int role, out nint device);

    [PreserveSig]
    int GetDevice(string id, out nint device);
}

[GeneratedComInterface]
[Guid("D666063F-1587-4E43-81F1-B948E807363F")]
internal partial interface IMMDevice
{
    [PreserveSig]
    int Activate(in Guid interfaceId, uint context, nint parameters, out nint activated);
}

[GeneratedComInterface]
[Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
internal partial interface IAudioSessionManager2
{
    [PreserveSig]
    int GetAudioSessionControl(in Guid session, uint flags, out nint control);

    [PreserveSig]
    int GetSimpleAudioVolume(in Guid session, uint flags, out nint volume);

    [PreserveSig]
    int GetSessionEnumerator(out nint sessions);

    [PreserveSig]
    int RegisterSessionNotification(IAudioSessionNotification notification);

    [PreserveSig]
    int UnregisterSessionNotification(IAudioSessionNotification notification);
}

[GeneratedComInterface]
[Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
internal partial interface IAudioSessionEnumerator
{
    [PreserveSig]
    int GetCount(out int count);

    [PreserveSig]
    int GetSession(int index, out nint control);
}

[GeneratedComInterface]
[Guid("641DD20B-4D41-49CC-ABA3-174B9477BB08")]
internal partial interface IAudioSessionNotification
{
    [PreserveSig]
    int OnSessionCreated(nint control);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D")]
internal unsafe partial interface IAudioSessionControl2
{
    [PreserveSig]
    int GetState(out int state);

    [PreserveSig]
    int GetDisplayName(out string name);

    [PreserveSig]
    int SetDisplayName(string name, Guid* context);

    [PreserveSig]
    int GetIconPath(out string path);

    [PreserveSig]
    int SetIconPath(string path, Guid* context);

    [PreserveSig]
    int GetGroupingParam(out Guid grouping);

    [PreserveSig]
    int SetGroupingParam(Guid* grouping, Guid* context);

    [PreserveSig]
    int RegisterAudioSessionNotification(IAudioSessionEvents events);

    [PreserveSig]
    int UnregisterAudioSessionNotification(IAudioSessionEvents events);

    [PreserveSig]
    int GetSessionIdentifier(out string identifier);

    [PreserveSig]
    int GetSessionInstanceIdentifier(out string identifier);

    [PreserveSig]
    int GetProcessId(out uint processId);

    [PreserveSig]
    int IsSystemSoundsSession();
}

[GeneratedComInterface]
[Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
internal unsafe partial interface ISimpleAudioVolume
{
    [PreserveSig]
    int SetMasterVolume(float level, Guid* context);

    [PreserveSig]
    int GetMasterVolume(out float level);

    [PreserveSig]
    int SetMute(int isMuted, Guid* context);

    [PreserveSig]
    int GetMute(out int isMuted);
}

[GeneratedComInterface]
[Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064")]
internal partial interface IAudioMeterInformation
{
    [PreserveSig]
    int GetPeakValue(out float peak);
}

[GeneratedComInterface]
[Guid("24918ACC-64B3-37C1-8CA9-74A66E9957A8")]
internal unsafe partial interface IAudioSessionEvents
{
    [PreserveSig]
    int OnDisplayNameChanged(char* name, Guid* context);

    [PreserveSig]
    int OnIconPathChanged(char* path, Guid* context);

    [PreserveSig]
    int OnSimpleVolumeChanged(float level, int isMuted, Guid* context);

    [PreserveSig]
    int OnChannelVolumeChanged(uint channelCount, float* levels, uint changedChannel, Guid* context);

    [PreserveSig]
    int OnGroupingParamChanged(Guid* grouping, Guid* context);

    [PreserveSig]
    int OnStateChanged(int state);

    [PreserveSig]
    int OnSessionDisconnected(int reason);
}
