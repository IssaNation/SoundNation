using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using SoundNation.Audio.Sessions;

namespace SoundNation.Audio.Outputs;

/// <summary>
/// The only way to change Windows' default device. Windows' own settings use it, but Microsoft does not document it, so
/// it can be missing or refuse in any version of Windows.
/// </summary>
internal static partial class PolicyConfig
{
    /// <summary>The numbers of Windows for what a default device is for.</summary>
    public const int Console = 0;
    public const int Multimedia = 1;
    public const int Communications = 2;

    private const uint InProcess = 1;

    private static readonly Guid Client = new("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");

    /// <summary>
    /// Makes a device Windows' default for all programs, at once.
    /// </summary>
    /// <param name="deviceId">The ID of a playback device.</param>
    /// <param name="roles">What for.</param>
    /// <exception cref="SessionException">Windows refused.</exception>
    public static void SetDefault(string deviceId, params ReadOnlySpan<int> roles)
    {
        var config = Open();
        try
        {
            foreach (var role in roles)
            {
                SessionInterop.Check(config.SetDefaultEndpoint(deviceId, role));
            }
        }
        finally
        {
            SessionInterop.Release(config);
        }
    }

    /// <summary>
    /// Gets the object of Windows. That alone changes nothing.
    /// </summary>
    /// <exception cref="SessionException">This Windows does not have it.</exception>
    public static IPolicyConfig Open()
    {
        SessionInterop.Check(CoCreateInstance(Client, 0, InProcess, typeof(IPolicyConfig).GUID, out var created));
        return SessionInterop.Wrap<IPolicyConfig>(created);
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid classId, nint outer, uint context, in Guid interfaceId, out nint created);
}

// The order of the methods is what counts. Only the last one is used: the others are there to keep its place.
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("F8679F50-850A-41CF-9C72-430F290290C8")]
internal partial interface IPolicyConfig
{
    [PreserveSig]
    int GetMixFormat(nint deviceId, nint format);

    [PreserveSig]
    int GetDeviceFormat(nint deviceId, int isDefault, nint format);

    [PreserveSig]
    int ResetDeviceFormat(nint deviceId);

    [PreserveSig]
    int SetDeviceFormat(nint deviceId, nint endpointFormat, nint mixFormat);

    [PreserveSig]
    int GetProcessingPeriod(nint deviceId, int isDefault, nint defaultPeriod, nint minimumPeriod);

    [PreserveSig]
    int SetProcessingPeriod(nint deviceId, nint period);

    [PreserveSig]
    int GetShareMode(nint deviceId, nint mode);

    [PreserveSig]
    int SetShareMode(nint deviceId, nint mode);

    [PreserveSig]
    int GetPropertyValue(nint deviceId, int isEffectStore, nint key, nint value);

    [PreserveSig]
    int SetPropertyValue(nint deviceId, int isEffectStore, nint key, nint value);

    [PreserveSig]
    int SetDefaultEndpoint(string deviceId, int role);
}
