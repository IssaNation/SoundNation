using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using SoundNation.Audio.Outputs;
using SoundNation.Audio.Sessions;

namespace SoundNation.Audio.Tests.Outputs;

/// <summary>
/// None of these calls Windows' setter, not even with the device that is the default already: it would move the sound of
/// the PC the tests run on.
/// </summary>
public sealed partial class WindowsOutputTests
{
    [Theory]
    [InlineData("helper.exe")]
    [InlineData("")]
    public void NothingIsChangedWhileTheMixerIsLimited(string only)
    {
        var log = new List<string>();
        var output = new WindowsOutput(only, log.Add, (_, _) => Assert.Fail("The output was changed."));

        output.Change("a", main: true, communications: true);
        output.Change("b", main: true, communications: false);

        Assert.Contains(WindowsSessions.OnlyVariable, Assert.Single(log), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, true, new[] { 0, 1, 2 })]
    [InlineData(true, false, new[] { 0, 1 })]
    [InlineData(false, true, new[] { 2 })]
    public void TheDeviceForCallsIsChangedOnItsOwn(bool main, bool communications, int[] expected)
    {
        var calls = new List<(string Id, int[] Roles)>();
        var output = new WindowsOutput(null, _ => { }, (id, roles) => calls.Add((id, roles)));

        output.Change("a", main, communications);

        var (device, roles) = Assert.Single(calls);
        Assert.Equal("a", device);
        Assert.Equal(expected, roles);
    }

    [Fact]
    public void ARefusalIsLoggedWithoutTheDevice()
    {
        var log = new List<string>();
        var output = new WindowsOutput(null, log.Add, (_, _) => throw new SessionException(unchecked((int)0x80070490)));

        output.Change("a-device", main: true, communications: true);

        var line = Assert.Single(log);
        Assert.Contains("0x80070490", line, StringComparison.Ordinal);
        Assert.DoesNotContain("a-device", line, StringComparison.Ordinal);
    }

    // Counted from 0, with the three methods that each interface begins with. Checked against the declarations of
    // SoundSwitch, EarTrumpet, Sunshine, AudioDeviceCmdlets and the com-policy-config crate.
    [Fact]
    public void TheSetterIsTheFourteenthMethod()
    {
        var fake = new FakePolicyConfig();
        var unknown = new StrategyBasedComWrappers().GetOrCreateComInterfaceForObject(fake, CreateComInterfaceFlags.None);
        try
        {
            Assert.Equal(0, Marshal.QueryInterface(unknown, new Guid("F8679F50-850A-41CF-9C72-430F290290C8"), out var config));
            var method = Marshal.ReadIntPtr(Marshal.ReadIntPtr(config), 13 * nint.Size);
            var id = Marshal.StringToCoTaskMemUni("{0.0.0.00000000}.{a}");

            Marshal.GetDelegateForFunctionPointer<SetDefaultEndpoint>(method)(config, id, 2);

            Marshal.FreeCoTaskMem(id);
            Marshal.Release(config);
        }
        finally
        {
            Marshal.Release(unknown);
        }

        Assert.Equal(("{0.0.0.00000000}.{a}", 2), fake.Call);
    }

    [Fact]
    [Trait("Category", "Hardware")]
    public void WindowsHasTheInterface() => SessionInterop.Release(PolicyConfig.Open());

    [Fact]
    [Trait("Category", "Hardware")]
    public void WhatWindowsUsesIsOneOfTheDevices()
    {
        using var catalog = new AudioDeviceCatalog();

        var defaults = new WindowsOutput("nothing", _ => { }).Read();

        Assert.NotNull(defaults);
        Assert.Equal(catalog.Enumerate().Single(device => device is { Direction: AudioDeviceDirection.Render, IsDefault: true }).Id, defaults.Main);
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetDefaultEndpoint(nint self, nint deviceId, int role);

    [GeneratedComClass]
    internal sealed partial class FakePolicyConfig : IPolicyConfig
    {
        public (string Id, int Role)? Call { get; private set; }

        public int GetMixFormat(nint deviceId, nint format) => throw new NotSupportedException();

        public int GetDeviceFormat(nint deviceId, int isDefault, nint format) => throw new NotSupportedException();

        public int ResetDeviceFormat(nint deviceId) => throw new NotSupportedException();

        public int SetDeviceFormat(nint deviceId, nint endpointFormat, nint mixFormat) => throw new NotSupportedException();

        public int GetProcessingPeriod(nint deviceId, int isDefault, nint defaultPeriod, nint minimumPeriod) => throw new NotSupportedException();

        public int SetProcessingPeriod(nint deviceId, nint period) => throw new NotSupportedException();

        public int GetShareMode(nint deviceId, nint mode) => throw new NotSupportedException();

        public int SetShareMode(nint deviceId, nint mode) => throw new NotSupportedException();

        public int GetPropertyValue(nint deviceId, int isEffectStore, nint key, nint value) => throw new NotSupportedException();

        public int SetPropertyValue(nint deviceId, int isEffectStore, nint key, nint value) => throw new NotSupportedException();

        int IPolicyConfig.SetDefaultEndpoint(string deviceId, int role)
        {
            Call = (deviceId, role);
            return 0;
        }
    }
}
