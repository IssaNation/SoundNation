using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using SoundNation.Core.Mixer;

namespace SoundNation.Audio.Sessions;

/// <summary>
/// The devices of single programs, through the part of Windows that its own volume mixer uses for them. It is not documented, and was found to work
/// like this:
/// </summary>
/// <remarks>
/// <para>It knows a program only by a process that has or had a session, and keeps one device for the program's file. A choice reaches all of its
/// processes at once.</para>
/// <para>It refuses a device that is not connected. While the device that a program has is not connected, it says that the program has the default,
/// although Windows remembers the choice and goes back to it. So the default is only believed after a look at where Windows stores that.</para>
/// </remarks>
internal sealed unsafe partial class WindowsAppDevices : IAppDevices, IDisposable
{
    private const string ClassName = "Windows.Media.Internal.AudioPolicyConfig";

    // The methods' places in the table of the interface. The one after them clears the devices of all programs, and must never be called.
    private const int SetSlot = 25;
    private const int GetSlot = 26;

    private const int FlowRender = 0;
    private const int MultithreadedApartment = 1;

    // How the interface and the registry write the ID of a playback device.
    private const string IdPrefix = @"\\?\SWD#MMDEVAPI#";
    private const string IdSuffix = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";

    // One key for each program, whose default value is the program's file.
    private const string StoreKey = @"Software\Microsoft\Multimedia\Audio\DefaultEndpoint";

    // The same interface, since Windows 11 or the last versions of 10, and before.
    private static readonly Guid[] InterfaceIds = [new("ab3d4648-e242-459f-b02f-541c70306324"), new("2a59116d-6c4f-45e0-a74f-707e3fef9258")];

    private readonly IAudioDeviceCatalog _catalog;
    private readonly Func<AudioDeviceInfo, bool> _isAllowed;
    private readonly Func<uint, string?, bool> _accepts;
    private readonly Dictionary<string, string?> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool _isInitialized;
    private readonly nint _config;
    private MMDeviceEnumerator? _devices;

    private WindowsAppDevices(IAudioDeviceCatalog catalog, Func<AudioDeviceInfo, bool> isAllowed, Func<uint, string?, bool> accepts)
    {
        _catalog = catalog;
        _isAllowed = isAllowed;
        _accepts = accepts;
        _isInitialized = RoInitialize(MultithreadedApartment) >= 0;
        if (WindowsCreateString(ClassName, ClassName.Length, out var name) >= 0)
        {
            foreach (var id in InterfaceIds)
            {
                if (_config == 0 && RoGetActivationFactory(name, id, out var config) >= 0)
                {
                    _config = config;
                }
            }

            _ = WindowsDeleteString(name);
        }
    }

    /// <summary>
    /// Reaches for it. On the mixer's thread, like everything else here.
    /// </summary>
    /// <param name="catalog">The PC's devices.</param>
    /// <param name="isAllowed">Tells whether an app may be sent to a playback device.</param>
    /// <param name="accepts">Tells by its ID and path whether a process may be seen and changed.</param>
    /// <returns>It, or <see langword="null"/> if this Windows does not have it.</returns>
    public static WindowsAppDevices? TryCreate(IAudioDeviceCatalog catalog, Func<AudioDeviceInfo, bool> isAllowed, Func<uint, string?, bool> accepts)
    {
        var devices = new WindowsAppDevices(catalog, isAllowed, accepts);
        if (devices._config != 0)
        {
            return devices;
        }

        devices.Dispose();
        return null;
    }

    /// <inheritdoc/>
    public string? ReadDevice(uint processId, string program, AppDeviceRole role)
    {
        if (!IsMeant(processId, program))
        {
            return null;
        }

        nint value = 0;
        try
        {
            return ((delegate* unmanaged[Stdcall]<nint, uint, int, int, nint*, int>)Method(GetSlot))(_config, processId, FlowRender, (int)role, &value) < 0 ? null
                : ReadString(value) is { Length: > 0 } device ? Unwrap(device)
                : ReadStored(processId, role);
        }
        finally
        {
            _ = WindowsDeleteString(value);
        }
    }

    /// <inheritdoc/>
    public bool SetDevice(uint processId, string program, AppDeviceRole role, string deviceId)
    {
        if (!IsMeant(processId, program))
        {
            return false;
        }

        // No string at all means the default.
        nint value = 0;
        var wrapped = IdPrefix + deviceId + IdSuffix;
        if (deviceId.Length > 0 && WindowsCreateString(wrapped, wrapped.Length, out value) < 0)
        {
            return false;
        }

        try
        {
            return ((delegate* unmanaged[Stdcall]<nint, uint, int, int, nint, int>)Method(SetSlot))(_config, processId, FlowRender, (int)role, value) >= 0;
        }
        finally
        {
            _ = WindowsDeleteString(value);
        }
    }

