using Microsoft.Win32;
using SoundNation.Audio.Sessions;
using SoundNation.Core.Mixer;

namespace SoundNation.Audio.Tests;

/// <summary>The rest needs Windows and a program to send elsewhere: see <c>mixer try</c> of the Lab.</summary>
public sealed class WindowsAppDevicesTests : IDisposable
{
    private const string Device = "{0.0.0.00000000}.{11111111-2222-3333-4444-555555555555}";
    private const string Program = @"\Device\HarddiskVolume3\Games\game.exe";

    private readonly string _root = @"Software\SoundNation tests " + Guid.NewGuid().ToString("N");

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_root, throwOnMissingSubKey: false);

    [Theory]
    [InlineData(@"\\?\SWD#MMDEVAPI#" + Device + "#{e6327cad-dcec-4949-ae8a-991e976a79d2}", Device)]
    [InlineData(@"\\?\swd#mmdevapi#" + Device + "#{E6327CAD-DCEC-4949-AE8A-991E976A79D2}", Device)]
    [InlineData(@"\\?\SWD#MMDEVAPI#" + Device + "#{2eef81be-33fa-4800-9670-1cd474972c3f}", null)]
    [InlineData(@"\\?\SWD#MMDEVAPI##{e6327cad-dcec-4949-ae8a-991e976a79d2}", null)]
    [InlineData(Device, null)]
    [InlineData("", null)]
    public void OnlyThePathOfAPlaybackDeviceIsUnderstood(string path, string? expected) => Assert.Equal(expected, WindowsAppDevices.Unwrap(path));

    [Fact]
    public void AChoiceThatWindowsKeepsToItselfIsFound()
    {
        using var store = Registry.CurrentUser.CreateSubKey(_root);
        Assert.Equal("", WindowsAppDevices.ReadStored(null, Program, AppDeviceRole.Console));
        Assert.Equal("", WindowsAppDevices.ReadStored(store, Program, AppDeviceRole.Console));

        // Another program, and one without a choice, as Windows leaves it behind.
        Write("1_0", @"\Device\HarddiskVolume3\Games\other.exe", "000_000", Path(Device));
        Write("2_0", Program, null, null);
        Assert.Equal("", WindowsAppDevices.ReadStored(store, Program, AppDeviceRole.Console));

        // The second number is for recording.
        Write("2_0", Program, "000_001", Path(Device));
        Assert.Equal("", WindowsAppDevices.ReadStored(store, Program, AppDeviceRole.Console));

        Write("2_0", Program, "001_000", Path(Device));
        Assert.Equal("", WindowsAppDevices.ReadStored(store, Program, AppDeviceRole.Console));
        Assert.Equal(Device, WindowsAppDevices.ReadStored(store, Program.ToUpperInvariant(), AppDeviceRole.Multimedia));

        // Not known is not the default.
        Write("2_0", Program, "002_000", "something new");
        Assert.Null(WindowsAppDevices.ReadStored(store, Program, AppDeviceRole.Communications));

        void Write(string name, string program, string? value, string? device)
        {
            using var key = store.CreateSubKey(name);
            key.SetValue(null, program);
            if (value is not null)
            {
                key.SetValue(value, device!);
            }
        }

        static string Path(string device) => $@"\\?\SWD#MMDEVAPI#{device}#{{e6327cad-dcec-4949-ae8a-991e976a79d2}}";
    }
}
