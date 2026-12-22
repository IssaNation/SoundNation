using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.Views;
using SoundNation.Audio;
using SoundNation.Core.Settings;
using SoundNation.Core.Tests.Updates;

namespace SoundNation.App.Tests;

/// <summary>
/// The app with the devices of a usual PC, for the setup and the pages about devices: their names and what their
/// drivers report are as Windows gives them. The test of the cable is a fake, so nothing is recorded.
/// </summary>
internal sealed class SetupBench : IDisposable
{
    public static readonly AudioDeviceInfo Headphones = Render("Headphones (USB Audio)", "USB Audio") with { IsDefault = true };
    public static readonly AudioDeviceInfo Speakers = Render("Speakers (Realtek Audio)", "Realtek Audio");
    public static readonly AudioDeviceInfo CableInput = Render("CABLE Input (VB-Audio Virtual Cable)", "VB-Audio Virtual Cable");
    public static readonly AudioDeviceInfo HeadsetOut = Render("Headset (Buds Pro)", "Buds Pro");
    public static readonly AudioDeviceInfo Microphone = Capture("Microphone (Desk Microphone)", "Desk Microphone") with { IsDefault = true };
    public static readonly AudioDeviceInfo CableOutput = Capture("CABLE Output (VB-Audio Virtual Cable)", "VB-Audio Virtual Cable");
    public static readonly AudioDeviceInfo HeadsetIn = Capture("Headset (Buds Pro)", "Buds Pro") with { SampleRate = 16000 };

    private TaskCompletionSource<CableRouteResult> _result = new();

    /// <param name="settings">The settings on disk; those of a new user unless given.</param>
    /// <param name="updates">Finds the updates; without it, the app is a copy that does not update itself.</param>
    /// <param name="isElevated">Whether the app says that it runs as administrator.</param>
    public SetupBench(AppSettings? settings = null, FakeUpdateService? updates = null, bool isElevated = false)
    {
        App = new(settings ?? new AppSettings(), updates: updates, isElevated: isElevated);
        App.Catalog.Devices = [Headphones, Speakers, CableInput, HeadsetOut, Microphone, CableOutput, HeadsetIn];
    }

    /// <summary>Gets the settings of a user who has done the setup with these devices, the microphone on and not muted.</summary>
    public static AppSettings Done { get; } = new()
    {
        Setup = new() { Completed = true },
        Audio = new()
        {
            Me = TestApp.Choose(Headphones),
            Others = TestApp.Choose(CableInput),
            Microphone = TestApp.Choose(Microphone),
            VoiceSource = VoiceSourceChoice.Microphone,
            Channels = new() { Microphone = new() { Muted = false } },
        },
    };

    public TestApp App { get; }

    public MainWindow Window { get; private set; } = null!;

    public PageViewModel Page => ((MainWindowViewModel)Window.DataContext!).CurrentPage;

    public SetupPageViewModel Setup => (SetupPageViewModel)Page;

    /// <summary>Gets what each test of the cable was asked to do, with the token that cancels it.</summary>
    public List<(AudioDeviceInfo Others, AudioDeviceInfo? ChosenEnd, CancellationToken Token)> Checks { get; } = [];

    /// <summary>Shows a page, with the devices read.</summary>
    public async Task ShowAsync(AppPage page, ThemeVariant? theme = null)
    {
        await App.StartAsync();
        Window = App.ShowWindow(theme);
        App.Services.NavigateTo(page);
        if (Page is SetupPageViewModel setup)
        {
            setup.Check.Run = RunCheck;
        }
        else if (Page is DevicesPageViewModel devices)
        {
            devices.Check.Run = RunCheck;
        }

        await App.Services.Devices.Load();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Ends the running test of the cable.</summary>
    public void EndCheck(CableRouteOutcome outcome, EndpointProblem problem = EndpointProblem.None)
    {
        var result = _result;
        _result = new();
        result.SetResult(new(outcome, problem));
        Dispatcher.UIThread.RunJobs();
    }

    public async Task ChangeDevicesAsync(params AudioDeviceInfo[] devices)
    {
        App.Catalog.Devices = devices;
        App.Catalog.RaiseDevicesChanged();
        await TestApp.WaitUntilAsync(() => App.Services.Devices.Playback.Count + App.Services.Devices.Recording.Count == devices.Length);
    }

    public T Find<T>(string name)
        where T : Control =>
        Window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    /// <summary>Presses a button as a user would: it must be there and enabled.</summary>
    public void Press(string name)
    {
        var button = Find<Button>(name);
        Assert.True(button.IsEffectivelyVisible, $"{name} cannot be seen.");
        Assert.True(button.IsEffectivelyEnabled, $"{name} is disabled.");
        ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IInvokeProvider>()!.Invoke();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Chooses one of the setup's answers.</summary>
    public void Answer(string radioButton)
    {
        var button = Find<RadioButton>(radioButton);
        Assert.True(button.IsEffectivelyVisible, $"{radioButton} cannot be seen.");
        button.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
    }

    public void Dispose()
    {
        Window?.Close();
        App.Dispose();
    }

    private Task<CableRouteResult> RunCheck(
        AudioDeviceInfo others, IReadOnlyList<AudioDeviceInfo> devices, AudioDeviceInfo? chosenEnd, CancellationToken cancellationToken)
    {
        Checks.Add((others, chosenEnd, cancellationToken));
        return _result.Task.WaitAsync(cancellationToken);
    }

    private static AudioDeviceInfo Render(string name, string deviceName) =>
        new($"{{0.0.0.00000000}}.{{{name}}}", name, AudioDeviceDirection.Render, 48000, 2) { DeviceName = deviceName };

    private static AudioDeviceInfo Capture(string name, string deviceName) =>
        new($"{{0.0.1.00000000}}.{{{name}}}", name, AudioDeviceDirection.Capture, 48000, 1) { DeviceName = deviceName };
}
