using System.Diagnostics;
using Avalonia.Headless.XUnit;
using SoundNation.App.VoiceChanging;
using SoundNation.Core.VoiceChanging;

namespace SoundNation.App.Tests.VoiceChanging;

/// <summary>
/// The voice changer of the app with a real engine and a real voice, but without sound. It needs an NVIDIA card with about 1 GB free.
/// </summary>
/// <remarks>The engine's folder gets one more permission, which is taken back at the end. So use a copy, or one that may be changed.</remarks>
[Trait("Category", "Hardware")]
public sealed class EngineCageHardwareTests
{
    private const string EngineVariable = "SOUNDNATION_ENGINE";
    private const string VoicesVariable = "SOUNDNATION_VOICES";

    [AvaloniaFact]
    public async Task ARealEngineGetsReadyAndLeavesNothingBehind()
    {
        var engine = EngineFolder.Find(Environment.GetEnvironmentVariable(EngineVariable) ?? "");
        var found = VoiceFinder.FindIn(Environment.GetEnvironmentVariable(VoicesVariable) ?? "");
        Assert.SkipWhen(engine is null || found.IsEmpty, $"Set {EngineVariable} to the folder of an engine and {VoicesVariable} to one with voices.");
        var before = Rights(engine!);
        using var app = new TestApp();
        var changer = new VoiceChangerControl(
            app.Engine,
            app.Settings,
            app.Services.Audio,
            new(app.Services.Paths.VoicesDirectory, app.Services.Log.Write),
            new EngineCage($"SoundNation.Test{Guid.NewGuid():N}", AppContext.BaseDirectory),
            app.Services.Log.Write);
        app.Services.VoiceChanging = changer;
        await app.StartAsync();
        try
        {
            Assert.True(await changer.UseEngineAsync(engine!), Log());
            Assert.NotEqual(before, Rights(engine!));
            Assert.Equal(1, await changer.AddAsync([found[0]], null, TestContext.Current.CancellationToken));

            changer.SetOn(true);
            await SettleAsync();
            Assert.True(changer.State == VoiceChangingState.Ready, $"{changer.State}, {changer.Problem}. {Log()}");
            Assert.False(app.Engine.IsMicrophoneHeard);

            changer.SetShortDelay(true);
            await SettleAsync();
            Assert.True(changer.State == VoiceChangingState.Ready, $"{changer.State}, {changer.Problem}. {Log()}");
        }
        finally
        {
            await changer.RemoveEngineAsync();
        }

        Assert.Equal(before, Rights(engine!));
        Assert.True(app.Services.Audio.Microphone.Muted);

        string Log() => string.Join(Environment.NewLine, app.LogLines);

        // An engine that is started for the first time is slow.
        async Task SettleAsync()
        {
            var watch = Stopwatch.StartNew();
            while (changer.State is VoiceChangingState.Starting or VoiceChangingState.Loading && watch.Elapsed < TimeSpan.FromMinutes(2))
            {
                await Task.Delay(50, TestContext.Current.CancellationToken);
            }

            TestContext.Current.TestOutputHelper!.WriteLine($"{changer.State} after {watch.Elapsed.TotalSeconds:0.0} s");
        }
    }

    private static string Rights(string folder) =>
        new DirectoryInfo(folder).GetAccessControl().GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access);
}