    /// <inheritdoc/>
    public bool CanPlayOn(string deviceId) => _catalog.Enumerate().Any(device =>
        device.Direction == AudioDeviceDirection.Render && string.Equals(device.Id, deviceId, StringComparison.OrdinalIgnoreCase) && _isAllowed(device));

    /// <inheritdoc/>
    public bool IsDefault(string deviceId) => Enum.GetValues<Role>().Any(role => Ask(devices =>
    {
        if (!devices.TryGetDefaultAudioEndpoint(DataFlow.Render, role, out var device))
        {
            return null;
        }

        using (device)
        {
            return device.ID;
        }
    }) is { } id && string.Equals(id, deviceId, StringComparison.OrdinalIgnoreCase));

    /// <inheritdoc/>
    public string? FindName(string deviceId)
    {
        if (!_names.TryGetValue(deviceId, out var name))
        {
            _names[deviceId] = name = Ask(devices =>
            {
                using var device = devices.GetDevice(deviceId);
                return device.FriendlyName;
            });
        }

        return name;
    }

    /// <summary>Asks for the names again when they are next needed.</summary>
    public void ForgetNames() => _names.Clear();

    /// <inheritdoc/>
    public void Dispose()
    {
        _devices?.Dispose();
        if (_config != 0)
        {
            Marshal.Release(_config);
        }

        if (_isInitialized)
        {
            RoUninitialize();
        }
    }

    /// <summary>
    /// Reads the ID out of what Windows has for a playback device.
    /// </summary>
    /// <returns>The ID, or <see langword="null"/> if it is written in a way that is not known.</returns>
    internal static string? Unwrap(string device) =>
        device.Length > IdPrefix.Length + IdSuffix.Length
            && device.StartsWith(IdPrefix, StringComparison.OrdinalIgnoreCase) && device.EndsWith(IdSuffix, StringComparison.OrdinalIgnoreCase)
            ? device[IdPrefix.Length..^IdSuffix.Length] : null;

    /// <summary>
    /// Reads what Windows has stored for a program.
    /// </summary>
    /// <param name="store">The key with one key for each program.</param>
    /// <param name="program">The program's file, as the system names it.</param>
    /// <param name="role">For which kind of sound.</param>
    /// <returns>See <see cref="IAppDevices.ReadDevice"/>.</returns>
    internal static string? ReadStored(RegistryKey? store, string program, AppDeviceRole role)
    {
        foreach (var name in store?.GetSubKeyNames() ?? [])
        {
            using var key = store!.OpenSubKey(name);
            if (string.Equals(key?.GetValue(null) as string, program, StringComparison.OrdinalIgnoreCase)
                && key!.GetValue($"{(int)role:000}_{FlowRender:000}") is string { Length: > 0 } device)
            {
                return Unwrap(device);
            }
        }

        return "";
    }

    private static string? ReadStored(uint processId, AppDeviceRole role)
    {
        if (SessionInterop.FindProgram(processId, isNative: true) is not { } program)
        {
            return null;
        }

        try
        {
            using var store = Registry.CurrentUser.OpenSubKey(StoreKey);
            return ReadStored(store, program, role);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
        {
            return null;
        }
    }

    // Windows gives the number of a process that has ended to the next one, which can be anybody's.
    private bool IsMeant(uint processId, string program) =>
        string.Equals(SessionInterop.FindProgram(processId), program, StringComparison.OrdinalIgnoreCase) && _accepts(processId, program);

    private string? Ask(Func<MMDeviceEnumerator, string?> question)
    {
        try
        {
            return question(_devices ??= new());
        }
        catch (Exception exception) when (exception is COMException or UnauthorizedAccessException or InvalidCastException or ArgumentException or IOException)
        {
            // It is gone, or the audio service is.
            _devices?.Dispose();
            _devices = null;
            return null;
        }
    }

    private nint Method(int slot) => (*(nint**)_config)[slot];

    private static string ReadString(nint value) => new(WindowsGetStringRawBuffer(value, out var length), 0, (int)length);

    [LibraryImport("combase.dll")]
    private static partial int RoInitialize(int type);

    [LibraryImport("combase.dll")]
    private static partial void RoUninitialize();

    [LibraryImport("combase.dll")]
    private static partial int RoGetActivationFactory(nint className, in Guid interfaceId, out nint factory);

    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string source, int length, out nint created);

    // No string is the empty one, for both of these.
    [LibraryImport("combase.dll")]
    private static partial int WindowsDeleteString(nint value);

    [LibraryImport("combase.dll")]
    private static partial char* WindowsGetStringRawBuffer(nint value, out uint length);
}
